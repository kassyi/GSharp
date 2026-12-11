'use strict';

// Hook rules and rewrite support for the built-in just plugin: matches recipes configured in
// plugins[].options.{hookRecipes, hookDryRunRecipes} and inspects the repository justfile for queue options.
//
// Usage: loaded by the hook engine plugin loader when `just` is enabled in job-queue.config.json.

const fs = require('node:fs');
const path = require('node:path');
const {
  dryRunQueueCalls,
  findJustfile,
  optionWords,
  parameterCapacity,
  queueLinesMayShareGpu,
  queuesEveryLine,
  recipeQueue,
  runJustDryRun,
} = require('./justfile.js');

/** just options that take a value. */
const JustValueOptions = [
  '-f',
  '--justfile',
  '-d',
  '--working-directory',
  '--dotenv-path',
  '--dotenv-filename',
  '--shell',
  '--shell-arg',
  '--color',
  '--chooser',
  '--command-color',
  '--list-heading',
  '--list-prefix',
];

const PrintOptions = ['-n', '--dry-run', '-s', '--show', '-l', '--list', '--summary', '--evaluate'];

function isPlainObject(value) {
  return value !== null && typeof value === 'object' && !Array.isArray(value);
}

function defaultUnquote(word) {
  return word.replace(/^["']|["']$/g, '');
}

/** Validates required regex string options for the just hook plugin and compiles them. */
function validateOptions(options) {
  if (!isPlainObject(options)) {
    throw new Error('check-queued-command: just plugin options must be an object');
  }
  const compiled = {};
  for (const key of ['hookRecipes', 'hookDryRunRecipes']) {
    const value = options[key];
    if (typeof value !== 'string' || value === '') {
      throw new Error(`check-queued-command: just plugin options need ${key} (a non-empty regular expression string)`);
    }
    try {
      compiled[key] = new RegExp(value);
    } catch (error) {
      throw new Error(
        `check-queued-command: just plugin options ${key} is not a valid regular expression: ${error.message}`,
      );
    }
  }
  return {
    recipes: compiled.hookRecipes,
    dryRunRecipes: compiled.hookDryRunRecipes,
  };
}

/** The recipe name and token index of a just invocation, after its options. */
function justRecipeCall(list, unquote) {
  for (let i = 1; i < list.length; i++) {
    const arg = unquote(list[i]);
    if (JustValueOptions.includes(arg)) {
      i++;
      continue;
    }
    if (arg === '--set') {
      i += 2;
      continue;
    }
    if (/^\w[\w-]*=/.test(arg)) {
      continue; // a variable assignment before the recipe: just profile=cpu fuzz-diff
    }
    if (!arg.startsWith('-')) {
      return { recipe: arg, index: i };
    }
  }
  return { recipe: '', index: -1 };
}

/** Recipe arguments after `recipeIndex`, dropping unquoted shell redirections. */
function recipeArguments(list, recipeIndex, unquote) {
  const args = [];
  for (let i = recipeIndex + 1; i < list.length; i++) {
    const raw = list[i];
    const quoted = raw.startsWith("'") || raw.startsWith('"');
    if (!quoted) {
      if (/^(?:\d+|&|\*)?>>?$/.test(raw)) {
        i++;
        continue;
      }
      if (/^(?:\d+|&|\*)?>>?\S+$/.test(raw)) {
        continue;
      }
    }
    args.push(unquote(raw));
  }
  return args;
}

/**
 * Judges `just <recipe> ...` for a recipe that queues itself in every command line (`queuesEveryLine`): running it as
 * written is as safe as wrapping it, and the queue then splits its build before the GPU turn, which the wrapped form
 * could not do. Returns `{ allowed: true }`, `{ allowed: false, message }` (the recipe queues itself but this call
 * must not run: the message says why and replaces the generic denial text) or `{ allowed: false }` (not such a call).
 * Only a plain call counts:
 * - the justfile is the one that `just` itself runs from the directory of the command (`findJustfile`, the same one
 *   `recipeQueue` reads) and the recipe queues itself in it;
 * - no option or variable before the recipe (-f, -d, --set and `queue=x` could point it at another justfile or queue);
 * - no directory change before it, in an earlier segment (`cd`, `builtin cd`, `Set-Location`, ...) or by the launch
 *   prefix (`env -C dir`, `env --chdir=dir`), and no `JUST_*` setting in the prefix or an earlier segment (a
 *   `JUST_JUSTFILE` that the session's environment already holds is out of sight); the one exception is a single
 *   leading `cd <plain word> &&` to an existing directory (`engine.leadingCdDirectory()`): `just` then finds its
 *   justfile from that directory;
 * - every argument, as written, passes the allowlist of `queuesEveryLine` (a plain token or one whole quoted string
 *   of plain characters), and there are no more than the recipe takes: `;`, `&`, `|`, `$`, a backtick, a backslash,
 *   `@`, `%` or a line break in an argument would run outside the queue, and just would run an extra word as a recipe;
 * - the line the recipe runs with these arguments is not one that its own `run --gpu` refuses (a second `--filter`, a
 *   `-p:` property: the share check of a plugin, given the line that `just --dry-run` prints, only when an argument is
 *   given, a plugin has the check and a queue line of the recipe can ask for a bare `--gpu`). A dry run that fails
 *   denies with a message of its own.
 * When the command is judged inside `queue-script run -- ...`, the arguments play no part: the recipe in a run is
 * denied whatever they are.
 */
function judgeSelfQueueing(list, recipeIndex, recipe, engine, prefixes, args, reader, dryRun) {
  const known = engine && typeof engine.cwd === 'function' && typeof engine.directoryChanged === 'function';
  if (recipeIndex !== 1 || !known) {
    return { allowed: false };
  }
  let directory = engine.cwd();
  if (engine.directoryChanged()) {
    const leading = typeof engine.leadingCdDirectory === 'function' ? engine.leadingCdDirectory() : null;
    directory = leading === null ? null : path.resolve(engine.cwd(), leading);
    if (directory === null || !fs.existsSync(directory) || !fs.statSync(directory).isDirectory()) {
      return { allowed: false };
    }
  }
  const settings = /JUST_/i;
  const moves = /^(?:--chdir(?:=.*)?|-[A-Za-z]*C.*)$/; // -C, -C./dir, -iC dir: the value may be attached
  if (prefixes.some((word) => settings.test(word) || moves.test(word))) {
    return { allowed: false };
  }
  if (engine.earlierSegments().some((segment) => settings.test(segment))) {
    return { allowed: false };
  }
  const file = findJustfile(directory);
  let justfile;
  try {
    justfile = file === null ? null : fs.readFileSync(file, 'utf8');
  } catch (_error) {
    return { allowed: false }; // no readable justfile: the recipe is judged as before
  }
  if (justfile === null || !queuesEveryLine(justfile, recipe, engine.entry, [])) {
    return { allowed: false };
  }
  const label = `just ${recipe}`;
  const nested = typeof engine.argumentsIgnored === 'function' && engine.argumentsIgnored();
  if (!nested && !queuesEveryLine(justfile, recipe, engine.entry, args)) {
    const capacity = parameterCapacity(justfile, recipe);
    return {
      allowed: false,
      message:
        args.length > capacity
          ? `${label} queues itself, but takes at most ${capacity} argument${capacity === 1 ? '' : 's'}: just would run ` +
            `the extra words as recipes of their own. Give it only the arguments it takes, or queue the command the ` +
            `recipe runs yourself: \`just --dry-run ${recipe} <args>\` prints it.`
          : `${label} queues itself, but these arguments contain characters the hook does not pass into its shell line ` +
            '(allowed: letters, digits, `_.,:=~/+-`, forward slashes in paths; inside quotes also `!` and `*`). ' +
            `Pass plain arguments, or queue the command the recipe runs yourself: \`just --dry-run ${recipe} <args>\` ` +
            'prints the `run` line, which can be run as it is.',
    };
  }
  if (
    !nested &&
    args.length > 0 &&
    typeof engine.hasSharedGpuCheck === 'function' &&
    engine.hasSharedGpuCheck() &&
    queueLinesMayShareGpu(justfile, recipe)
  ) {
    const outcome = sharedRefusal(file, justfile, recipe, args, engine, reader, dryRun);
    if (outcome !== null && outcome.failure !== undefined) {
      return {
        allowed: false,
        message:
          `\`just --dry-run ${recipe} ${args.join(' ')}\` failed (${outcome.failure}), so the hook cannot see the ` +
          'command it runs: check the arguments, or queue the command yourself.',
      };
    }
    if (outcome !== null) {
      const refusal = outcome.refusal;
      const way = /No accepted form/.test(refusal)
        ? `The refusal names no accepted form: queue the command the recipe runs yourself with a name group, or with --gpu-exclusive ` +
          `(\`just --dry-run ${recipe} <args>\` prints it): ${engine.entry} run --gpu-exclusive -- "<command>".`
        : `Queue the test command yourself with the accepted form above, or with a name group, as the shared GPU form ` +
          `(\`just --dry-run ${recipe} <args>\` prints the command): ${engine.entry} run --gpu -- "<command>".`;
      return {
        allowed: false,
        message:
          `${label} queues itself, but its own \`run --gpu\` would refuse these arguments:\n${refusal}\n` +
          `Pass arguments the shared GPU form accepts. ${way}`,
      };
    }
  }
  engine.asWritten(label);
  return { allowed: true };
}

const DryRunMemos = new WeakMap(); // dry-run function -> Map(key -> result): one hook process runs each dry run once

/**
 * The outcome of a plugin's share check for the queue calls of `just --dry-run <recipe> <args>` that ask for a shared
 * `--gpu`: `{ refusal }` with its text, `{ failure }` when the dry run did not finish, or null when it accepts them
 * all. The check is given the words of the printed line as the shell splits them, which is what `run` receives (it
 * quotes them again for its shell). The dry run is memoized per justfile (path and text), recipe and arguments, since the hook judges
 * a command up to three times (check, checkDetailed, the rewrite plan) and each dry run may take 5 s.
 */
function sharedRefusal(justfilePath, justfile, recipe, args, engine, reader, dryRun = runJustDryRun) {
  let memo = DryRunMemos.get(dryRun);
  if (memo === undefined) {
    memo = new Map();
    DryRunMemos.set(dryRun, memo);
  }
  const key = JSON.stringify([justfilePath, justfile, recipe, args]); // the text too: an edited justfile is read again
  if (!memo.has(key)) {
    memo.set(key, dryRunQueueCalls(justfilePath, recipe, args.map(defaultUnquote), engine.entry, dryRun));
  }
  const found = memo.get(key);
  if (found.failure !== undefined) {
    return { failure: found.failure };
  }
  const kind = reader.dialect === 'pwsh' ? 'pwsh' : 'bash';
  for (const { options, command } of found.calls) {
    const words = optionWords(options);
    if (!words.includes('--gpu') || words.includes('--gpu-exclusive')) {
      continue;
    }
    // The words `run` receives: the printed line as the shell splits it
    const refusal = engine.sharedGpuRefusal(
      reader.words(command).map((word) => reader.argumentText(word)),
      kind,
    );
    if (refusal !== null) {
      return { refusal: refusal.trim() };
    }
  }
  return null;
}

/** Builds the `just` recipe command rule from `options.{hookRecipes, hookDryRunRecipes}`. */
function rules(options, engine, dryRun = runJustDryRun) {
  const { recipes, dryRunRecipes } = validateOptions(options);

  const just = {
    matches: ({ name }) => name === 'just',
    reason: (reader, { list, prefixes }) => {
      const unquote = (reader && reader.unquote) || defaultUnquote;
      const { recipe, index } = justRecipeCall(list, unquote);
      if (!recipes.test(recipe)) {
        return null;
      }
      const recipeIndex = list.findIndex((word, position) => position > 0 && unquote(word) === recipe);
      const before = list.slice(1, recipeIndex).map(unquote);
      const after = list.slice(recipeIndex + 1).map(unquote);
      // just --dry-run / --show / --list prints the recipe; dry-run recipes run nothing with --dry-run
      const printsOnly = before.some((arg) => PrintOptions.includes(arg));
      const scriptDryRun = dryRunRecipes.test(recipe) && after.includes('--dry-run');
      if (printsOnly || scriptDryRun) {
        return null;
      }
      // The arguments as written: the recipe line receives them as they are, and the checks read the raw words
      const rawArguments = index >= 0 ? recipeArguments(list, index, (word) => word) : [];
      const judged =
        index >= 0
          ? judgeSelfQueueing(list, index, recipe, engine, prefixes ?? [], rawArguments, reader, dryRun)
          : { allowed: false };
      if (judged.allowed) {
        return null;
      }
      return {
        tool: 'just',
        verb: recipe,
        text: `just ${recipe}`,
        ...(judged.message === undefined ? {} : { message: judged.message }),
      };
    },
  };

  return [just];
}

/** Rewrite decision for `just <recipe>` segments (disabled after a directory change). */
function rewrite(_segment, list, reason, context) {
  if (!/^just(\.exe)?$/i.test(list[0] || '')) {
    return null;
  }
  if (reason.tool !== 'just' || reason.message !== undefined || (context && context.changedDirectory)) {
    return null; // a reason with a message of its own is final: wrapped in run, the recipe's build would run in the turn
  }
  const unquote = (context && typeof context.argumentText === 'function' && context.argumentText) || defaultUnquote;
  const { index } = justRecipeCall(list, unquote);
  const args = index >= 0 ? recipeArguments(list, index, unquote) : [];
  // The words as written, so that a dry run is skipped when the shell would expand one ($P, a glob)
  const rawArgs = index >= 0 ? recipeArguments(list, index, (word) => word) : [];
  return recipeQueue(reason.verb, context.root, context.entry, args, undefined, rawArgs);
}

module.exports = {
  name: 'just',
  runnerTargets: ['just'],
  validateOptions,
  rules,
  rewrite,
};
