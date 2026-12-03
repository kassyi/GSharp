'use strict';

// The steps of the weekly duplicate review, with everything that touches the outside (git, the compiler tool, the
// network, GitHub, the clock) passed in as `deps`, so that the self-test runs the whole flow without any of it.

const { parseKeys, keyLabel, makeRedactor } = require('./keys');
const api = require('./api');
const { parseVerdictLines, keepFindings, dropMirroredPairs } = require('./verdicts');

// 1.5 million tokens of input at about four characters a token: the most one run sends
const InputLimitChars = 6000000;
const CharsPerToken = 4;
// Sonnet 5.5 costs $2 / $10 per million tokens in / out, and a batch half of that; the probe wrote 3,400 tokens per PR
const BatchDollarsPerMillionIn = 1;
const BatchDollarsPerMillionOut = 5;
const OutputTokensPerPullRequest = 3400;
// The job summary of a step is limited to 1 MiB; stop well before it. The whole report goes to a file that the workflow uploads.
const SummaryLimitBytes = 900000;
const ArtifactName = 'duplicate-review-report';
const SkipMessage = (tried) => `Duplicate review skipped: no API credit (${tried} keys tried).`;

/** The size and the cost of a run, as the dry run prints them. */
function estimate(inputChars, requestCount) {
  const inputTokens = Math.ceil(inputChars / CharsPerToken);
  const outputTokens = requestCount * OutputTokensPerPullRequest;
  const dollars = (inputTokens * BatchDollarsPerMillionIn + outputTokens * BatchDollarsPerMillionOut) / 1e6;
  return { inputTokens, outputTokens, dollars };
}

/**
 * Which of the pull requests with candidates fit into one run, oldest first: the rest are left out.
 * @param {{number: number, size: number}[]} items
 */
function fitInput(items, limit = InputLimitChars) {
  const taken = [];
  const left = [];
  let total = 0;
  for (const item of items) {
    if (total + item.size <= limit) {
      taken.push(item);
      total += item.size;
    } else {
      left.push(item);
    }
  }
  return { taken, left, total };
}

/** The message of a pull request in the list of the answer: number and title, as the repository rules ask. */
function describePullRequest(pr) {
  return `#${pr.number} (${pr.title})`;
}

// GitHub refuses a comment of more than 65,536 characters; stay below with room for the closing line
const CommentLimit = 65000;

/**
 * The text that lists the findings. With a `limit`, the findings that do not fit are left out and a last line says how
 * many (they stay in the report that is written first, the artifact of the run).
 * @returns {{text: string, left: number}}
 */
function formatComment(findings, since, reviewed, limit = Infinity) {
  const head = `Duplicate review of the pull requests merged since ${since} (${reviewed} reviewed by the model).`;
  const tail = 'A model proposed these from the code shown; each one needs a person to confirm it.';
  const lines = [head, ''];
  let length = head.length + tail.length + 400;
  let used = 0;
  for (const finding of findings) {
    const { entry } = finding;
    const there = entry.existing ? `${entry.existing.path}:${entry.existing.line} \`${entry.existing.name}\`` : '-';
    const line = `- ${describePullRequest(finding.pr)}: \`${entry.added.path}:${entry.added.line} ${entry.added.name}\` and ${there}`
      + ` (${entry.verdict}${entry.verdict === 'diverging' ? ', ' + entry.intent : ''}). ${entry.note}`;
    if (length + line.length + 1 > limit) {
      break;
    }
    lines.push(line);
    length += line.length + 1;
    used++;
  }
  const left = findings.length - used;
  if (left > 0) {
    lines.push(`- ${left} more findings do not fit in a comment; they are in the artifact ${ArtifactName} of this run.`);
  }
  lines.push('', tail);
  return { text: lines.join('\n'), left };
}

/**
 * Runs the review. Returns the exit code: 0 when it finished, skipped for lack of credit or ran out of time, 1 for any
 * other failure.
 * @param {{since: string, dryRun: boolean, env: Record<string, string | undefined>, deadline: number, pollMs: number}} options
 *   `deadline` is a wall-clock time (ms since the epoch) fixed when the process started: candidates, requests and waits all count against it
 * @param {object} deps listMerges, candidatesFor, readContext, existsAtHead, postComment, fetchFn, sleep, now, log, appendSummary,
 *   writeReport (the whole report as a file for the artifact), prompt; timers ({setTimeout, clearTimeout}) is optional
 */
async function runReview(options, deps) {
  const { env } = options;
  const event = env.GITHUB_EVENT_NAME ?? '';
  if (event && event !== 'schedule' && event !== 'workflow_dispatch') {
    // A pull request from a fork must never reach the keys
    deps.log(`Refusing to run for the event "${event}": the review runs only for schedule and workflow_dispatch.`);
    return 1;
  }
  const keys = parseKeys(env.ANTHROPIC_API_KEYS, env.ANTHROPIC_API_KEY);
  const redact = makeRedactor(keys);
  const say = (line) => deps.log(redact(line));
  const summary = [];
  let flushed = 0;
  let summaryBytes = 0;
  let summaryCut = false;
  const note = (line) => {
    summary.push(line);
    say(line);
  };
  // The report is written in pieces, so that what is known is on the page before a step that may fail. The whole report
  // goes to a file (the artifact); the job summary gets the same text up to its size limit, then a line that names the artifact.
  const flush = () => {
    if (flushed >= summary.length) {
      return;
    }
    const piece = redact(summary.slice(flushed).join('\n')) + '\n';
    flushed = summary.length;
    if (deps.writeReport) {
      deps.writeReport(redact(summary.join('\n')) + '\n');
    }
    if (summaryCut) {
      return;
    }
    if (summaryBytes + Buffer.byteLength(piece) <= SummaryLimitBytes) {
      deps.appendSummary(piece);
      summaryBytes += Buffer.byteLength(piece);
      return;
    }
    const cutLine = `The rest of this report is cut here for the size limit of the job summary; the whole report is in the artifact ${ArtifactName}.\n`;
    let kept = '';
    for (const line of piece.split('\n')) {
      if (summaryBytes + Buffer.byteLength(`${kept}${line}\n${cutLine}`) > SummaryLimitBytes) {
        break;
      }
      kept += `${line}\n`;
    }
    deps.appendSummary(kept + cutLine);
    summaryBytes += Buffer.byteLength(kept + cutLine);
    summaryCut = true;
  };
  // A comment that cannot be posted is a failure of the run, not a loss: the text is in the summary already
  const post = (issue, body, what) => {
    try {
      deps.postComment(issue, redact(body));
      note(`Posted ${what} to the issue ${issue}.`);
      return true;
    } catch (error) {
      note(`Posting ${what} to the issue ${issue} failed: ${error.message}`);
      return false;
    }
  };
  const label = (index) => keyLabel(index, keys[index]);

  try {
    if (!options.dryRun && keys.length === 0) {
      note(SkipMessage(0));
      return finish(0);
    }
    const merges = deps.listMerges(options.since);
    note(`Pull requests merged to main since ${options.since}: ${merges.length}`);
    const withCandidates = [];
    let addedMethods = 0;
    for (const pr of merges.slice().reverse()) {
      const result = deps.candidatesFor(pr);
      addedMethods += result.added;
      if (result.file) {
        const context = deps.readContext(result.file);
        withCandidates.push({ pr, number: pr.number, context, size: context.length + deps.prompt.length + 8 });
      }
    }
    const { taken, left, total } = fitInput(withCandidates);
    const cost = estimate(total, taken.length);
    note(`Methods added: ${addedMethods}; pull requests with candidates: ${withCandidates.length}; sent: ${taken.length}`);
    note(`Input: ${total} characters (about ${cost.inputTokens} tokens); estimated output ${cost.outputTokens} tokens; estimated cost $${cost.dollars.toFixed(2)} with the Batch API`);
    for (const item of taken) {
      note(`  sent: ${describePullRequest(item.pr)}, ${item.size} characters`);
    }
    if (left.length > 0) {
      note(`Left out for the input limit (${InputLimitChars} characters): ${left.map((item) => describePullRequest(item.pr)).join(', ')}`);
    }
    if (options.dryRun) {
      note('Dry run: no request was sent.');
      return finish(0);
    }
    if (taken.length === 0) {
      note('No pull request has a candidate: nothing to review.');
      return finish(0);
    }

    const requests = taken.map((item) => api.batchRequest(item.number, item.context, deps.prompt));
    const created = await api.createBatch(
      deps.fetchFn, keys, requests, label, say, { deadline: options.deadline, now: deps.now, timers: deps.timers });
    if ('tried' in created) {
      note(SkipMessage(created.tried));
      return finish(0);
    }
    note(`Batch ${created.id} created with ${label(created.index)}.`);

    const clock = { deadline: options.deadline, now: deps.now, sleep: deps.sleep, timers: deps.timers };
    // The batch id is written where a person finds it, and a comment that cannot be posted is a failure
    const unfinished = () => {
      const message = `Batch ${created.id} (created with ${label(created.index)}) did not end before the time limit of this run; `
        + 'its results can be fetched with that key for 29 days.';
      note(message);
      flush();
      const waitingIssue = (env.DUPLICATE_REVIEW_ISSUE ?? '').trim();
      const posted = waitingIssue
        ? post(waitingIssue, `Duplicate review of the pull requests merged since ${options.since}: ${message}`, 'the batch id')
        : true;
      return finish(posted ? 0 : 1);
    };
    const waited = await api.waitForBatch(deps.fetchFn, created.key, created.id, { pollMs: options.pollMs, ...clock });
    if (!waited.ended) {
      return unfinished();
    }
    let results;
    try {
      results = await api.fetchResults(deps.fetchFn, created.key, created.id, clock);
    } catch (error) {
      if (error instanceof api.DeadlineReached) {
        return unfinished();
      }
      throw error;
    }
    let findings = [];
    // A request that did not succeed (errored, canceled, expired, or missing from the results) is a failure of the run,
    // but the answers that did come are still read and reported
    let failed = 0;
    for (const item of taken) {
      const result = results.get(`pr-${item.number}`);
      if (!result || 'error' in result) {
        failed++;
        note(`  no answer for ${describePullRequest(item.pr)}: ${result ? result.error : 'missing'}`);
        continue;
      }
      for (const entry of keepFindings(parseVerdictLines(result.text))) {
        // Both methods must still be in main now: a later change may have merged them
        if (deps.existsAtHead(entry.added) && (!entry.existing || deps.existsAtHead(entry.existing))) {
          findings.push({ pr: item.pr, entry });
        }
      }
    }
    findings = dropMirroredPairs(findings);
    note(`Answers: ${taken.length - failed} of ${taken.length}; findings still in main: ${findings.length}`);
    const exitFor = (code) => finish(failed > 0 ? 1 : code);
    if (findings.length === 0) {
      note(failed > 0 ? `Duplicate review: nothing found in the answers, but ${failed} requests did not succeed.` : 'Duplicate review: nothing found.');
      return exitFor(0);
    }
    const issue = (env.DUPLICATE_REVIEW_ISSUE ?? '').trim();
    summary.push('', formatComment(findings, options.since, taken.length).text);
    flush();
    if (!issue) {
      note('DUPLICATE_REVIEW_ISSUE is not set: the findings are only in this report (the job summary and the artifact).');
      return exitFor(0);
    }
    const { text, left: leftOut } = formatComment(findings, options.since, taken.length, CommentLimit);
    if (leftOut > 0) {
      note(`${leftOut} findings were left out of the comment for its size; all are in the artifact ${ArtifactName}.`);
    }
    return exitFor(post(issue, text, `${findings.length - leftOut} findings`) ? 0 : 1);
  } catch (error) {
    note(`Duplicate review failed: ${error.message}`);
    return finish(1);
  }

  function finish(code) {
    flush();
    return code;
  }
}

module.exports = {
  runReview, estimate, fitInput, formatComment, CommentLimit, InputLimitChars, SkipMessage, SummaryLimitBytes, ArtifactName,
};
