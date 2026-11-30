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

/** Parses a non-indented recipe header line, returning its name or null for statements, assignments, or other lines. */
function parseRecipeHeaderName(line) {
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
      return match[1];
    }
  }
  return null;
}

/**
 * Reports where a justfile could expose any environment variable in `names` (case-insensitively) to `recipes`:
 * - any mention at top level (outside comments and recipes),
 * - any mention in a target recipe's attributes, header, or body,
 * - any `set export` or `set dotenv-*` setting anywhere at top level.
 */
function envExposures(justfile, recipes, names) {
  const recipeSet = new Set(recipes);
  const namePatterns = names.map((name) => ({
    name,
    pattern: new RegExp(`(?<![A-Za-z0-9_])${name.replace(/[\\^$.*+?()[\]{}|-]/g, '\\$&')}(?![A-Za-z0-9_])`, 'i'),
  }));
  const unsafeSetting = /^set\s+(export|dotenv-[a-z0-9_-]*)(?:\s|:=|#|$)/i;
  const findings = [];

  const checkNames = (line, lineNo, where) => {
    for (const { name, pattern } of namePatterns) {
      if (pattern.test(line)) {
        findings.push(`line ${lineNo}: ${where} mentions ${name}`);
      }
    }
  };

  const checkTopLevelLine = (line, lineNo) => {
    const setting = unsafeSetting.exec(line);
    if (setting !== null) {
      findings.push(`line ${lineNo}: set ${setting[1]}`);
    }
    checkNames(line, lineNo, 'top-level');
  };

  const lines = justfile.replace(/\r\n/g, '\n').split('\n');
  let currentRecipe = null;
  let pendingAttributes = [];
  let inAttribute = false;

  for (let i = 0; i < lines.length; i++) {
    const line = lines[i];
    const lineNo = i + 1;

    if (currentRecipe !== null) {
      if (line === '' || /^\s/.test(line)) {
        if (recipeSet.has(currentRecipe) && line !== '') {
          checkNames(line, lineNo, `recipe "${currentRecipe}" body`);
        }
        continue;
      }
      currentRecipe = null;
    }

    if (inAttribute) {
      pendingAttributes.push({ line, lineNo });
      if (line.includes(']')) {
        inAttribute = false;
      }
      continue;
    }

    if (/^\s*$/.test(line) || /^\s*#/.test(line)) {
      continue;
    }

    if (/^\[/.test(line)) {
      pendingAttributes.push({ line, lineNo });
      if (!line.includes(']')) {
        inAttribute = true;
      }
      continue;
    }

    const recipeName = parseRecipeHeaderName(line);
    if (recipeName !== null) {
      if (recipeSet.has(recipeName)) {
        for (const attr of pendingAttributes) {
          checkNames(attr.line, attr.lineNo, `recipe "${recipeName}" attribute`);
        }
        checkNames(line, lineNo, `recipe "${recipeName}" header`);
      }
      pendingAttributes = [];
      currentRecipe = recipeName;
      continue;
    }

    for (const attr of pendingAttributes) {
      checkTopLevelLine(attr.line, attr.lineNo);
    }
    pendingAttributes = [];
    checkTopLevelLine(line, lineNo);
  }

  for (const attr of pendingAttributes) {
    checkTopLevelLine(attr.line, attr.lineNo);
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
