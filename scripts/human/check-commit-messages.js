#!/usr/bin/env node
// Fails when a pull request carries a commit whose message does not follow the repository's Conventional Commits
// format, or when a pull request title does not follow the header rule:
//   Header: <type>(<scope>)[!]: <description>  (or Revert "..." from git revert)
//   Body:   - Details of changes:
//           - Technical background:
//           (and for fix commits: - Symptom:, - Cause:, - Solution:)
// The header follows the grammar of Conventional Commits 1.0.0; the body sections are those of the commit.en skill.
// A commit made before RulesCutoff keeps the earlier rule (subject only, scope optional). --hook reads the command
// with the shell reader of check-queued-command.js.
// Usage:
//   node scripts/human/check-commit-messages.js [--base <ref> [--head <ref>]] [--title <text>] [--github]
//   node scripts/human/check-commit-messages.js (--message <text> | --file <path> | --hook | --self-test)
'use strict';

const fs = require('fs');
const { execFileSync } = require('child_process');
const path = require('path');

const helpText = [
    'Usage: node scripts/human/check-commit-messages.js [--base <ref> [--head <ref>]] [--title <text>] [--github]',
    '       node scripts/human/check-commit-messages.js (--message <text> | --file <path> | --hook | --self-test)',
    '',
    '  --base       The base branch (for example origin/main); the commits of <base>..<head> are checked.',
    '  --head       The tip to check (default: HEAD).',
    '  --title      A pull request title to check against the header rule (<type>(<scope>)[!]: <description>).',
    '  --message    A full commit message string to check (header and required body sections).',
    '  --file       A file containing a commit message to check.',
    '  --hook       PreToolUse hook for Claude Code and Antigravity on git commit and gh pr create/edit.',
    '  --github     Print a GitHub Actions ::error annotation per rejected commit or title.',
    '  --self-test  Run parser, validator and hook self-tests and exit.',
    '  --help       Show this help.',
    '',
    'Accepted commit format:',
    '  <type>(<scope>)[!]: <description>',
    '',
    '  - Details of changes:',
    '    - <what changed>',
    '  - Technical background:',
    '    - <why the change was needed>',
    '  (plus - Symptom:, - Cause:, - Solution: when <type> is fix)',
    '',
    'Allowed types: feat, fix, docs, style, refactor, perf, test, build, ci, chore, revert (and Revert "...").',
    'Scope is required and must be a single lowercase word ([a-z0-9-]+).',
].join('\n');

const types = ['feat', 'fix', 'docs', 'style', 'refactor', 'perf', 'test', 'build', 'ci', 'chore', 'revert'];
// The commit that brought in the required scope and body sections. A commit descends from it once its branch was made
// from, or merged, a main that has it; the commits of older branches keep the earlier rule (a Conventional Commits
// subject, scope optional, no body rule), so that the branches open when the rule came in need no rewording. Ancestry,
// not a date: an author date survives a rebase and a committer date changes on an amend.
const RulesCutoff = '220618bd605020b4d2b153e3f3c08d49b292b82d';
const revertSubject = /^Revert ".+"$/;
const wipSubject = /^\s*(?:wip\b|fixup!|squash!|amend!)/i;
// The Conventional Commits 1.0.0 header: type, scope, breaking indicator, separator, subject.
const headerPattern = /^(?<type>[A-Za-z]+)(?<scopePart>\([^()]*\))?(?<breaking>!)?(?<sep>:\s*)(?<subject>.*)$/;
const scopePattern = /^[a-z0-9-]+$/;
const sectionHeaderPattern = /^[ \t]*-[ \t]+(Details of changes|Technical background|Symptom|Cause|Solution):[ \t]*(.*)$/;
const footerLinePattern = /^(?:Fixes|Closes|Resolves|Part of|Refs?|Co-authored-by:|Signed-off-by:)[ \t]*(?:#\d+|\S)/i;
const templatePlaceholder = /^\[.*\]$/;

function requiredSectionsFor(type) {
    return type === 'fix'
        ? ['Details of changes', 'Technical background', 'Symptom', 'Cause', 'Solution']
        : ['Details of changes', 'Technical background'];
}

function parseCommitMessage(raw) {
    const text = String(raw || '');
    const hasBom = text.startsWith('\uFEFF');
    const normalized = text.replace(/\r\n/g, '\n').replace(/\n+$/, '');
    const lines = normalized.split('\n');
    const header = lines[0] || '';
    const secondLine = lines.length > 1 ? lines[1] : null;
    const bodyLines = lines.length > 2 ? lines.slice(2) : [];
    const isRevert = revertSubject.test(header);
    const match = headerPattern.exec(header);

    let type = null;
    let scope = null;
    let breaking = false;
    let sep = null;
    let subject = '';
    if (match && match.groups) {
        type = match.groups.type;
        scope = match.groups.scopePart !== undefined ? match.groups.scopePart.slice(1, -1) : null;
        breaking = Boolean(match.groups.breaking);
        sep = match.groups.sep;
        subject = match.groups.subject;
    }

    const sections = new Map();
    let currentSection = null;
    let fence = null;
    for (const line of bodyLines) {
        const fenceMatch = /^ {0,3}(`{3,}|~{3,})/.exec(line);
        if (fenceMatch) {
            if (fence === null) {
                fence = fenceMatch[1];
            } else if (line.trimStart().startsWith(fence[0].repeat(fence.length))) {
                fence = null;
            }
            if (currentSection) sections.get(currentSection).push(line.trim());
            continue;
        }
        if (fence !== null) {
            if (currentSection && line.trim() !== '') sections.get(currentSection).push(line.trim());
            continue;
        }

        const secMatch = sectionHeaderPattern.exec(line);
        if (secMatch) {
            currentSection = secMatch[1];
            if (!sections.has(currentSection)) sections.set(currentSection, []);
            const inline = secMatch[2].trim();
            if (inline && !templatePlaceholder.test(inline)) sections.get(currentSection).push(inline);
            continue;
        }
        const trimmed = line.trim();
        if (trimmed === '') continue;
        if (footerLinePattern.test(trimmed)) {
            currentSection = null;
            continue;
        }
        if (currentSection) {
            const content = trimmed.replace(/^[-*]\s*/, '').trim();
            if (content && !templatePlaceholder.test(content)) sections.get(currentSection).push(content);
        }
    }

    return {
        hasBom,
        header,
        secondLine,
        bodyLines,
        isRevert,
        matchedHeader: Boolean(match),
        type,
        scope,
        breaking,
        sep,
        subject,
        sections,
    };
}

// options.title: a pull request title (one line, no body). options.requireBody: check the body sections (default
// true). options.legacy: the rule of a commit made before RulesCutoff: a Conventional Commits subject whose scope may
// be left out, with no body rule.
function validateCommitMessage(raw, options = {}) {
    const legacy = options.legacy === true;
    const requireBody = !legacy && (options.requireBody !== undefined ? options.requireBody : true);
    const parsed = parseCommitMessage(raw);
    const errors = [];

    if (parsed.hasBom) {
        errors.push('must not start with a UTF-8 byte order mark (BOM)');
        return errors;
    }
    if (options.title === true && parsed.secondLine !== null) {
        errors.push('pull request title must be a single line');
        return errors;
    }
    if (parsed.isRevert) {
        return errors;
    }
    if (wipSubject.test(parsed.header)) {
        errors.push('work-in-progress or autosquash subject (wip, fixup!, squash!, amend!) is not allowed');
        return errors;
    }
    if (!parsed.matchedHeader) {
        errors.push('subject must match <type>(<scope>)[!]: <description>');
        return errors;
    }
    if (!types.includes(parsed.type)) {
        errors.push(`type "${parsed.type}" must be one of: ${types.join(', ')}`);
    }
    if (parsed.scope === null) {
        if (!legacy) {
            errors.push(`scope is required (expected ${parsed.type}(<scope>): <description>)`);
        }
    } else if (parsed.scope === '') {
        errors.push(`scope must not be empty (expected ${parsed.type}(<scope>): <description>)`);
    } else if (!scopePattern.test(parsed.scope)) {
        errors.push(`scope "${parsed.scope}" must be a single lowercase word ([a-z0-9-]+)`);
    }
    if (parsed.sep !== ': ' || parsed.subject.length === 0 || /^\s/.test(parsed.subject)) {
        errors.push('description after ": " must start with a non-whitespace character');
    } else if (!legacy && parsed.subject.trimEnd().endsWith('.')) {
        errors.push('subject description must not end with a period');
    }

    if (!requireBody) {
        return errors;
    }

    const reqSections = requiredSectionsFor(parsed.type);
    const reqLabels = reqSections.map((s) => `- ${s}:`).join(', ');
    if (parsed.secondLine === null) {
        errors.push(`commit body is missing (required sections: ${reqLabels})`);
        return errors;
    }
    if (parsed.secondLine.trim() !== '') {
        errors.push('line 2 must be blank (separate the subject and body with an empty line)');
    }
    const missing = reqSections.filter((s) => !parsed.sections.has(s));
    if (missing.length > 0) {
        errors.push(`missing required body section(s): ${missing.map((s) => `- ${s}:`).join(', ')}`);
    }
    const empty = reqSections.filter((s) => parsed.sections.has(s) && parsed.sections.get(s).length === 0);
    if (empty.length > 0) {
        errors.push(`empty body section(s): ${empty.map((s) => `- ${s}:`).join(', ')}`);
    }
    return errors;
}

// The shell reader of check-queued-command.js: splits a command at &&, ||, ;, | and line breaks, reads the quotes of
// the tool's dialect, skips heredoc bodies and sees through wrappers (bash -c, pwsh -Command) and launch prefixes. Only
// --hook needs it; the CI modes run without it.
let shellReader = null;
try {
    shellReader = require('../agent/check-queued-command/shell-reader.js');
} catch (error) {
    shellReader = null;
    process.stderr.write(`check-commit-messages: the shell reader could not be loaded: ${error.message}\n`);
}

// The text a word passes on, or null when the shell computes it ($VAR, $(...), a here-string): such a message cannot be
// checked before it exists, and CI checks the commit. The one computed form read here is the body of
// "$(cat <<'EOF' ... EOF)", the usual way to pass a multi-line message.
function literalArgument(raw, r) {
    if (raw === '@here-string') {
        return null;
    }
    // PowerShell turns `n, `r and `t into control characters in double quotes; the reader keeps only the letter
    const word = r.dialect === 'pwsh' ? raw.replace(/`n/g, '\n').replace(/`r/g, '\r').replace(/`t/g, '\t') : raw;
    const text = r.argumentText(word);
    const heredoc = /^\$\(cat <<-?[ \t]*['"]?([A-Za-z_]\w*)['"]?\r?\n([\s\S]*?)\r?\n[ \t]*\1[ \t]*\r?\n?\)$/.exec(text);
    if (heredoc !== null) {
        return heredoc[2].includes('$(') ? null : heredoc[2];
    }
    return /\$/.test(word.replace(/'[^']*'/g, '')) ? null : text;
}

// The commit of one `git [global options] commit ...` word list, or null when it is not a commit. Its text is null when
// the message comes from an editor, another commit or stdin, or the shell computes it.
function gitCommitTarget(list, cwd, r) {
    let i = 1;
    // The directory git runs in: each -C <dir> is resolved against the one before it, as git does
    let dir = cwd;
    let amend = false;
    for (; i < list.length; i++) {
        const option = r.argumentText(list[i]);
        if (option === '-C' && i + 1 < list.length) {
            dir = path.resolve(dir, r.argumentText(list[++i]));
        } else if (['-c', '--git-dir', '--work-tree', '--namespace', '--exec-path'].includes(option)) {
            i++;
        } else if (!option.startsWith('-')) {
            break;
        }
    }
    if (i >= list.length || r.argumentText(list[i]) !== 'commit') {
        return null;
    }

    // A commit whose message is not known here (an editor, another commit, stdin, a computed value): its staged files
    // are still checked, its message is left to CI.
    const unread = () => ({ kind: 'commit', text: null, allowHeaderOnly: false, dir, amend });
    const messages = [];
    let file = null;
    for (let j = i + 1; j < list.length; j++) {
        const raw = list[j];
        const word = r.argumentText(raw);
        const next = () => (j + 1 < list.length ? list[++j] : null);
        if (word === '--') {
            break;
        }
        if (word === '--amend') {
            amend = true;
        }
        if (/^--(no-edit|fixup|squash|reuse-message|reedit-message|allow-empty-message)\b/.test(word)) {
            return unread();
        }
        if (word === '-m' || word === '--message') {
            messages.push(next());
        } else if (word.startsWith('--message=')) {
            messages.push(raw.slice(raw.indexOf('=') + 1));
        } else if (word === '-F' || word === '--file') {
            file = next();
        } else if (word.startsWith('--file=')) {
            file = raw.slice(raw.indexOf('=') + 1);
        } else if (/^-[A-Za-z]/.test(word)) {
            // A cluster of short options: -qam "msg", -am"msg", -sF file; -c / -C reuse another commit's message
            for (let k = 1; k < word.length; k++) {
                const letter = word[k];
                if (letter === 'c' || letter === 'C') {
                    return unread();
                }
                if (letter === 'm' || letter === 'F') {
                    const attached = raw.slice(raw.indexOf(letter, 1) + 1);
                    const value = attached !== '' ? attached : next();
                    if (letter === 'm') {
                        messages.push(value);
                    } else {
                        file = value;
                    }
                    break;
                }
            }
        }
    }

    let text = null;
    if (messages.length > 0) {
        const parts = messages.map((raw) => (raw === null ? null : literalArgument(raw, r)));
        if (parts.includes(null)) {
            return unread();
        }
        text = parts.join('\n\n');
    } else if (file !== null) {
        const name = literalArgument(file, r);
        if (name === null || name === '-') {
            return unread();
        }
        // git reads -F <file> after it has moved to the -C directory
        const fullPath = path.resolve(dir, name);
        try {
            text = fs.readFileSync(fullPath, 'utf8');
        } catch {
            return unread();
        }
    }
    return text === null ? unread() : { kind: 'commit', text, allowHeaderOnly: isMergeCommitMessage(text), dir, amend };
}

// The title of one `gh pr create|edit ... --title <t>` word list, or null.
function ghPrTitle(list, r) {
    if (r.argumentText(list[1] || '') !== 'pr' || !['create', 'edit'].includes(r.argumentText(list[2] || ''))) {
        return null;
    }
    for (let j = 3; j < list.length; j++) {
        const word = r.argumentText(list[j]);
        const raw =
            word === '--title' || word === '-t'
                ? list[j + 1] || null
                : word.startsWith('--title=')
                  ? list[j].slice(list[j].indexOf('=') + 1)
                  : undefined;
        if (raw !== undefined) {
            const text = raw === null ? null : literalArgument(raw, r);
            return text === null ? null : { kind: 'title', text };
        }
    }
    return null;
}

// The commit messages and pull request titles a command would create, read in the tool's dialect ('bash' or 'pwsh'):
// every git commit and gh pr create / edit of every segment, also inside $( ), bash -c and pwsh -Command.
function hookTargets(command, kind, cwd) {
    if (shellReader === null) {
        return [];
    }
    const r = shellReader.createReader(kind);
    const targets = [];
    // The directory is scoped: a queued command (a substitution, a shell wrapper's string) and a bash `( ... )` group
    // start from the directory they begin in, and a `cd` inside them is dropped when they end.
    const pending = [{ text: command, dir: cwd }];
    while (pending.length > 0) {
        const item = pending.shift();
        // The directory a later segment runs in after `cd <dir> &&`, and the directories to restore at each `)`
        let dir = item.dir;
        const groups = [];
        for (const segment of r.splitSegments(item.text)) {
            const edges = r.subshellEdges(segment);
            for (let k = 0; k < edges.opens; k++) {
                groups.push(dir);
            }
            pending.push(...r.substitutions(segment).map((text) => ({ text, dir })));
            const list = r.dropPrefixes(r.words(edges.command));
            const name = list.length === 0 ? '' : r.programName(list[0]);
            const shellIndex = list.length === 0 ? -1 : r.shellCommandIndex(name, list);
            if (shellIndex > 0 && shellIndex < list.length) {
                pending.push({ text: r.argumentText(list[shellIndex]), dir });
            } else if (name === 'cd' && list.length === 2) {
                dir = path.resolve(dir, r.argumentText(list[1]));
            } else if (list.length > 0) {
                const target =
                    name === 'git' ? gitCommitTarget(list, dir, r) : name === 'gh' ? ghPrTitle(list, r) : null;
                if (target !== null) {
                    targets.push(target);
                }
            }
            for (let k = 0; k < edges.closes && groups.length > 0; k++) {
                dir = groups.pop();
            }
        }
    }
    return targets;
}

function isMergeCommitMessage(text) {
    const firstLine = String(text || '').split(/\r?\n/)[0] || '';
    return /^chore\(merge\): merge\b/i.test(firstLine);
}

function commandDirectory(input, antigravity, processCwd) {
    if (input.cwd) return input.cwd;
    if (antigravity && input.toolCall && input.toolCall.args) {
        const args = input.toolCall.args;
        if (typeof args.Cwd === 'string' && args.Cwd !== '') return args.Cwd;
        if (Array.isArray(input.workspacePaths) && typeof input.workspacePaths[0] === 'string') {
            return input.workspacePaths[0];
        }
    }
    return processCwd;
}

// git run in the command's directory; null when git fails (not a repository, no origin/main). Both checks below are
// about the content of a commit, not its format, so a failing git lets the commit through: CI checks the snapshot files
// again, and the fix count is a prompt to stop and think, not a gate.
function gitInDirectory(cwd) {
    return (args) => {
        try {
            return execFileSync('git', ['-C', cwd, ...args], {
                encoding: 'utf8',
                stdio: ['ignore', 'pipe', 'ignore'],
                timeout: 2000,
            });
        } catch {
            return null;
        }
    };
}

const receivedSnapshot = /\.received\./;

// Verify writes *.received.* next to the snapshot it failed; it is test output and never part of a commit (a snapshot
// is approved by reading the diff and updating *.verified.*).
function stagedSnapshotErrors(git) {
    const staged = git(['diff', '--cached', '--name-only', '--diff-filter=ACMR']);
    const files = staged === null ? [] : staged.split(/\r?\n/).filter((name) => receivedSnapshot.test(name));
    return files.length === 0
        ? []
        : [
              `stages snapshot test output, which is never committed: ${files.join(', ')}. ` +
                  'Unstage it (git restore --staged <file>); approve a snapshot by reading the diff and updating the .verified file.',
          ];
}

// The first fix commit of a branch for an issue that already has two or more fix pull requests merged asks for the
// invariant those fixes broke, written as one sentence (form-coverage-matrix §4). The issue is the one in the branch
// name (<type>/issue-<n>-<slug>); a branch without one is not checked.
function repeatedFixErrors(text, git, amend) {
    const header = headerPattern.exec(String(text).split(/\r?\n/)[0] || '');
    if (header === null || header.groups.type !== 'fix' || /^[ \t]*-[ \t]*Invariant:[ \t]*\S/m.test(text)) {
        return [];
    }
    const branch = (git(['rev-parse', '--abbrev-ref', 'HEAD']) || '').trim();
    const issue = /(?:^|\/)issue-(\d+)(?:-|$)/.exec(branch);
    if (issue === null) {
        return [];
    }
    // --amend replaces HEAD, so HEAD itself is not an earlier fix of the branch
    const branchLog = git(['log', '--no-merges', '--format=%s', amend ? 'origin/main..HEAD^' : 'origin/main..HEAD']);
    const merges = git(['log', '--merges', '--format=%s', 'origin/main']);
    if (branchLog === null || merges === null || branchLog.split(/\r?\n/).some((subject) => /^fix\b/.test(subject))) {
        return [];
    }
    const earlier = new RegExp(`from \\S+/fix/issue-${issue[1]}(?:-|$)`);
    const merged = merges.split(/\r?\n/).filter((subject) => earlier.test(subject) && !subject.endsWith(`/${branch}`));
    if (merged.length < 2) {
        return [];
    }
    return [
        `is the first fix on ${branch}, and ${merged.length} fix pull requests for #${issue[1]} are already merged. ` +
            'Before a third patch, write the invariant those fixes broke as one sentence and check that this change ' +
            'makes it hold for every form (.agents/skills/form-coverage-matrix/SKILL.md, section 4). ' +
            'Put it in the body under "- Technical background:" as "  - Invariant: <sentence>".',
    ];
}

function hookAnswer(input, processCwd = process.cwd(), git = gitInDirectory) {
    const antigravity = input.toolCall !== undefined;
    const command = antigravity
        ? String((input.toolCall.args && input.toolCall.args.CommandLine) || '')
        : input.tool_input && typeof input.tool_input.command === 'string'
          ? input.tool_input.command
          : '';
    if (!command) return null;
    const cwd = commandDirectory(input, antigravity, processCwd);
    const kind = antigravity || input.tool_name === 'PowerShell' ? 'pwsh' : 'bash';
    const targets = hookTargets(command, kind, cwd);
    const findings = targets
        .filter((target) => target.text !== null)
        .map((target) => ({
            target,
            errors: validateCommitMessage(target.text, {
                title: target.kind === 'title',
                requireBody: target.kind === 'commit' && !target.allowHeaderOnly,
            }),
        }))
        .filter((finding) => finding.errors.length > 0);
    // Each commit is checked in the directory git commits in (git -C <dir> commit ...)
    const contentErrors = targets
        .filter((target) => target.kind === 'commit')
        .flatMap((target) => {
            const run = git(target.dir);
            const subject = target.text === null ? 'whose message is not read here' : `"${target.text.split(/\r?\n/)[0]}"`;
            const fixErrors = target.text === null ? [] : repeatedFixErrors(target.text, run, target.amend);
            return [...stagedSnapshotErrors(run), ...fixErrors].map((error) => `Commit ${subject} ${error}`);
        });
    if (findings.length === 0 && contentErrors.length === 0) return null;

    const formatReason =
        findings.length === 0
            ? []
            : [
                  ...findings.flatMap(({ target, errors }) => [
                      `${target.kind === 'title' ? 'Pull request title' : 'Commit message'} "${target.text.split(/\r?\n/)[0]}" ` +
                          "does not follow the repository's Conventional Commits format:",
                      ...errors.map((e) => `  - ${e}`),
                  ]),
                  '',
                  'Expected commit format:',
                  '  <type>(<scope>): <description>',
                  '',
                  '  - Details of changes:',
                  '    - <specific change details>',
                  '  - Technical background:',
                  '    - <why this change was necessary>',
                  '  (and for fix commits: - Symptom:, - Cause:, - Solution:)',
              ];
    const reason = [...contentErrors, ...(contentErrors.length > 0 && findings.length > 0 ? [''] : []), ...formatReason].join(
        '\n',
    );

    if (antigravity) {
        return { decision: 'deny', reason };
    }
    return {
        hookSpecificOutput: {
            hookEventName: 'PreToolUse',
            permissionDecision: 'deny',
            permissionDecisionReason: reason,
        },
    };
}

function runHook() {
    let input;
    try {
        input = JSON.parse(fs.readFileSync(0, 'utf8'));
    } catch (error) {
        console.error(`check-commit-messages --hook: invalid hook input: ${error.message}`);
        return 1;
    }
    const answer = hookAnswer(input, process.cwd());
    if (answer !== null) process.stdout.write(JSON.stringify(answer));
    return 0;
}

function selfTest() {
    const validNonFixBody = [
        '- Details of changes:',
        '  - Add parser and body section validator.',
        '- Technical background:',
        '  - Single-line commits bypassed the Conventional Commits template.',
    ].join('\n');

    const validFixBody = [
        '- Details of changes:',
        '  - Require (<scope>) and structured body sections in check-commit-messages.js.',
        '- Technical background:',
        '  - The regex treated (<scope>) as optional and only inspected %s.',
        '- Symptom:',
        '  - Commits without (<scope>) or body sections passed CI.',
        '- Cause:',
        '  - The scope group carried a trailing ? and git log read only %s.',
        '- Solution:',
        '  - Parse the full message (%B) and validate scope and required sections.',
    ].join('\n');

    const titleCases = [
        ['wip 643 review', true],
        ['wip: escape module identifier parts', true],
        ['WIP: in-place shifts (in progress)', true],
        ['fixup! fix(compiler): keep nested break', true],
        ['squash! test(compiler): add cases', true],
        ['amend! docs(spec): wording', true],
        ['\uFEFFtest(shared): isolate global state tests', true],
        ['Fix the build', true],
        ['feat(compiler): ', true],
        ['fix(): empty scope', true],
        ['test: missing scope is rejected', true],
        ['fix(two words): space in scope', true],
        ['fix(Compiler): uppercase in scope', true],
        ['refactor(lowering) missing colon', true],
        ['Feat(compiler): capital type', true],
        ['fix(compiler): trailing period.', true],
        ['fix(compiler): multi-line\ntitle', true],
        ['test(snapshots): resolve WIP skips in snapshot generator tests', false],
        ['fix(generator): wipe the stale artifacts', false],
        ['chore(merge): merge main into the branch', false],
        ['feat(gpu-lock)!: drop the old launcher', false],
        ['Revert "test(differential): drop an unused local"', false],
    ];

    const commitCases = [
        [`feat(queue): key projects by worktree\n\n${validNonFixBody}`, false],
        [`fix(compiler): handle in parameter aliasing\n\n${validFixBody}`, false],
        [`fix(compiler): handle in parameter aliasing\n\n${validFixBody}\n\nFixes #1842`, false],
        ['Revert "test(differential): drop an unused local"\n\nThis reverts commit 1234567.', false],
        // Unindented bullets under section headers (used in historical commits)
        [
            [
                'style(compiler): wrap long line',
                '',
                '- Details of changes:',
                '- Wrap a comment line that was 121 columns long.',
                '- Technical background:',
                '- The repository keeps lines within 120 columns.',
            ].join('\n'),
            false,
        ],
        // Fenced code block inside section containing Fixes #123 does not end the section early
        [
            [
                'feat(scripts): ignore fenced blocks',
                '',
                '- Details of changes:',
                '  ```text',
                '  Fixes #123',
                '  ```',
                '  - Keep parsing the section after the fence.',
                '- Technical background:',
                '  - Code blocks can contain footer-like text.',
            ].join('\n'),
            false,
        ],
        // Fenced code block faking a section header does not satisfy required section
        [
            [
                'feat(scripts): reject fake section in fence',
                '',
                '- Details of changes:',
                '  - Only Details is real.',
                '  ```markdown',
                '- Technical background:',
                '  - Fake section inside fence.',
                '  ```',
            ].join('\n'),
            true,
        ],
        // Missing scope in commit
        [`test: keep the line of the in overload case\n\n${validNonFixBody}`, true],
        // 1-line commit without body (like 9b0e91c4f / cb17bd3d0)
        ['test(snapshots): add the target shared memory check', true],
        // Non-merge commit with chore(merge) still requires body in commit check
        ['chore(merge): rebuild the overlap test files', true],
        // Missing blank line between header and body
        [`feat(queue): key projects by worktree\n${validNonFixBody}`, true],
        // fix commit missing Symptom / Cause / Solution
        [`fix(analyzer): check kernel parameters\n\n${validNonFixBody}`, true],
        // Non-fix commit missing Technical background
        ['test(ir): count the stack allocations\n\n- Details of changes:\n  - Update expected count.', true],
        // Empty section content (goes straight from Technical background to Symptom)
        [
            [
                'fix(scripts): skip numbers inside code',
                '',
                '- Details of changes:',
                '  - Read numbers outside code blocks.',
                '- Technical background:',
                '- Symptom:',
                '  - Rejected flow-capture numbers.',
                '- Cause:',
                '  - Pattern ran over whole text.',
                '- Solution:',
                '  - Strip fenced code blocks first.',
            ].join('\n'),
            true,
        ],
        // Unfilled template placeholder
        [
            [
                'feat(queue): key projects',
                '',
                '- Details of changes:',
                '  - [Specific change details]',
                '- Technical background:',
                '  - [Why this change was necessary]',
            ].join('\n'),
            true,
        ],
    ];

    let failed = 0;
    for (const [title, expectedRejected] of titleCases) {
        const errors = validateCommitMessage(title, { title: true, requireBody: false });
        const rejected = errors.length > 0;
        if (rejected !== expectedRejected) {
            console.error(
                `self-test (title): "${title}" should ${expectedRejected ? '' : 'not '}be rejected (errors: ${errors.join('; ')})`,
            );
            failed++;
        }
    }

    for (const [msg, expectedRejected] of commitCases) {
        const errors = validateCommitMessage(msg, { requireBody: true });
        const rejected = errors.length > 0;
        if (rejected !== expectedRejected) {
            const firstLine = msg.split('\n')[0];
            console.error(
                `self-test (commit): "${firstLine}" should ${expectedRejected ? '' : 'not '}be rejected (errors: ${errors.join('; ')})`,
            );
            failed++;
        }
    }

    // Hook tests (Claude Code and Antigravity payloads)
    // A message file for the -F cases; the payload's cwd points at it
    const messageDir = fs.mkdtempSync(path.join(require('os').tmpdir(), 'check-commit-messages-'));
    fs.writeFileSync(path.join(messageDir, 'wip.txt'), 'wip\n');
    const hookCases = [
        [
            { tool_input: { command: 'git commit -m "test: keep the line of the in overload case"' } },
            true,
        ],
        [
            { toolCall: { args: { CommandLine: 'git commit -m "test(snapshots): one-liner without body"' } } },
            true,
        ],
        [
            {
                tool_input: {
                    command: `git tag -a v1 -m "tag msg" && git commit -m "feat(queue): key projects" -m "${validNonFixBody}"`,
                },
            },
            false,
        ],
        // bash keeps \n in double quotes as the two characters, so this message has no body sections
        [
            {
                tool_input: {
                    command: `git commit -m "feat(queue): key projects" -m "${validNonFixBody.replace(/\n/g, '\\n')}"`,
                },
            },
            true,
        ],
        // Short options clustered with -m, and git options before the subcommand
        [{ tool_input: { command: 'git commit -qam "wip"' } }, true],
        [{ tool_input: { command: 'git commit -am"wip"' } }, true],
        [{ tool_input: { command: 'git -c user.name=x commit -m "wip"' } }, true],
        [{ tool_input: { command: 'cd x && git -C "a b" commit --message="wip"' } }, true],
        [{ tool_input: { command: '(git commit -m "wip")' } }, true],
        // the ) that closes the group is not part of the file name
        [{ tool_input: { command: '(git commit -F wip.txt)' }, cwd: messageDir }, true],
        [{ tool_input: { command: 'bash -c "git commit -m wip"' } }, true],
        // Text that only names a command is data
        [{ tool_input: { command: 'echo "git commit -m wip"' } }, false],
        [{ tool_input: { command: 'git log --grep "commit -m wip"' } }, false],
        // A message the shell computes is left to CI; the usual heredoc form is read
        [{ tool_input: { command: 'git commit -m "$MSG"' } }, false],
        [{ tool_input: { command: 'git commit -F -' } }, false],
        [{ tool_input: { command: 'git commit --amend --no-edit' } }, false],
        [{ tool_input: { command: "git commit -m \"$(cat <<'EOF'\nwip\nEOF\n)\"" } }, true],
        [
            {
                tool_input: {
                    command: `git commit -m "$(cat <<'EOF'\nfeat(queue): key projects\n\n${validNonFixBody}\nEOF\n)"`,
                },
            },
            false,
        ],
        // PowerShell: `n is a line break in double quotes
        [
            {
                tool_name: 'PowerShell',
                tool_input: {
                    command: `git commit -m "feat(queue): key projects\`n\`n${validNonFixBody.replace(/\n/g, '`n')}"`,
                },
            },
            false,
        ],
        [{ toolCall: { args: { CommandLine: "git commit -m 'wip'" } } }, true],
        [
            {
                tool_input: {
                    command: 'git commit -m "chore(merge): merge origin/main into fix/issue-1"',
                },
            },
            false,
        ],
        [
            { tool_input: { command: 'gh pr create --title "[Cleanup]: bad title" --body "x"' } },
            true,
        ],
        [
            { tool_input: { command: 'gh pr create --title "feat(queue): valid title" --body "x"' } },
            false,
        ],
        [
            { tool_input: { command: `git ${'-C "!" '.repeat(100)}status` } },
            false,
        ],
    ];

    // A git that answers nothing: no staged files, no branch, so only the message format decides
    const quietGit = () => () => '';
    for (const [payload, expectedDenied] of hookCases) {
        const answer = hookAnswer(payload, process.cwd(), quietGit);
        const denied = answer !== null;
        if (denied !== expectedDenied) {
            console.error(
                `self-test (hook): ${JSON.stringify(payload)} should ${expectedDenied ? '' : 'not '}be denied`,
            );
            failed++;
        }
    }
    fs.rmSync(messageDir, { recursive: true, force: true });

    // Content checks, with git answers given per command: staged snapshot output, and the first fix commit of a
    // branch for an issue that already has two fix pull requests merged
    const fakeGit =
        ({ staged = '', stagedIn = null, branch = 'fix/issue-991-receiver', branchLog = '', merges = '' }) =>
        (dir) =>
        (args) =>
            args[0] === 'diff'
                ? stagedIn === null || dir.endsWith(stagedIn)
                    ? staged
                    : ''
                : args.includes('origin/main..HEAD^')
                  ? ''
                  : args[0] === 'rev-parse'
                  ? `${branch}\n`
                  : args.includes('--merges')
                    ? merges
                    : branchLog;
    const fixCommit = (body) => ({
        tool_input: { command: `git commit -m "$(cat <<'EOF'\nfix(compiler): order the receiver\n\n${body}\nEOF\n)"` },
    });
    const featCommit = {
        tool_input: { command: `git commit -m "$(cat <<'EOF'\nfeat(queue): key projects\n\n${validNonFixBody}\nEOF\n)"` },
    };
    const twoMerged = [
        'Merge pull request #1 from kassyi/fix/issue-991-span-local',
        'Merge pull request #2 from kassyi/fix/issue-991-ref-local',
        'Merge pull request #3 from kassyi/fix/issue-9910-other',
    ].join('\n');
    const invariantBody = validFixBody.replace(
        '- Symptom:',
        '  - Invariant: a receiver is classified by the root of its access path.\n- Symptom:',
    );
    const contentCases = [
        ['received file staged', featCommit, { staged: 'a.cs\ntests/X/T.M.received.cs\n' }, true],
        ['verified file staged', featCommit, { staged: 'tests/X/T.M.verified.cs\n' }, false],
        ['third fix pull request, first fix commit', fixCommit(validFixBody), { merges: twoMerged }, true],
        ['third fix pull request with the invariant', fixCommit(invariantBody), { merges: twoMerged }, false],
        [
            'second fix commit of the branch',
            fixCommit(validFixBody),
            { merges: twoMerged, branchLog: 'fix(compiler): first\n' },
            false,
        ],
        [
            'one fix pull request merged, another issue with the same prefix',
            fixCommit(validFixBody),
            { merges: twoMerged.split('\n').slice(1).join('\n') },
            false,
        ],
        ['branch without an issue', fixCommit(validFixBody), { merges: twoMerged, branch: 'fix/receiver' }, false],
        ['feat commit on the branch', featCommit, { merges: twoMerged }, false],
        [
            'an empty Invariant line does not count',
            fixCommit(validFixBody.replace('- Symptom:', '  - Invariant:\n- Symptom:')),
            { merges: twoMerged },
            true,
        ],
        [
            'amending the only fix commit of the branch is still checked',
            {
                tool_input: {
                    command: `git commit --amend -m "$(cat <<'EOF'\nfix(compiler): order the receiver\n\n${validFixBody}\nEOF\n)"`,
                },
            },
            { merges: twoMerged, branchLog: 'fix(compiler): order the receiver\n' },
            true,
        ],
        [
            'git -C reads the index of the directory it names',
            {
                tool_input: {
                    command: `git -C ../other commit -m "$(cat <<'EOF'\nfeat(queue): key projects\n\n${validNonFixBody}\nEOF\n)"`,
                },
            },
            { staged: 'T.M.received.cs\n', stagedIn: 'other' },
            true,
        ],
        [
            'cd before the commit moves the index that is read',
            { tool_input: { command: 'cd ../other && git commit --amend --no-edit' } },
            { staged: 'T.M.received.cs\n', stagedIn: 'other' },
            true,
        ],
        [
            'a cd after a shell wrapper does not move the commit inside it',
            { tool_input: { command: "cd ../other && bash -c 'git commit --amend --no-edit'; cd ../clean" } },
            { staged: 'T.M.received.cs\n', stagedIn: 'other' },
            true,
        ],
        [
            'a cd inside a shell wrapper stays inside it',
            { tool_input: { command: "bash -c 'cd ../other'; git commit --amend --no-edit" } },
            { staged: 'T.M.received.cs\n', stagedIn: 'other' },
            false,
        ],
        [
            'a cd inside a bash ( ) group does not move the commit after it',
            { tool_input: { command: '(cd ../other && git status); git commit --amend --no-edit' } },
            { staged: 'T.M.received.cs\n', stagedIn: 'other' },
            false,
        ],
        [
            'a commit inside a bash ( ) group runs in the directory of its cd',
            { tool_input: { command: '(cd ../other && git commit --amend --no-edit) && echo done' } },
            { staged: 'T.M.received.cs\n', stagedIn: 'other' },
            true,
        ],
        [
            'a commit whose message comes from an editor still has its staged files checked',
            { tool_input: { command: 'git commit' } },
            { staged: 'T.M.received.cs\n' },
            true,
        ],
        [
            'snapshot output staged in another directory does not stop this commit',
            {
                tool_input: {
                    command: `git -C ../clean commit -m "$(cat <<'EOF'\nfeat(queue): key projects\n\n${validNonFixBody}\nEOF\n)"`,
                },
            },
            { staged: 'T.M.received.cs\n', stagedIn: 'other' },
            false,
        ],
    ];
    for (const [name, payload, answers, expectedDenied] of contentCases) {
        const denied = hookAnswer(payload, process.cwd(), fakeGit(answers)) !== null;
        if (denied !== expectedDenied) {
            console.error(`self-test (content): ${name} should ${expectedDenied ? '' : 'not '}be denied`);
            failed++;
        }
    }

    // RulesCutoff: a commit before it keeps the earlier rule (subject only, scope optional); one after it needs the
    // scope and the body sections. The ancestry is given here, as git would answer it.
    const entries = [
        { sha: 'old-plain', raw: 'test: keep the line of the in overload case' },
        { sha: 'old-wip', raw: 'wip: half done' },
        { sha: 'old-prose', raw: 'fix(compiler): dispose the resource\n\nThe jump skipped the exit label.' },
        { sha: 'new-plain', raw: 'test: keep the line of the in overload case' },
        { sha: 'new-full', raw: `test(ir): keep the line\n\n${validNonFixBody}` },
    ];
    const invalid = findInvalidCommits(entries, (sha) => sha.startsWith('new-')).map((commit) => commit.sha);
    const cutoffCases = [
        ['old-plain', false],
        ['old-wip', true],
        ['old-prose', false],
        ['new-plain', true],
        ['new-full', false],
    ];
    for (const [sha, expectedInvalid] of cutoffCases) {
        if (invalid.includes(sha) !== expectedInvalid) {
            console.error(`self-test (cutoff): ${sha} should ${expectedInvalid ? '' : 'not '}be rejected`);
            failed++;
        }
    }

    const total =
        titleCases.length + commitCases.length + hookCases.length + contentCases.length + cutoffCases.length;
    console.log(failed === 0 ? `self-test: ${total} cases passed` : `self-test: ${failed} failed`);
    return failed === 0 ? 0 : 1;
}

function main(argv) {
    let base = '';
    let head = 'HEAD';
    let title = null;
    let message = null;
    let file = null;
    let hook = false;
    let github = false;
    for (let i = 0; i < argv.length; i++) {
        const arg = argv[i];
        if (arg === '--help' || arg === '-h') {
            console.log(helpText);
            return 0;
        }
        if (arg === '--self-test') return selfTest();
        if (arg === '--hook') hook = true;
        else if (arg === '--github') github = true;
        else if (arg === '--base' && i + 1 < argv.length) base = argv[++i];
        else if (arg === '--head' && i + 1 < argv.length) head = argv[++i];
        else if (arg === '--title' && i + 1 < argv.length) title = argv[++i];
        else if (arg === '--message' && i + 1 < argv.length) message = argv[++i];
        else if (arg === '--file' && i + 1 < argv.length) file = argv[++i];
        else {
            console.error(`Unknown or incomplete argument: ${arg}\n\n${helpText}`);
            return 2;
        }
    }
    if (hook) return runHook();
    if (!base && title === null && message === null && file === null) {
        console.error(`--base, --title, --message, --file or --hook is required\n\n${helpText}`);
        return 2;
    }

    let exitCode = 0;
    if (title !== null && checkTitle(title, github) !== 0) exitCode = 1;
    if (message !== null && checkSingleMessage(message, 'Commit message', github) !== 0) exitCode = 1;
    if (file !== null) {
        let content;
        try {
            content = fs.readFileSync(file, 'utf8');
        } catch (error) {
            console.error(`Cannot read ${file}: ${error.message}`);
            return 2;
        }
        if (checkSingleMessage(content, file, github) !== 0) exitCode = 1;
    }
    if (base && checkCommits(base, head, github) !== 0) exitCode = 1;
    return exitCode;
}

function checkTitle(title, github) {
    const errors = validateCommitMessage(title, { title: true, requireBody: false });
    if (errors.length === 0) {
        console.log('The pull request title is a valid Conventional Commits subject.');
        return 0;
    }
    const text = `The pull request title "${title}" is invalid: ${errors.join('; ')}`;
    console.log(github ? `::error title=Pull request title::${text}` : text);
    console.log('Rename it as <type>(<scope>)[!]: <description>, for example with gh pr edit <n> --title "...".');
    return 1;
}

function checkSingleMessage(raw, label, github) {
    const errors = validateCommitMessage(raw, { requireBody: true });
    if (errors.length === 0) {
        console.log(`${label} follows the Conventional Commits format.`);
        return 0;
    }
    const subject = String(raw || '').split(/\r?\n/)[0] || '';
    const text = `${label} "${subject}" is invalid: ${errors.join('; ')}`;
    console.log(github ? `::error title=Commit message::${text}` : text);
    return 1;
}

// Whether `sha` descends from RulesCutoff (or is it), asked of git. A cutoff git does not know is an error, not a pass:
// a shallow checkout (fetch-depth other than 0) would otherwise let every commit through on the legacy rule.
function descendsFromCutoff(sha, root) {
    try {
        execFileSync('git', ['merge-base', '--is-ancestor', RulesCutoff, sha], { cwd: root, stdio: 'ignore' });
        return true;
    } catch (error) {
        if (error.status === 1) {
            return false;
        }
        throw new Error(`git merge-base --is-ancestor ${RulesCutoff} ${sha} failed; is the history fetched?`);
    }
}

// The commits with their errors: the full rule for a commit that descends from RulesCutoff, the legacy rule for one made
// before it (a commit of a branch that has not merged main since the rule came in).
function findInvalidCommits(entries, descends) {
    return entries
        .map(({ sha, raw }) => ({
            sha,
            subject: raw.split(/\r?\n/)[0] || '',
            errors: validateCommitMessage(raw, { requireBody: true, legacy: !descends(sha) }),
        }))
        .filter((commit) => commit.errors.length > 0);
}

function checkCommits(base, head, github) {
    const root = path.resolve(__dirname, '..', '..');
    const log = execFileSync('git', ['log', '--no-merges', '--format=%H%x09%B%x00', `${base}..${head}`], {
        cwd: root,
        encoding: 'utf8',
    });
    const entries = log
        .split('\0')
        .map((entry) => entry.replace(/^\r?\n/, ''))
        .filter((entry) => entry.length > 0)
        .map((entry) => ({ sha: entry.slice(0, entry.indexOf('\t')), raw: entry.slice(entry.indexOf('\t') + 1) }));
    const commits = findInvalidCommits(entries, (sha) => descendsFromCutoff(sha, root));

    // The snapshot test output any commit of the range adds or changes: a merge keeps every commit, so a file added
    // by one commit and deleted by the next stays in the history. -m compares a merge with each parent, so a file
    // added only while resolving a merge is listed too. The hook stops it at commit time; this catches the commits
    // made without the hook.
    const snapshots = [
        ...new Set(
            execFileSync('git', ['log', '-m', '--diff-filter=ACMR', '--name-only', '--format=', `${base}..${head}`], {
                cwd: root,
                encoding: 'utf8',
            })
                .split(/\r?\n/)
                .filter((name) => receivedSnapshot.test(name)),
        ),
    ];
    for (const name of snapshots) {
        const text = `${name} is snapshot test output and is never committed; remove it from the commit that adds it`;
        console.log(github ? `::error file=${name},title=Snapshot output::${text}` : text);
    }

    if (commits.length === 0) {
        console.log(`Every commit of ${base}..${head} follows the Conventional Commits format.`);
        return snapshots.length === 0 ? 0 : 1;
    }
    for (const commit of commits) {
        const text = `${commit.sha.slice(0, 9)} "${commit.subject}" is invalid: ${commit.errors.join('; ')}`;
        console.log(github ? `::error title=Commit message::${text}` : text);
    }
    console.log(
        `${commits.length} commit(s) would reach main without the required Conventional Commits format ` +
            '(<type>(<scope>): <description> + "- Details of changes:" and "- Technical background:", ' +
            'plus "- Symptom:", "- Cause:", "- Solution:" for fix commits). ' +
            'Reword them, for example with git rebase -i, and push the branch again.',
    );
    return 1;
}

process.exitCode = main(process.argv.slice(2));
