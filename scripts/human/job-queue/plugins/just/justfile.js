'use strict';

// Justfile parsing and queue option inspection for the built-in just hook plugin.
//
// Usage: require('./justfile.js').recipeQueue(recipe, root, entry, args) returns { options, gpu, gpuExclusive } or
// { undecided }.

const childProcess = require('node:child_process');
const fs = require('node:fs');
const path = require('node:path');

const JustfileName = 'justfile';
const OptionsPattern = /^((--gpu-exclusive|--gpu|--weight \d+)( |$))*$/;
const DryRunTimeoutMs = 5000;

/**
 * True when bash or PowerShell may change the word `raw` (as written, quotes included) before just sees it: `$` or a
 * backtick outside single quotes, a glob or brace character outside quotes, or `~` unquoted at the start of the word
 * or after `=` or `:`. Errs towards true (an escaped `\$` counts).
 */
function expandsInShell(raw) {
  let quote = null;
  for (let i = 0; i < raw.length; i++) {
    const c = raw[i];
    if (quote === "'") {
      quote = c === "'" ? null : quote;
      continue;
    }
    if (c === '$' || c === '`') {
      return true;
    }
    if (quote === '"') {
      quote = c === '"' ? null : quote;
      continue;
    }
    if (c === "'" || c === '"') {
      quote = c;
    } else if ('*?[{'.includes(c) || (c === '~' && (i === 0 || raw[i - 1] === '=' || raw[i - 1] === ':'))) {
      return true;
    }
  }
  return false;
}

/**
 * The justfile that `just` runs from `directory`: the one in the directory or the nearest parent, named `justfile` or
 * `.justfile` in any case. Null when there is none, or when a directory holds several (just refuses to run then).
 */
function findJustfile(directory) {
  for (let dir = path.resolve(directory); ; dir = path.dirname(dir)) {
    let names;
    try {
      names = fs.readdirSync(dir, { withFileTypes: true }).filter((entry) => !entry.isDirectory() && /^\.?justfile$/i.test(entry.name));
    } catch (_error) {
      return null; // a directory that cannot be read: nothing is known about the justfile
    }
    if (names.length > 1) {
      return null;
    }
    if (names.length === 1) {
      return path.join(dir, names[0].name);
    }
    if (path.dirname(dir) === dir) {
      return null;
    }
  }
}

/** Builds the regex matching `queue := "node <entry> run"` in a justfile. */
function buildQueueLinePattern(entry) {
  const escaped = entry.replace(/[.*+?^${}()|[\]\\]/g, '\\$&');
  return new RegExp(`^queue := "node ${escaped} run"\\s*$`, 'm');
}

/** Builds the regex matching a `node <entry> run <options> -- ` command in `just --dry-run` output. */
function buildDryRunQueuePattern(entry) {
  const escaped = entry.replace(/[.*+?^${}()|[\]\\]/g, '\\$&');
  return new RegExp(`(?:^|\\s)node\\s+${escaped}\\s+run\\b(.*?)\\s--\\s`);
}

/** Splits validated queue options into { options, gpu, gpuExclusive }. */
function parseQueueOptions(options) {
  const list = options === '' ? [] : options.split(' ');
  const gpuExclusive = list.includes('--gpu-exclusive');
  const gpu = gpuExclusive || list.includes('--gpu');
  return {
    options: list.filter((option) => option !== '--gpu' && option !== '--gpu-exclusive'),
    gpu,
    gpuExclusive,
  };
}

/** Runs `just --dry-run` once with a 5-second timeout to resolve conditional recipe queue options. */
function runJustDryRun(justfilePath, recipe, args, spawn = childProcess.spawnSync) {
  return spawn('just', ['--dry-run', '--justfile', justfilePath, recipe, ...args], {
    encoding: 'utf8',
    timeout: DryRunTimeoutMs,
    windowsHide: true,
  });
}

/** Resolves queue options from the first `node <entry> run ... -- ` line of `just --dry-run` output. */
function resolveDryRunQueue(recipe, justfilePath, entry, args, dryRun, rawArgs) {
  const fallback = { undecided: `just ${recipe} chooses its queue options from its arguments` };
  if (rawArgs.some((arg) => typeof arg !== 'string' || expandsInShell(arg))) {
    return fallback; // the shell expands $P or a glob after the hook: the dry run would read another argument
  }
  let result;
  try {
    result = dryRun(justfilePath, recipe, args);
  } catch (_error) {
    return fallback;
  }
  if (!result || result.error || result.signal || result.status !== 0) {
    return fallback;
  }
  const output = [result.stderr, result.stdout].filter((part) => typeof part === 'string' && part !== '').join('\n');
  const pattern = buildDryRunQueuePattern(entry);
  for (const line of output.split(/\r?\n/)) {
    const match = pattern.exec(line);
    if (match === null) {
      continue;
    }
    const options = match[1].trim().replace(/\s+/g, ' ');
    return OptionsPattern.test(options) ? parseQueueOptions(options) : fallback;
  }
  return fallback;
}

/** The bodies of the recipe in the justfile (one per platform variant), continued lines joined; empty if absent. */
function recipeBodies(justfile, recipe) {
  const lines = justfile.split(/\r?\n/);
  const bodies = [];
  // Every regular-expression character of the name escaped, backslash included (only - and . were before)
  const header = new RegExp(`^@?${recipe.replace(/[\\^$.*+?()[\]{}|-]/g, '\\$&')}(\\s[^\\n]*)?:\\s*$`);
  for (let i = 0; i < lines.length; i++) {
    if (!header.test(lines[i]) || /:=/.test(lines[i])) {
      continue;
    }
    const body = [];
    for (let j = i + 1; j < lines.length && (lines[j] === '' || /^\s/.test(lines[j])); j++) {
      body.push(lines[j]);
    }
    bodies.push(body.join('\n').replace(/\\\n\s*/g, ' '));
  }
  return bodies;
}

/** Splits recipe header parameters on whitespace outside quotes and parentheses. */
function splitRecipeParameters(text) {
  const tokens = [];
  let current = '';
  let quote = null;
  let depth = 0;
  for (let i = 0; i < text.length; i++) {
    const c = text[i];
    if (quote !== null) {
      current += c;
      if (quote === '"' && c === '\\' && i + 1 < text.length) {
        current += text[++i];
      } else if (c === quote) {
        quote = null;
      }
      continue;
    }
    if (c === '"' || c === "'" || c === '`') {
      quote = c;
      current += c;
    } else if (c === '(') {
      depth++;
      current += c;
    } else if (c === ')') {
      depth = Math.max(0, depth - 1);
      current += c;
    } else if (depth === 0 && /\s/.test(c)) {
      if (current !== '') {
        tokens.push(current);
        current = '';
      }
    } else {
      current += c;
    }
  }
  if (current !== '') {
    tokens.push(current);
  }
  return tokens;
}

/** The parameter names of the recipe (`test *args="":` gives args); empty if the recipe is absent. */
function recipeParameters(justfile, recipe) {
  const header = new RegExp(`^@?${recipe.replace(/[\\^$.*+?()[\]{}|-]/g, '\\$&')}(\\s[^\\n]*)?:\\s*$`);
  const names = [];
  for (const line of justfile.replace(/\r\n/g, '\n').split('\n')) {
    if (/:=/.test(line)) {
      continue;
    }
    const match = header.exec(line);
    if (match === null) {
      continue;
    }
    for (const token of splitRecipeParameters((match[1] ?? '').trim())) {
      const name = /^[*+$]*([A-Za-z_][\w-]*)/.exec(token);
      if (name !== null) {
        names.push(name[1]);
      }
    }
    break;
  }
  return names;
}

/**
 * Parses a non-indented recipe header line into its name and the text after the colon (the dependencies), or null for
 * statements, assignments, or other lines.
 */
function parseRecipeHeader(line) {
  if (/^\s/.test(line)) {
    return null;
  }
  if (/^(?:set|alias|import\??|mod\??)(?:\s|$)/.test(line)) {
    return null;
  }
  if (/^(?:export\s+)?[A-Za-z_][A-Za-z0-9_-]*\s*:=/.test(line)) {
    return null;
  }
  const match = /^@?([A-Za-z_][A-Za-z0-9_-]*)(?:\s|:)/.exec(line);
  if (match === null) {
    return null;
  }
  let quote = null;
  const start = match[1].length + (line.startsWith('@') ? 1 : 0);
  for (let i = start; i < line.length; i++) {
    const c = line[i];
    if (quote !== null) {
      if (quote === '"' && c === '\\' && i + 1 < line.length) {
        i++;
      } else if (c === quote) {
        quote = null;
      }
      continue;
    }
    if (c === '"' || c === "'" || c === '`') {
      quote = c;
    } else if (c === '#') {
      return null;
    } else if (c === ':' && line[i + 1] !== '=') {
      return { name: match[1], rest: line.slice(i + 1) };
    }
  }
  return null;
}

/** The text without a trailing `#` comment; a `#` inside quotes stays. */
function withoutComment(text) {
  let quote = null;
  for (let i = 0; i < text.length; i++) {
    const c = text[i];
    if (quote !== null) {
      if (quote === '"' && c === '\\') {
        i++;
      } else if (c === quote) {
        quote = null;
      }
    } else if (c === '"' || c === "'" || c === '`') {
      quote = c;
    } else if (c === '#') {
      return text.slice(0, i);
    }
  }
  return text;
}

/** The recipe names a header's dependency text lists: `a (b "x") && c` gives a, b, c (`m::r` gives r). */
function dependencyNames(rest) {
  const names = [];
  for (const token of splitRecipeParameters(withoutComment(rest).replace(/&&/g, ' '))) {
    const match = /^\(?\s*(?:[A-Za-z_][\w-]*::)*([A-Za-z_][\w-]*)/.exec(token);
    if (match !== null) {
      names.push(match[1]);
    }
  }
  return names;
}

/**
 * The lines with each backslash continuation joined to its first line, keeping that line number: `text` joins with a
 * space, `tight` with nothing (a name may be split across the break).
 */
function logicalLines(justfile) {
  const physical = justfile.replace(/\r\n/g, '\n').split('\n');
  const lines = [];
  for (let i = 0; i < physical.length; i++) {
    let text = physical[i];
    let tight = text;
    const lineNo = i + 1;
    // Only an indented (recipe body) line continues, and only onto an indented line; a comment or top-level line does not
    const indented = /^\s+\S/;
    while (indented.test(text) && text.endsWith('\\') && i + 1 < physical.length && indented.test(physical[i + 1])) {
      const next = physical[++i].trimStart();
      text = text.slice(0, -1) + ' ' + next;
      tight = tight.slice(0, -1) + next;
    }
    lines.push({ text, tight, lineNo });
  }
  return lines;
}

/** Splits a justfile into its top-level lines and its recipes (attributes above, header, dependencies, body lines). */
function splitJustfile(justfile) {
  const top = [];
  const recipes = [];
  let current = null;
  let pending = [];
  let inAttribute = false;
  for (const entry of logicalLines(justfile)) {
    const line = entry.text;
    if (current !== null) {
      if (line === '' || /^\s/.test(line)) {
        if (line.trim() !== '') {
          current.body.push(entry);
        }
        continue;
      }
      current = null;
    }
    if (inAttribute) {
      pending.push(entry);
      inAttribute = !line.includes(']');
      continue;
    }
    if (/^\s*$/.test(line) || /^\s*#/.test(line)) {
      continue;
    }
    if (/^\[/.test(line)) {
      pending.push(entry);
      inAttribute = !line.includes(']');
      continue;
    }
    const header = parseRecipeHeader(line);
    if (header !== null) {
      current = { name: header.name, attributes: pending, header: entry, deps: dependencyNames(header.rest), body: [] };
      recipes.push(current);
      pending = [];
      continue;
    }
    top.push(...pending, entry);
    pending = [];
  }
  top.push(...pending);
  return { top, recipes };
}

/**
 * Reports where a justfile could expose any environment variable in `names` (case-insensitively) to `recipes`, or
 * run something it cannot read there. Findings:
 * - any mention at top level (outside comments and recipes),
 * - any mention in the attributes, header or body of a shared recipe or of a recipe it depends on (transitively),
 * - a body line of such a recipe that runs `just` or `just_executable()`,
 * - any `set export` or `set dotenv-*` / `set dotenv_*` setting, and any `import` or `mod`, at top level.
 * A string concatenation that builds a name from parts is out of scope.
 */
function envExposures(justfile, recipes, names) {
  const namePatterns = names.map((name) => ({
    name,
    pattern: new RegExp(`(?<![0-9_])${name.replace(/[\\^$.*+?()[\]{}|-]/g, '\\$&')}(?![A-Za-z0-9_])`, 'i'),
  }));
  const unsafeSetting = /^set\s+(export|dotenv[-_][A-Za-z0-9_-]*)(?:\s|:=|#|$)/i;
  const include = /^(import|mod)\??(?:\s|$)/;
  // A call through a variable (`{{j}} ...`) is out of scope.
  const runsJust = /just_executable\s*\(|(?:^|[\s;&|(@`'"/\\])just(?=[\s.]|$|['"`);&|])/;
  const findings = [];
  const checkNames = (entry, where) => {
    for (const { name, pattern } of namePatterns) {
      if (pattern.test(entry.text) || pattern.test(entry.tight)) {
        findings.push(`line ${entry.lineNo}: ${where} mentions ${name}`);
      }
    }
  };

  const parsed = splitJustfile(justfile);
  for (const entry of parsed.top) {
    const setting = unsafeSetting.exec(entry.text);
    if (setting !== null) {
      findings.push(`line ${entry.lineNo}: set ${setting[1]}`);
    }
    const included = include.exec(entry.text);
    if (included !== null) {
      findings.push(`line ${entry.lineNo}: ${included[1]} brings in lines the check cannot read`);
    }
    checkNames(entry, 'top-level');
  }

  const checked = new Set(recipes);
  const queue = [...recipes];
  while (queue.length > 0) {
    const name = queue.pop();
    for (const recipe of parsed.recipes.filter((r) => r.name === name)) {
      for (const dep of recipe.deps) {
        if (!checked.has(dep)) {
          checked.add(dep);
          queue.push(dep);
        }
      }
    }
  }
  for (const recipe of parsed.recipes) {
    if (!checked.has(recipe.name)) {
      continue;
    }
    const via = recipes.includes(recipe.name) ? `recipe "${recipe.name}"` : `recipe "${recipe.name}" (run by a shared recipe)`;
    for (const attribute of recipe.attributes) {
      checkNames(attribute, `${via} attribute`);
    }
    checkNames(recipe.header, `${via} header`);
    for (const entry of recipe.body) {
      checkNames(entry, `${via} body`);
      if (runsJust.test(entry.text) || runsJust.test(entry.tight)) {
        findings.push(`line ${entry.lineNo}: ${via} body runs just`);
      }
    }
  }
  return findings;
}

/**
 * The top-level variables whose value is a string literal, as just evaluates them: `[export] name := "value"` (with
 * the escapes \" \\ \n \t) or `'value'` (raw). A variable assigned an expression is left out, so its caller can tell
 * that it cannot read it.
 */
function justVariables(justfile) {
  const variables = new Map();
  const pattern = /^(?:export\s+)?(\w+)\s*:=\s*(?:"((?:[^"\\\n]|\\.)*)"|'([^'\n]*)')\s*$/gm;
  for (const match of justfile.replace(/\r\n/g, '\n').matchAll(pattern)) {
    const escapes = { n: '\n', t: '\t', '"': '"', '\\': '\\' };
    const value = match[2] !== undefined ? match[2].replace(/\\(.)/g, (all, c) => escapes[c] ?? all) : match[3];
    variables.set(match[1], value);
  }
  return variables;
}

/**
 * The end of the `{{ ... }}` expression that starts at `from` (just strings, braces inside it and `}}` after them are
 * read), as the index of its closing `}}`; -1 when it never closes.
 */
function expressionEnd(text, from) {
  let depth = 0;
  for (let i = from; i < text.length; i++) {
    const c = text[i];
    if (c === '"' || c === "'" || c === '`') {
      for (i++; i < text.length && text[i] !== c; i++) {
        i += c === '"' && text[i] === '\\' ? 1 : 0;
      }
    } else if (c === '{') {
      depth++;
    } else if (c === '}') {
      if (depth === 0 && text[i + 1] === '}') {
        return i;
      }
      depth = Math.max(0, depth - 1);
    }
  }
  return -1;
}

/**
 * Reads a recipe body line as the shell will see it once just has filled in the `{{ ... }}` expressions: calls
 * `onText(char, quote, index)` for each character of the shell text (`quote` is '', '"' or "'" outside or inside that
 * kind of quotes) and `onExpression(expression, quote)` for each expression. Returns false when an expression never
 * closes.
 */
function readRecipeLine(text, onText, onExpression) {
  let quote = '';
  for (let i = 0; i < text.length; i++) {
    const c = text[i];
    if (c === '{' && text[i + 1] === '{') {
      const end = expressionEnd(text, i + 2);
      if (end < 0) {
        return false;
      }
      onExpression(text.slice(i + 2, end), quote);
      i = end + 1;
    } else {
      onText(c, quote, i);
      if (quote === '' && (c === '"' || c === "'")) {
        quote = c;
      } else if (c === quote) {
        quote = '';
      }
    }
  }
  return true;
}

/**
 * Judges one logical body line: { queues, uses }. `queues` is true when the line starts with `{{queue}}` (after an
 * optional `@` or `-`), holds an unquoted ` -- ` and has no `\` or backtick, no `$(` outside single quotes, and no
 * unquoted `&&`, `||`, `;`, `|`, `&` (a redirection such as `2>&1` and `&>` is no separator) after `{{queue}}`: such a
 * line runs more than the one command the queue was given, or reads differently in PowerShell (which has no `\`
 * escape). `uses` lists each expression with the quote around it.
 */
function judgeRecipeLine(line) {
  const start = /^[@-]{0,2}\{\{queue\}\}(?=\s)/.exec(line);
  if (start === null) {
    return { queues: false, uses: [] };
  }
  const rest = line.slice(start[0].length);
  const uses = [];
  let separator = false;
  let clean = true;
  const read = readRecipeLine(
    rest,
    (c, quote, i) => {
      if (quote === '' && c === '-' && rest[i + 1] === '-' && /\s/.test(rest[i - 1] ?? '') && /\s/.test(rest[i + 2] ?? '')) {
        separator = true;
      }
      const redirection = c === '&' && (/[<>]/.test(rest[i - 1] ?? '') || rest[i + 1] === '>');
      if (c === '\\' || c === '`' || (quote === '' && ';|&'.includes(c) && !redirection)) {
        clean = false;
      }
      if (quote !== "'" && c === '$' && rest[i + 1] === '(') {
        clean = false;
      }
    },
    (expression, quote) => uses.push({ expression, quote }),
  );
  return { queues: read && separator && clean, uses };
}

/** The parameters of a recipe header line: [{ name, variadic }] (`test *args:` gives args, variadic). */
function parameterList(header) {
  const found = parseRecipeHeader(header.text);
  if (found === null) {
    return [];
  }
  const name = /^@?[A-Za-z_][\w-]*/.exec(header.text);
  const text = header.text.slice((name?.[0] ?? '').length, header.text.length - found.rest.length - 1);
  const list = [];
  for (const token of splitRecipeParameters(text.trim())) {
    const parameter = /^([*+$]*)([A-Za-z_][\w-]*)/.exec(token);
    if (parameter !== null) {
      const value = /^[*+$]*[A-Za-z_][\w-]*\s*=\s*([\s\S]*)$/.exec(token);
      list.push({ name: parameter[2], variadic: /[*+]/.test(parameter[1]), default: value === null ? null : value[1].trim() });
    }
  }
  return list;
}

/**
 * The just strings of `expression` and what stands between them. Null when a string never closes.
 */
function expressionParts(expression) {
  const strings = [];
  let code = '';
  for (let i = 0; i < expression.length; i++) {
    const c = expression[i];
    if (c === '"' || c === "'" || c === '`') {
      let end = i + 1;
      for (; end < expression.length && expression[end] !== c; end++) {
        end += c === '"' && expression[end] === '\\' ? 1 : 0;
      }
      if (end >= expression.length) {
        return null;
      }
      strings.push(expression.slice(i + 1, end));
      code += ' ';
      i = end;
    } else {
      code += c;
    }
  }
  return { strings, code };
}

/** True when the expression calls a function (`replace(a, b, c)`, `shell("x")`): a word right before a `(`. */
function callsFunction(expression) {
  const parts = expressionParts(expression);
  return parts === null || /(?<![\w-])(?!(?:if|else)\b)[A-Za-z_][\w-]*\s*\(/.test(parts.code);
}

/**
 * True when no string of the expression can end the queue call or the quote around the expression: a backtick, `$` or
 * a backslash never; `;`, `|`, `&`, `<`, `>` or a line break outside quotes; a double quote inside double quotes; a single quote
 * inside single quotes. (A parameter's own value is checked as an argument.)
 */
function outputIsHarmless(expression, quote) {
  const parts = expressionParts(expression);
  const forbidden = quote === '"' ? /[`$\\"]/ : quote === "'" ? /[`$\\']/ : /[`$\\;|&<>\n\r]/;
  return parts !== null && parts.strings.every((text) => !forbidden.test(text));
}

/**
 * True when the expression, standing inside double quotes of the shell line, only puts its parameters into the text
 * of the double-quoted word: the bare `{{filter}}`, or an `if` / `else` / `==` / `+` expression over words and strings
 * that hold no quote, backtick, `$` or `\` (as `"&(" + filter + ")"`). Such a value cannot end the double quotes.
 */
function insideDoubleQuotes(expression) {
  const parts = expressionParts(expression);
  return (
    parts !== null &&
    !/(?<![\w-])(?!(?:if|else)\b)[A-Za-z_][\w-]*\s*\(/.test(parts.code) &&
    /^[\w\s{}()=!~+&|-]*$/.test(parts.code) &&
    parts.strings.every((text) => !/["'`$\\]/.test(text))
  );
}

const PlainCharacters = 'A-Za-z0-9_.,:=~/+-';
const PlainWord = new RegExp(`^[${PlainCharacters}]+$`);
// Inside quotes `!` (no meaning in sh -c or pwsh) and `*` (it may glob, which changes an argument, not where the
// command runs) are plain in every placement; a space and `|&()` need the recipe to put the parameter in double quotes
const PlainContent = new RegExp(`^[!*${PlainCharacters}]*$`);
const ExtendedContent = new RegExp(`^[ |&()!*${PlainCharacters}]*$`);

/**
 * True when the argument `word`, as written in the command, may be handed to just: it is a plain token, or one whole
 * pair of straight double or single quotes around plain characters, and, only when the recipe places its parameter
 * as a double-quoted word of its own line (`inQuotes`), also around spaces and `|&()` (`!` and `*` are allowed in
 * every quoted word). A backslash, a backtick, `$`,
 * `;`, `<`, `>`, `@` (PowerShell splatting), `%` (cmd variables, PowerShell `--%`), a quote in the content, a
 * typographic quote, a line break or a word that is not one whole quoted string fails: the shells (bash, PowerShell,
 * cmd) and just read those differently, and just writes the argument into the recipe line as it is.
 */
function wordFitsParameter(word, inQuotes) {
  if (PlainWord.test(word)) {
    return !/(?:^|[=:])~/.test(word); // bash expands such a ~ (to $HOME, which may hold anything) before just sees it
  }
  const quoted = /^"([^"]*)"$|^'([^']*)'$/.exec(word);
  return quoted !== null && (inQuotes ? ExtendedContent : PlainContent).test(quoted[1] ?? quoted[2] ?? '');
}

/** True when a parameter default is one string literal of plain characters (as `""` or `"main"`). */
function plainDefault(text) {
  const quoted = /^"([^"]*)"$|^'([^']*)'$/.exec(text);
  return quoted !== null && PlainContent.test(quoted[1] ?? quoted[2] ?? '') && !/(?:^|[=:])~/.test(quoted[1] ?? quoted[2] ?? '');
}

/**
 * True when a feature of the justfile makes the lines of its recipes read differently from what they say: a backtick
 * (just runs it) in a top-level line, a parameter header or an expression, a call of `shell(`, `env(` or `env_var(`
 * (the environment of the session is out of sight), `set shell`, `set positional-arguments`,
 * `set allow-duplicate-variables` (a second `queue` could win), or `import` / `mod`.
 */
function justfileRewritesLines(parsed) {
  const rewriting = /`|(?<![\w-])(?:shell|env(?:_var(?:_or_default)?)?)\s*\(/;
  for (const line of parsed.top) {
    const text = withoutComment(line.text);
    if (
      rewriting.test(text) ||
      /^set\s+(?:shell|positional-arguments|allow-duplicate-variables)(?![\w-])/.test(text) ||
      /^(?:import|mod)\??(?:\s|$)/.test(text)
    ) {
      return true;
    }
  }
  for (const recipe of parsed.recipes) {
    if (rewriting.test(withoutComment(recipe.header.text)) || recipe.attributes.some((attribute) => rewriting.test(attribute.text))) {
      return true;
    }
    for (const line of recipe.body) {
      let found = false;
      const closed = readRecipeLine(line.text, () => {}, (expression) => {
        found = found || rewriting.test(expression);
      });
      if (!closed || found) {
        return true;
      }
    }
  }
  return false;
}

/**
 * The top-level variables of the justfile: name -> { literal } where `literal` is the text of a plain string literal
 * (`"..."` without a backslash or `{{`, or `'...'`), else null (an expression, another variable, a function, or a name
 * defined twice).
 */
function topLevelVariables(parsed) {
  const variables = new Map();
  for (const line of parsed.top) {
    const match = /^(?:export\s+)?([A-Za-z_][\w-]*)\s*:=\s*(.+?)\s*$/.exec(withoutComment(line.text).trim());
    if (match === null) {
      continue;
    }
    const plain = /^"([^"\\{}]*)"$|^'([^'{}]*)'$/.exec(match[2]);
    variables.set(match[1], { literal: variables.has(match[1]) || plain === null ? null : (plain[1] ?? plain[2]) });
  }
  return variables;
}

/**
 * The recipe line with each bare `{{variable}}` of the justfile replaced by its string literal, so that the line is
 * judged as the shell will see it; null when the line uses a variable that is no plain literal. A variable inside a
 * larger expression is allowed only when its literal is plain (`[A-Za-z0-9_.,:=~/+-]`): it cannot be put into the text.
 * A parameter of the recipe and `queue` are left as they are.
 */
function substituteVariables(line, parameterNames, variables) {
  let failed = false;
  const skipped = (name) => name === 'queue' || parameterNames.has(name) || !variables.has(name);
  const replaced = line.replace(/\{\{\s*([A-Za-z_][\w-]*)\s*\}\}/g, (all, name) => {
    if (skipped(name)) {
      return all;
    }
    const { literal } = variables.get(name);
    failed = failed || literal === null;
    return literal ?? all;
  });
  const closed = readRecipeLine(replaced, () => {}, (expression) => {
    const parts = expressionParts(expression);
    if (parts === null) {
      failed = true;
      return;
    }
    for (const [, name] of parts.code.matchAll(/(?<![\w-])([A-Za-z_][\w-]*)(?![\w-])/g)) {
      if (!skipped(name)) {
        const { literal } = variables.get(name);
        failed = failed || literal === null || !PlainContent.test(literal) || /[!*]/.test(literal);
      }
    }
  });
  return failed || !closed ? null : replaced;
}

/**
 * True when `recipe` is known to queue itself in every command line: each logical line of every body of the recipe
 * and of the recipes it depends on (transitively) starts with `{{queue}}` (after an optional `@` or `-`), holds
 * ` -- ` and runs no other command after it (`judgeRecipeLine`), and the recipe has at least one such line. A comment
 * line runs nothing and is skipped. False when the justfile defines no queue variable for `entry` or rewrites its lines
 * (`justfileRewritesLines`), names a dependency it does not define, gives a recipe a parameter called `queue` (which
 * would hide the variable), has any other line (a plain `dotnet`, `node`, a shell `if`, a shebang, a `[script]`
 * recipe), passes a parameter to a function, uses a variable of the justfile that is no plain string literal (a literal
 * is put into the line before it is judged, so `opts := "--no-build; dotnet build X"` ends the queue call), or has a
 * dependency that is given arguments and uses its parameters.
 *
 * `args` are the words after the recipe name as written in the command: false when there are more than the recipe has
 * parameters (just would run the rest as recipes of their own), or when a word does not fit its parameter
 * (`wordFitsParameter`): just puts the argument into the line as it is, so `; dotnet build X` in it would run outside
 * the queue. A parameter that every line writes as a double-quoted word of its own (`"{{filter}}"`, or an expression
 * that only concatenates it, see `insideDoubleQuotes`) takes quoted words with spaces and `|&()!*`; any other
 * parameter takes plain words only.
 */
function queuesEveryLine(justfile, recipe, entry, args = []) {
  if (typeof entry !== 'string' || entry === '' || !buildQueueLinePattern(entry).test(justfile)) {
    return false;
  }
  const parsed = splitJustfile(justfile);
  if (justfileRewritesLines(parsed)) {
    return false;
  }
  const variables = topLevelVariables(parsed);
  // The dependencies that a header gives arguments, `(name "x")`: a dependency written bare uses its defaults
  const withArguments = new Set();
  for (const candidate of parsed.recipes) {
    const rest = withoutComment(parseRecipeHeader(candidate.header.text)?.rest ?? '');
    for (const match of rest.matchAll(/\(\s*(?:[A-Za-z_][\w-]*::)*([A-Za-z_][\w-]*)/g)) {
      withArguments.add(match[1]);
    }
  }
  const checked = new Set([recipe]);
  const pending = [recipe];
  let lines = 0;
  while (pending.length > 0) {
    const name = pending.pop();
    const defined = parsed.recipes.filter((candidate) => candidate.name === name);
    const shadowed = defined.some((found) => parameterList(found.header).some((parameter) => parameter.name === 'queue'));
    if (defined.length === 0 || shadowed || recipeParameters(justfile, name).includes('queue')) {
      return false;
    }
    for (const found of defined) {
      for (const dependency of found.deps) {
        if (!checked.has(dependency)) {
          checked.add(dependency);
          pending.push(dependency);
        }
      }
      if (found.attributes.some((attribute) => /(?<![\w-])script(?![\w-])/.test(attribute.text))) {
        return false; // a [script] recipe runs its lines through another interpreter
      }
      const parameters = parameterList(found.header);
      // A default is put into the line when the argument is left out: a plain string literal, like an argument
      if (parameters.some((parameter) => parameter.default !== null && !plainDefault(parameter.default))) {
        return false;
      }
      const used = new Map(); // parameter name -> true while every use is inside double quotes
      for (const line of found.body) {
        const written = line.text.trim();
        if (/^#(?!!)/.test(written)) {
          continue;
        }
        const text = substituteVariables(written, new Set(parameters.map((parameter) => parameter.name)), variables);
        const judged = text === null ? { queues: false, uses: [] } : judgeRecipeLine(text);
        if (!judged.queues) {
          return false;
        }
        if (name === recipe) {
          lines++;
        }
        for (const { expression, quote } of judged.uses) {
          if (!outputIsHarmless(expression, quote)) {
            return false;
          }
          for (const { name: parameter } of parameters) {
            if (!new RegExp(`(?<![\\w-])${parameter.replace(/[\\^$.*+?()[\]{}|-]/g, '\\$&')}(?![\\w-])`).test(expression)) {
              continue;
            }
            if (callsFunction(expression)) {
              return false;
            }
            used.set(parameter, (used.get(parameter) ?? true) && quote === '"' && insideDoubleQuotes(expression));
          }
        }
      }
      if (name !== recipe) {
        if (used.size > 0 && withArguments.has(name)) {
          return false; // the values a dependency receives from its caller are not read
        }
        continue;
      }
      const last = parameters[parameters.length - 1];
      if (args.length > parameters.length && !last?.variadic) {
        return false;
      }
      for (let i = 0; i < args.length; i++) {
        const parameter = i < parameters.length ? parameters[i] : last;
        if (!wordFitsParameter(args[i], parameter !== undefined && used.get(parameter.name) === true)) {
          return false;
        }
      }
    }
  }
  return lines > 0;
}

/** The number of parameters of `recipe` (the most of its definitions), Infinity when the last one is variadic. */
function parameterCapacity(justfile, recipe) {
  let capacity = 0;
  for (const found of splitJustfile(justfile).recipes.filter((candidate) => candidate.name === recipe)) {
    const parameters = parameterList(found.header);
    capacity = Math.max(capacity, parameters[parameters.length - 1]?.variadic ? Infinity : parameters.length);
  }
  return capacity;
}

/** The words of a queue line's options as the shell passes them to the queue: `"--gpu"` and `--gpu` are the same word. */
function optionWords(options) {
  return options
    .trim()
    .split(/\s+/)
    .map((word) => word.replace(/["']/g, ''));
}

/**
 * True when a queue line of `recipe` or of a recipe it depends on can ask for a shared `--gpu` run: its options hold a
 * bare `--gpu`, or are not literal (an expression), or the line is not one that can be read. False when every queue
 * line's options are literal and none has a bare `--gpu` (`--gpu-exclusive`, no GPU option): nothing of the line the
 * recipe runs can be refused by a shared run, so the exact line need not be looked at.
 */
function queueLinesMayShareGpu(justfile, recipe) {
  const parsed = splitJustfile(justfile);
  const checked = new Set([recipe]);
  const pending = [recipe];
  while (pending.length > 0) {
    const name = pending.pop();
    for (const found of parsed.recipes.filter((candidate) => candidate.name === name)) {
      for (const dependency of found.deps) {
        if (!checked.has(dependency)) {
          checked.add(dependency);
          pending.push(dependency);
        }
      }
      for (const line of found.body) {
        const text = line.text.trim();
        if (/^#(?!!)/.test(text)) {
          continue;
        }
        const match = /^[@-]{0,2}\{\{queue\}\}(.*?)\s--\s/.exec(text);
        if (match === null || /\{\{/.test(match[1]) || optionWords(match[1]).includes('--gpu')) {
          return true;
        }
      }
    }
  }
  return false;
}

/**
 * The commands that `just --dry-run <recipe> <args>` shows the recipe would queue: { calls: [{ options, command }] }
 * for each `node <entry> run <options> -- <command>` line, or { failure } with the first line of its error (or
 * 'timed out') when the dry run does not finish. It runs only when a rule asks for the exact line, and `args` must be
 * plain words (no shell expands them).
 */
function dryRunQueueCalls(justfilePath, recipe, args, entry, dryRun = runJustDryRun) {
  let result;
  try {
    result = dryRun(justfilePath, recipe, args);
  } catch (error) {
    return { failure: String(error?.message ?? error).split(/\r?\n/)[0] };
  }
  if (!result || result.error || result.signal || result.status !== 0) {
    const timedOut = !result || result.error?.code === 'ETIMEDOUT' || result.signal !== null && result.signal !== undefined;
    const first = String(result?.stderr ?? '').split(/\r?\n/).find((line) => line.trim() !== '');
    return { failure: timedOut ? 'timed out' : (first ?? `exit code ${result.status}`).trim() };
  }
  const output = [result.stderr, result.stdout].filter((part) => typeof part === 'string' && part !== '').join('\n');
  const escaped = entry.replace(/[.*+?^${}()|[\]\\]/g, '\\$&');
  const pattern = new RegExp(`(?:^|\\s)node\\s+${escaped}\\s+run\\b(.*?)\\s--\\s(.*)$`);
  const calls = [];
  for (const line of output.split(/\r?\n/)) {
    const match = pattern.exec(line);
    if (match !== null) {
      calls.push({ options: match[1].trim().replace(/\s+/g, ' '), command: match[2].trim() });
    }
  }
  return { calls };
}

/** The queue options of a just recipe: { options, gpu, gpuExclusive } or { undecided: why }. */
function recipeQueue(recipe, root, entry, args = [], dryRun = runJustDryRun, rawArgs = args) {
  const justfilePath = findJustfile(root) ?? path.join(root, JustfileName);
  let justfile;
  try {
    justfile = fs.readFileSync(justfilePath, 'utf8');
  } catch (error) {
    return { undecided: `could not read the justfile: ${error.message}` };
  }
  if (typeof entry !== 'string' || entry === '' || !buildQueueLinePattern(entry).test(justfile)) {
    return { undecided: 'the justfile defines no queue variable' };
  }
  const found = new Set();
  for (const body of recipeBodies(justfile, recipe)) {
    const pattern = /\{\{queue\}\}(.*?)\s--\s/g;
    let match;
    while ((match = pattern.exec(body)) !== null) {
      found.add(match[1].trim().replace(/\s+/g, ' '));
    }
  }
  if (found.size === 0) {
    return { undecided: `just ${recipe} does not queue itself` };
  }
  const [options] = [...found];
  if (found.size > 1 || !OptionsPattern.test(options)) {
    const list = Array.isArray(args) ? args : [];
    return resolveDryRunQueue(recipe, justfilePath, entry, list, dryRun, Array.isArray(rawArgs) ? rawArgs : list);
  }
  return parseQueueOptions(options);
}

module.exports = {
  DryRunTimeoutMs,
  JustfileName,
  findJustfile,
  OptionsPattern,
  expandsInShell,
  runJustDryRun,
  buildDryRunQueuePattern,
  buildQueueLinePattern,
  envExposures,
  justVariables,
  recipeBodies,
  queuesEveryLine,
  wordFitsParameter,
  parameterCapacity,
  dryRunQueueCalls,
  optionWords,
  queueLinesMayShareGpu,
  recipeParameters,
  recipeQueue,
};
