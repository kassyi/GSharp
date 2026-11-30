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

/** The queue options of a just recipe: { options, gpu, gpuExclusive } or { undecided: why }. */
function recipeQueue(recipe, root, entry, args = [], dryRun = runJustDryRun, rawArgs = args) {
  const justfilePath = path.join(root, JustfileName);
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
  OptionsPattern,
  expandsInShell,
  runJustDryRun,
  buildDryRunQueuePattern,
  buildQueueLinePattern,
  envExposures,
  justVariables,
  recipeBodies,
  recipeParameters,
  recipeQueue,
};
