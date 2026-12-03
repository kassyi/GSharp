'use strict';

// The values the entry script computes before it calls the flow, kept here so that the self-test can check them.

// One number for the whole run, counted from the start of the process: the build, the candidates, the requests and the
// waits. duplicate-review.yml gives the job a longer timeout (see there), so that the run ends by itself first.
const DefaultMaxMinutes = 270;

/**
 * The start of the window of a run: seven days before `nowMs`, to the minute, in UTC. A date alone would reach back to
 * midnight, so that two runs a week apart would look at the same pull requests twice.
 * @param {number} nowMs
 */
function defaultSince(nowMs) {
  const minute = Math.floor(nowMs / 60000) * 60000;
  return new Date(minute - 7 * 24 * 3600 * 1000).toISOString().slice(0, 16) + ':00Z';
}

/**
 * The arguments of the `duplicate-candidates` mode for a merged pull request. The base is the first parent of the merge
 * commit (main before the merge) and the head is the merge commit itself, so the change is exactly what landed on main
 * and a method is "still at the head" when main holds it after the merge, not when the branch tip does.
 */
function candidateArguments(project, pr, workDir) {
  return [
    'run', '--no-build', '-c', 'Release', '--project', project, '--',
    'duplicate-candidates', '--base', `${pr.hash}^1`, '--head', pr.hash, '--out', workDir,
    '--pr', String(pr.number), '--title', pr.title,
  ];
}

module.exports = { DefaultMaxMinutes, defaultSince, candidateArguments };
