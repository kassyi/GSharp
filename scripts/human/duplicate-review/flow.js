'use strict';

// The steps of the weekly duplicate review, with everything that touches the outside (git, the compiler tool, the
// network, GitHub, the clock) passed in as `deps`, so that the self-test runs the whole flow without any of it.

const { parseKeys, keyLabel, makeRedactor } = require('./keys');
const api = require('./api');
const { parseVerdictLines, keepFindings } = require('./verdicts');

// 1.5 million tokens of input at about four characters a token: the most one run sends
const InputLimitChars = 6000000;
const CharsPerToken = 4;
// Sonnet 5.5 costs $2 / $10 per million tokens in / out, and a batch half of that; the probe wrote 3,400 tokens per PR
const BatchDollarsPerMillionIn = 1;
const BatchDollarsPerMillionOut = 5;
const OutputTokensPerPullRequest = 3400;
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

function formatComment(findings, since, reviewed) {
  const lines = [`Duplicate review of the pull requests merged since ${since} (${reviewed} reviewed by the model).`, ''];
  for (const finding of findings) {
    const { entry } = finding;
    const there = entry.existing ? `${entry.existing.path}:${entry.existing.line} \`${entry.existing.name}\`` : '-';
    lines.push(
      `- ${describePullRequest(finding.pr)}: \`${entry.added.path}:${entry.added.line} ${entry.added.name}\` and ${there}`
      + ` (${entry.verdict}). ${entry.note}`);
  }
  lines.push('', 'A model proposed these from the code shown; each one needs a person to confirm it.');
  return lines.join('\n');
}

/**
 * Runs the review. Returns the exit code: 0 when it finished, skipped for lack of credit or ran out of time, 1 for any
 * other failure.
 * @param {{since: string, dryRun: boolean, env: Record<string, string | undefined>, maxWaitMs: number, pollMs: number}} options
 * @param {object} deps listMerges, candidatesFor, readContext, existsAtHead, postComment, fetchFn, sleep, log, appendSummary, prompt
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
  const note = (line) => {
    summary.push(line);
    say(line);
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
    const created = await api.createBatch(deps.fetchFn, keys, requests, label, say);
    if ('tried' in created) {
      note(SkipMessage(created.tried));
      return finish(0);
    }
    note(`Batch ${created.id} created with ${label(created.index)}.`);

    const waited = await api.waitForBatch(deps.fetchFn, created.key, created.id, {
      pollMs: options.pollMs, maxMs: options.maxWaitMs, sleep: deps.sleep,
    });
    if (!waited.ended) {
      note(`Batch ${created.id} (${label(created.index)}) did not end in time; its results stay readable with that key for 29 days.`);
      return finish(0);
    }
    const results = await api.fetchResults(deps.fetchFn, created.key, created.id);
    const findings = [];
    let missing = 0;
    for (const item of taken) {
      const result = results.get(`pr-${item.number}`);
      if (!result || 'error' in result) {
        missing++;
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
    note(`Answers: ${taken.length - missing} of ${taken.length}; findings still in main: ${findings.length}`);
    if (findings.length === 0) {
      note('Duplicate review: nothing found.');
      return finish(0);
    }
    const comment = redact(formatComment(findings, options.since, taken.length));
    const issue = (env.DUPLICATE_REVIEW_ISSUE ?? '').trim();
    if (issue) {
      deps.postComment(issue, comment);
      note(`Posted ${findings.length} findings to the issue ${issue}.`);
    } else {
      note('DUPLICATE_REVIEW_ISSUE is not set: the findings are only in this summary.');
    }
    summary.push('', comment);
    return finish(0);
  } catch (error) {
    note(`Duplicate review failed: ${error.message}`);
    return finish(1);
  }

  function finish(code) {
    deps.appendSummary(redact(summary.join('\n')) + '\n');
    return code;
  }
}

module.exports = { runReview, estimate, fitInput, formatComment, InputLimitChars, SkipMessage };
