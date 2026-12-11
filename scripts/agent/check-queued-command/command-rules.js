'use strict';

// The command rules of check-queued-command.js: which commands must go through the job queue.
//
// A segment (shell-reader.js) is denied when its program, after environment and PowerShell variable assignments,
// groups, launch prefixes (time, env, nohup, timeout, nice, sudo, xargs, exec, !, the PowerShell call and dot
// operators) and shell keywords (if, then, do, else, a { body }, a bash function body), and through Start-Process,
// Invoke-Expression, wsl, shell wrappers (cmd /c, pwsh -Command, bash -c, with their other options; the wrapped string
// is unescaped as its shell does) and programs that run a command given in their arguments (runners from the engine
// or plugins, or a program held in a variable), matches:
//   - a rule returned by an enabled plugin's `hook-rules.js` (evaluated in configuration order), or
//   - node with a script configured via a plugin's `nodeScripts`, unless it only prints (--help, --self-test, --dry-run
//     before any --) or matches an exempt option.
// A segment that runs the configured queue script is allowed with everything quoted in it, and git / gh are left
// alone.
//
// Usage: require('./command-rules.js').createRules(engineConfig, opts) returns
// { check, checkDetailed, isQueueScript }; check(command, dialect) returns the reason texts (empty when allowed), and
// checkDetailed(...) returns structured { tool, verb, text } reasons.

const path = require('node:path');
const { createReader, programName, unquote } = require('./shell-reader.js');
const { DefaultRunners, DefaultRunnerTargets, wrapperRules } = require('./rules/wrappers.js');
const { nodeScriptRules } = require('./rules/node-scripts.js');
const { pluginError } = require('./plugin-loader.js');

const DefaultExemptPrograms = ['git', 'gh'];

/** Programs that change the working directory of the commands after them (lower case, as programName gives them). */
const DirectoryChanges = ['cd', 'pushd', 'popd', 'chdir', 'set-location', 'sl', 'push-location', 'pop-location'];

/** Builds the regex matching `node <queue-script>` from `entry` and any plugin `legacyQueueScripts`. */
function buildQueueScriptPattern(entry, rulePlugins) {
  const names = new Set();
  const addName = (value) => {
    const base = path.basename(String(value).replace(/\\/g, '/'));
    if (base !== '') {
      names.add(base);
    }
  };
  addName(entry);
  for (const plugin of rulePlugins) {
    for (const legacy of plugin.module.legacyQueueScripts || []) {
      addName(legacy);
    }
  }
  const escaped = [...names].map((name) => name.replace(/[.*+?^${}()|[\]\\]/g, '\\$&'));
  return new RegExp(`(^|[\\\\/])(${escaped.join('|')})$`);
}

/** Parses a segment into its target program ({ name, list, args, inner }), an inner brace reason, or null. */
function resolveProgram(reader, segment, nestedReason) {
  const raw = reader.words(segment.trim().replace(/^[({]+\s*/, ''));
  // The closer of a group or subshell may stick to a word: (buildtool test), (buildtool)
  const list = reader.dropPrefixes(raw).map((word) => (/^["']/.test(word) ? word : word.replace(/[)}]+$/, '')));
  if (list.length === 0 || list[0] === '') {
    return null;
  }
  let calledInGroup = false;
  // A group or subexpression after an assignment: $out = (buildtool test), $r = @(buildtool), $o = (& "x.exe" build)
  if (/^[@$]?\(+./.test(list[0])) {
    list[0] = list[0].replace(/^[@$]?\(+/, '');
    if ((list[0] === '&' || list[0] === '.') && list.length > 1) {
      list.shift();
      calledInGroup = true;
    }
  }
  // PowerShell: a quoted string at the start is a value ($tool = "buildtool"), a command only after & or .
  const called =
    calledInGroup || raw.slice(0, Math.max(raw.length - list.length, 0)).some((word) => /^[({]*[&.]$/.test(word));
  if (reader.dialect === 'pwsh' && /^["']/.test(list[0]) && !called) {
    return null;
  }
  // A PowerShell body after the condition: if (...) { buildtool test }, foreach (...) { ... }
  // ... and the body of a bash function: cnt(){ buildtool test; }, cnt() { buildtool test; }
  const brace = list.findIndex(
    (word, index) => (index > 0 && (word === '{' || word.endsWith('{'))) || (index === 0 && /\(\)\{$/.test(word)),
  );
  if (brace >= 0 && !/^["']/.test(list[brace])) {
    const inner = nestedReason(list.slice(brace + 1).join(' '), reader);
    if (inner !== null) {
      return { name: '', list: [], args: [], inner };
    }
  }
  const name = programName(list[0]);
  // The closer of a group or subshell may stick to the last word: (buildtool build)
  const args = list.slice(1).map((word) => unquote(word).replace(/[)}]+$/, ''));
  // The words dropped before the program (assignments, env and its options, timeout ...): a rule may read them
  const prefixes = raw.slice(0, Math.max(raw.length - list.length, 0));
  return { name, list, args, prefixes, inner: null };
}

/** Creates the command rule evaluator bound to the loaded `engineConfig`. */
function createRules(engineConfig, { tolerant = false, onError = null } = {}) {
  const reportError = (error) => {
    if (!tolerant) {
      throw error;
    }
    if (typeof onError === 'function') {
      onError(error);
    }
  };

  const exemptPrograms = DefaultExemptPrograms;
  const queueScriptPattern = buildQueueScriptPattern(engineConfig.entry, engineConfig.rulePlugins);

  /** The first structured reason of a nested command, or null. */
  function nestedReason(command, reader) {
    if (command === '') {
      return null;
    }
    const reasons = checkDetailedWithReader(command, reader);
    return reasons.length > 0 ? reasons[0] : null;
  }

  const runners = new Set(DefaultRunners);
  const runnerTargets = new Set(DefaultRunnerTargets);
  for (const plugin of engineConfig.rulePlugins) {
    for (const r of plugin.module.runners || []) {
      runners.add(r);
    }
    for (const target of plugin.module.runnerTargets || []) {
      runnerTargets.add(target);
    }
  }

  const { shellWrappers, runners: runnerRules } = wrapperRules(
    { nestedReason, segmentReason },
    { runners: [...runners], runnerTargets: [...runnerTargets] },
  );

  // What the rules may ask about the command being judged (reset by each checkDetailed call)
  let directoryChanged = false; // an earlier segment changed the directory: the segments after it run elsewhere
  let earlier = []; // the earlier segments, as written
  let workingDirectory = process.cwd(); // where the command runs
  let asWritten = []; // what a rule let run as written because the command queues itself
  let ignoringArguments = false; // judging the command inside `queue-script run -- ...`: arguments play no part
  let leadingCd = null; // { segment, dir, base, changedBefore }: the command starts with `cd <plain word> &&`

  const engineApi = {
    nestedReason,
    segmentReason,
    entry: engineConfig.entry,
    // The folder of job-queue.config.json (the repository root), for rules that read a file of the repository
    configRoot: engineConfig.configRoot,
    // The calls below are for rule.reason(): they answer for the command being judged
    // Whether an earlier segment changed the directory
    directoryChanged: () => directoryChanged,
    // The earlier segments of the command, as written (to look for a setting in the environment)
    earlierSegments: () => [...earlier],
    // The directory the command runs in (the one of the hook payload; the process directory when none is given)
    cwd: () => workingDirectory,
    // A rule that returned null because the command queues itself calls this with a label (`name`): the rewrite then
    // leaves the command to run as written, and never wraps it in the queue together with other commands
    asWritten: (label) => asWritten.push(String(label)),
    // True while the command inside `queue-script run -- ...` is judged: a rule that lets a self-queueing command run
    // as written only for plain arguments then judges the call without them (nested in a run, it is wrong anyway)
    argumentsIgnored: () => ignoringArguments,
    // The directory word when the only directory change before the segment being judged is one leading
    // `cd <plain word> &&` of the command (the form a build split accepts), else null
    leadingCdDirectory: () =>
      leadingCd !== null &&
      directoryChanged &&
      !leadingCd.changedBefore &&
      earlier.length === leadingCd.base + 1 &&
      earlier[leadingCd.base] === leadingCd.segment
        ? leadingCd.dir
        : null,
    // Whether an enabled plugin can say that `run --gpu` would refuse a command (its `sharedGpuRefusal`)
    hasSharedGpuCheck: () => sharedGpuPlugins.length > 0,
    // The refusal text of `run --gpu` for the words `run` receives after `--` (already split by the shell), run in
    // dialect `kind`, or null when it would accept them (or no plugin checks); a check that throws counts as a refusal
    sharedGpuRefusal: (words, kind = 'bash') => {
      const shell = kind === 'pwsh' ? 'pwsh' : 'bash';
      for (const plugin of sharedGpuPlugins) {
        try {
          const text = plugin.module.sharedGpuRefusal(words, shell, plugin.options);
          if (text !== null && text !== undefined) {
            return String(text);
          }
        } catch (error) {
          reportError(pluginError(plugin.name, 'sharedGpuRefusal()', error));
          return 'the share check failed';
        }
      }
      return null;
    },
    api: (name) => engineConfig.apiByName.get(name),
  };

  const sharedGpuPlugins = engineConfig.rulePlugins.filter((plugin) => typeof plugin.module.sharedGpuRefusal === 'function');
  const pluginRules = [];
  for (const plugin of engineConfig.rulePlugins) {
    if (typeof plugin.module.rules !== 'function') {
      continue;
    }
    try {
      const list = plugin.module.rules(plugin.options, engineApi);
      if (
        !Array.isArray(list) ||
        list.some((item) => !item || typeof item.matches !== 'function' || typeof item.reason !== 'function')
      ) {
        throw new Error(`check-queued-command: plugin ${plugin.name} rules() must return { matches, reason } objects`);
      }
      pluginRules.push(...list.map((rule) => ({ rule, owner: plugin.name })));
    } catch (error) {
      reportError(pluginError(plugin.name, 'rules()', error));
    }
  }

  const nodeRules = [];
  for (const plugin of engineConfig.rulePlugins) {
    if (plugin.module.nodeScripts !== undefined) {
      nodeRules.push(...nodeScriptRules(plugin.module.nodeScripts));
    }
  }

  // Each entry: { rule, owner }, owner being the plugin that supplied the rule (null for the engine's own rules)
  const engineRule = (rule) => ({ rule, owner: null });
  const ProgramRules = [
    ...shellWrappers.map(engineRule),
    ...pluginRules,
    ...runnerRules.map(engineRule),
    ...nodeRules.map(engineRule),
  ];

  /** The reason a segment needs the queue, or null. */
  function segmentReason(segment, reader) {
    const program = resolveProgram(reader, segment, nestedReason);
    if (program === null) {
      return null;
    }
    if (program.inner !== null) {
      return program.inner;
    }
    for (const { rule, owner } of ProgramRules) {
      const failed = (part, error) => reportError(owner === null ? error : pluginError(owner, part, error));
      let matched;
      try {
        matched = rule.matches(program, reader);
      } catch (error) {
        failed('matches()', error);
        continue;
      }
      if (!matched) {
        continue;
      }
      try {
        const reason = rule.reason(reader, program);
        if (reason !== null && (typeof reason !== 'object' || typeof reason.text !== 'string')) {
          throw new Error('a rule reason must be null or an object with a text string');
        }
        return reason;
      } catch (error) {
        failed('reason()', error);
        continue;
      }
    }
    return null;
  }

  /** True when a command word list runs the project's queue script via node. */
  function isQueueScript(list) {
    return (
      list.length > 1 &&
      programName(list[0] || '') === 'node' &&
      queueScriptPattern.test(unquote(list[1] || ''))
    );
  }

  /** True when the segment runs the queue script or an exempt program (such as git / gh). */
  function isExempt(segment, reader) {
    const list = reader.dropPrefixes(reader.words(segment.trim()));
    if (list.length === 0) {
      return true;
    }
    if (exemptPrograms.includes(programName(list[0]))) {
      return true;
    }
    return isQueueScript(list);
  }

  /** `{ segment, dir, base, changedBefore }` when `command` starts with `cd <plain word> &&`, else null. */
  function leadingCdOf(command, reader) {
    const found = [];
    const segments = reader.splitSegments(command, found);
    if (segments.length < 2 || found.length === 0 || found[0].kind !== '&&') {
      return null;
    }
    const words = reader.words(segments[0].trim());
    if (words.length !== 2 || programName(words[0]) !== 'cd' || !/^[A-Za-z0-9_./][A-Za-z0-9_./-]*$/.test(words[1])) {
      return null;
    }
    return { segment: segments[0], dir: words[1], base: earlier.length, changedBefore: directoryChanged };
  }

  /**
   * The reason for `queue-script run [options] -- <command>` when <command> queues itself (a rule called `asWritten`
   * for it): inside the job it would take no turn of its own and its build could not be split before the GPU turn.
   * Null for every other segment. The state the inner check changes is restored.
   */
  function queuedSelfQueueingReason(segment, reader) {
    const list = reader.dropPrefixes(reader.words(segment.trim()));
    const dash = isQueueScript(list) ? list.findIndex((word) => unquote(word) === '--') : -1;
    if (dash < 0 || dash === list.length - 1) {
      return null;
    }
    const saved = { directoryChanged, earlier: [...earlier], asWritten, ignoringArguments, leadingCd };
    asWritten = [];
    ignoringArguments = true; // the arguments of the nested call play no part: a self-queueing recipe is wrong there
    // The text job-queue.js receives: the shell has undone the quotes and escapes of the words after `--`
    const inner = list.slice(dash + 1).map((word) => reader.argumentText(word)).join(' ');
    leadingCd = leadingCdOf(inner, reader) ?? leadingCd; // `run -- "cd x && just ..."` is the same as without cd
    const innerReasons = checkDetailedWithReader(inner, reader);
    const labels = asWritten;
    ({ directoryChanged, earlier, asWritten, ignoringArguments, leadingCd } = saved);
    if (labels.length === 0) {
      // A queue run inside this one that holds a self-queueing recipe is as wrong as the recipe here
      return innerReasons.find((reason) => reason.tool === 'queue' && reason.verb === 'run') ?? null;
    }
    const names = labels.join(', ');
    return {
      tool: 'queue',
      verb: 'run',
      text: `${names} inside ${engineConfig.entry} run`,
      message:
        `${names} queues itself: run it as it is, not through ${engineConfig.entry} run, ` +
        'so that the queue can split its build before the GPU turn and hold the GPU for the tests alone.',
    };
  }

  /** The structured reasons for one command using an explicit shell reader. */
  function checkDetailedWithReader(command, reader) {
    const reasons = [];
    const seen = new Set();
    const add = (reason) => {
      // The same text with another message is another denial: the one with a message must not be lost
      const key = `${reason?.text}\0${reason?.message ?? ''}`;
      if (reason !== null && !seen.has(key)) {
        seen.add(key);
        reasons.push(reason);
      }
    };
    for (const segment of reader.splitSegments(command)) {
      // A substitution runs even inside an exempt command: git commit -m "$(buildtool test)"
      reader.substitutions(segment).forEach((body) => {
        // The shell that runs a substitution is a child: its cd does not move this one
        const outer = { directoryChanged, earlier: [...earlier] };
        checkDetailedWithReader(body, reader).forEach(add);
        ({ directoryChanged, earlier } = outer);
      });
      if (!isExempt(segment, reader)) {
        add(segmentReason(segment, reader));
      } else {
        add(queuedSelfQueueingReason(segment, reader));
      }
      directoryChanged = directoryChanged || changesDirectory(segment, reader);
      earlier.push(segment);
    }
    return reasons;
  }

  /** True when the segment runs cd, pushd, Set-Location or another program of DirectoryChanges (also after builtin). */
  function changesDirectory(segment, reader) {
    const list = reader.dropPrefixes(reader.words(segment.trim().replace(/^[({]+\s*/, '')));
    while (list.length > 1 && ['builtin', 'command'].includes(programName(list[0]))) {
      list.shift();
    }
    return list.length > 0 && DirectoryChanges.includes(programName(list[0]));
  }

  /**
   * The structured reasons (`{ tool, verb, text }`) the command needs the queue (empty when it may run as it is).
   * `kind` is the shell dialect ('bash', 'pwsh', 'cmd'); nested commands keep the dialect of their caller unless a
   * shell wrapper names another. `state` describes where the command runs: `cwd` (default: the process directory),
   * `changedDirectory` (it runs after a directory change) and `earlier` (the segments that ran before it).
   */
  function checkDetailed(command, kind = 'bash', state = {}) {
    directoryChanged = state.changedDirectory === true;
    earlier = Array.isArray(state.earlier) ? [...state.earlier] : [];
    workingDirectory = typeof state.cwd === 'string' && state.cwd !== '' ? state.cwd : process.cwd();
    asWritten = [];
    ignoringArguments = false;
    const reader = createReader(kind);
    leadingCd = leadingCdOf(command, reader);
    return checkDetailedWithReader(command, reader);
  }

  /** The reason texts the command needs the queue (empty when it may run as it is). */
  function check(command, kind = 'bash', state = {}) {
    return checkDetailed(command, kind, state).map((reason) => reason.text);
  }

  /** The labels rules gave through `asWritten` while the last checkDetailed call judged its command. */
  function usedAsWritten() {
    return [...asWritten];
  }

  return {
    check,
    checkDetailed,
    usedAsWritten,
    isQueueScript,
  };
}

module.exports = { createRules, DirectoryChanges };
