#!/usr/bin/env node
'use strict';

// The weekly duplicate review: for each pull request merged to main in the last seven days, the Generators mode
// `duplicate-candidates` lists the methods it added together with the existing methods that may be the same helper;
// a model (Claude Sonnet 5.5 through the Message Batches API) judges them; what it calls a duplicate, or a difference
// that looks like an oversight, and what is still in main, is commented on a standing issue.
//
// Usage: node scripts/human/duplicate-review.js [--since <time>] [--dry-run] [--no-build]
//          [--max-minutes <n>] [--poll-seconds <n>] [--work-dir <dir>] [--head-ref <rev>]
//        node scripts/human/duplicate-review.js --self-test
//   --since <time>          Merges after this time (anything `git log --since` reads); default: seven days before
//                           the start of the run, to the minute, in UTC (2026-11-26T18:14:00Z).
//   --max-minutes <n>       The whole run, counted from the start of the process (build, candidates, requests,
//                           waits); default 270. When the batch has not ended by then its id is written to the
//                           summary and to the comment, and the run ends with exit code 0.
//   --dry-run               Run the compiler mode and print the pull requests, the input size and the estimated cost;
//                           call no API and read no key.
//   --no-build              Do not build the Generators project first (it was built in Release already).
// Environment: ANTHROPIC_API_KEYS (one key per line; blank lines and lines starting with # are ignored), or the old
//   ANTHROPIC_API_KEY for a single key; DUPLICATE_REVIEW_ISSUE (the number of the issue that receives the comment);
//   GH_TOKEN for `gh`; GITHUB_STEP_SUMMARY (written when set, up to 900,000 bytes; the whole report is always written to
//   report.md in the work folder, which the workflow uploads as the artifact duplicate-review-report). A run for any GitHub event other than schedule and
//   workflow_dispatch refuses to start.
// Exit code: 0 when the review finished, was skipped for lack of credit or ran out of time; 1 for any other failure.
// The keys are never printed: a log names a key by its position and its last four characters.

const fs = require('fs');
const os = require('os');
const path = require('path');
const { spawnSync } = require('child_process');
const { runReview } = require('./duplicate-review/flow');
const { declaresMethod } = require('./duplicate-review/declarations');
const { DefaultMaxMinutes, defaultSince, candidateArguments } = require('./duplicate-review/options');

// The wall clock at the start of the process: the deadline of the run is counted from here
const startedAt = Date.now();

const root = path.resolve(__dirname, '..', '..');
const project = 'src/Compiler/Kassyi.GSharp.Compiler.Generators';
const compilerFolder = 'src/Compiler/Kassyi.GSharp.Compiler/';

function git(args) {
  const result = spawnSync('git', args, { cwd: root, encoding: 'utf8', maxBuffer: 1 << 28 });
  if (result.status !== 0) {
    throw new Error(`git ${args[0]} failed: ${result.stderr.trim()}`);
  }
  return result.stdout;
}

function dotnet(args) {
  const result = spawnSync('dotnet', args, { cwd: root, encoding: 'utf8', maxBuffer: 1 << 28 });
  if (result.status !== 0) {
    throw new Error(`dotnet ${args[0]} failed: ${(result.stderr || result.stdout).trim().split('\n').slice(-5).join(' / ')}`);
  }
  return result.stdout;
}

/** The merge commits of main (first parent) since the date; `^1` is the base and `^2` the head of each pull request. */
function listMerges(since, headRef) {
  const output = git(['log', '--merges', '--first-parent', `--since=${since}`, '--format=%H%x1f%P%x1f%s%x1f%b%x1e', headRef]);
  const merges = [];
  for (const record of output.split('\x1e')) {
    const [hash, parents, subject, body] = record.replace(/^\n/, '').split('\x1f');
    const number = /^Merge pull request #(\d+)/.exec(subject ?? '');
    if (!hash || !number || parents.split(' ').length !== 2) {
      continue; // not a merge of a pull request with two parents
    }
    const title = (body ?? '').split('\n').map((line) => line.trim()).find((line) => line.length > 0) ?? subject;
    merges.push({ hash, number: Number(number[1]), title });
  }
  return merges;
}

/** The comment block at the top of this file, without the shebang and the strict line. */
function helpText() {
  const lines = fs.readFileSync(__filename, 'utf8').split('\n').slice(3);
  const header = [];
  for (const line of lines) {
    if (!line.startsWith('//')) {
      break;
    }
    header.push(line.replace(/^\/\/ ?/, ''));
  }
  return header.join('\n') + '\n';
}

function main(argv) {
  const options = { since: '', dryRun: false, build: true, maxMinutes: DefaultMaxMinutes, pollSeconds: 60, workDir: '', headRef: 'HEAD' };
  for (let i = 0; i < argv.length; i++) {
    const take = () => {
      if (i + 1 >= argv.length) {
        throw new Error(`${argv[i]} needs a value`);
      }
      return argv[++i];
    };
    switch (argv[i]) {
      case '--help': case '-h':
        process.stdout.write(helpText());
        return 0;
      case '--since': options.since = take(); break;
      case '--dry-run': options.dryRun = true; break;
      case '--no-build': options.build = false; break;
      case '--max-minutes': options.maxMinutes = Number(take()); break;
      case '--poll-seconds': options.pollSeconds = Number(take()); break;
      case '--work-dir': options.workDir = take(); break;
      case '--head-ref': options.headRef = take(); break;
      default:
        process.stderr.write(`Unknown argument: ${argv[i]}\n`);
        return 2;
    }
  }
  if (!options.since) {
    options.since = defaultSince(startedAt);
  }
  const workDir = options.workDir ? path.resolve(options.workDir) : fs.mkdtempSync(path.join(os.tmpdir(), 'duplicate-review-'));
  fs.mkdirSync(workDir, { recursive: true });
  const prompt = fs.readFileSync(path.join(__dirname, 'duplicate-review', 'prompt.md'), 'utf8').trim();

  if (options.build) {
    dotnet(['build', project, '-c', 'Release', '-nodeReuse:false', '-v:q']);
  }
  let headFiles = null;
  const deps = {
    prompt,
    listMerges: (since) => listMerges(since, options.headRef),
    candidatesFor: (pr) => {
      const output = dotnet(candidateArguments(project, pr, workDir));
      return JSON.parse(output.trim().split('\n').pop());
    },
    readContext: (file) => fs.readFileSync(file, 'utf8'),
    existsAtHead: (location) => {
      headFiles ??= git(['ls-tree', '-r', '--name-only', options.headRef, '--', compilerFolder]).split('\n');
      // The model sometimes writes only the file name; a path that is not unique counts as found when any file has the method
      const candidates = headFiles.filter((file) => file === location.path || file.endsWith('/' + location.path));
      return candidates.some((file) => declaresMethod(git(['show', `${options.headRef}:${file}`]), location.name));
    },
    postComment: (issue, body) => {
      if (!/^\d+$/.test(issue)) {
        throw new Error('DUPLICATE_REVIEW_ISSUE must be an issue number');
      }
      const file = path.join(workDir, 'comment.md');
      fs.writeFileSync(file, body);
      const result = spawnSync('gh', ['issue', 'comment', issue, '--body-file', file], { cwd: root, encoding: 'utf8' });
      if (result.status !== 0) {
        throw new Error(`gh issue comment failed: ${result.stderr.trim()}`);
      }
    },
    fetchFn: fetch,
    sleep: (ms) => new Promise((resolve) => setTimeout(resolve, ms)),
    now: () => Date.now(),
    log: (line) => process.stdout.write(line + '\n'),
    // The whole report, for the artifact of the workflow (the job summary is limited to 1 MiB)
    writeReport: (text) => fs.writeFileSync(path.join(workDir, 'report.md'), text),
    appendSummary: (text) => {
      if (process.env.GITHUB_STEP_SUMMARY) {
        fs.appendFileSync(process.env.GITHUB_STEP_SUMMARY, text);
      }
    },
  };
  return runReview({
    since: options.since,
    dryRun: options.dryRun,
    env: process.env,
    deadline: startedAt + options.maxMinutes * 60000,
    pollMs: options.pollSeconds * 1000,
  }, deps);
}

if (process.argv.includes('--self-test')) {
  require('./duplicate-review/self-test').runSelfTest().then((failed) => process.exit(failed === 0 ? 0 : 1));
} else {
  Promise.resolve().then(() => main(process.argv.slice(2))).then(
    (code) => process.exit(code),
    (error) => {
      // Not through the redactor of the flow: nothing here has read a key
      process.stderr.write(`duplicate-review: ${error.message}\n`);
      process.exit(1);
    });
}
