'use strict';

// `node scripts/human/duplicate-review.js --self-test`: the parts of the review that need no network, no git and no
// key. The API is a fake `fetch` that behaves like the real one where it matters (an account owns its batches, a key
// without credit is refused with a 400 whose text names the balance, and an error body echoes the key it was sent).

const assert = require('node:assert/strict');
const { parseKeys, keyLabel, makeRedactor } = require('./keys');
const { parseVerdictLines, keepFindings } = require('./verdicts');
const { keyFailureOf } = require('./api');
const { runReview, fitInput, estimate, SkipMessage } = require('./flow');

const KeyOne = 'sk-ant-api03-Qm7vZk2LpR9xWc4TnB8dYf3HsJ6aE1uG-a1B9';
const KeyTwo = 'sk-ant-api03-Hy5tNe0KbV2cXr8MqD4zLw7PjU3oS9iF-c3D4';

const tests = [];
function test(name, body) {
  tests.push({ name, body });
}

// --- keys ---

test('the list of keys skips blank lines and comments, trims, drops repeats and reads CRLF', () => {
  assert.deepEqual(parseKeys(`# first account\r\n${KeyOne}\r\n\r\n  ${KeyTwo}  \n# ${KeyOne}\n${KeyOne}\n`, undefined), [KeyOne, KeyTwo]);
});

test('the old secret name is read only when the list is empty', () => {
  assert.deepEqual(parseKeys('', ` ${KeyTwo}\n`), [KeyTwo]);
  assert.deepEqual(parseKeys(undefined, KeyTwo), [KeyTwo]);
  assert.deepEqual(parseKeys(KeyOne, KeyTwo), [KeyOne]);
  assert.deepEqual(parseKeys('# only a comment\n', undefined), []);
});

test('a key is named by its position and its last four characters', () => {
  assert.equal(keyLabel(1, KeyOne), 'key 2 (...a1B9)');
});

test('the redactor removes any run of five key characters and key-shaped text, and keeps the label', () => {
  const redact = makeRedactor([KeyOne]);
  const text = `x ${KeyOne} y ${KeyOne.slice(10, 20)} z sk-ant-api03-other-key key 2 (...a1B9)`;
  const result = redact(text);
  assert.ok(result.includes('key 2 (...a1B9)'), result);
  for (let i = 0; i + 5 <= KeyOne.length; i++) {
    assert.ok(!result.includes(KeyOne.slice(i, i + 5)), `${KeyOne.slice(i, i + 5)} left in: ${result}`);
  }
});

// --- the answer of the model ---

test('result lines are cut at the first three separators, so a sentence may hold a pipe', () => {
  const [entry] = parseVerdictLines('`a/B.cs:12 Foo` | duplicate | `c/D.cs:3 Bar` | Same loop, a | b is only a name.');
  assert.deepEqual(entry.added, { path: 'a/B.cs', line: 12, name: 'Foo' });
  assert.deepEqual(entry.existing, { path: 'c/D.cs', line: 3, name: 'Bar' });
  assert.equal(entry.note, 'Same loop, a | b is only a name.');
});

test('broken lines are dropped', () => {
  const text = [
    'Here are my findings:',
    '`a/B.cs:12 Foo` | duplicate | `c/D.cs:3 Bar`', // no sentence
    '`a/B.cs:xx Foo` | duplicate | `c/D.cs:3 Bar` | line is not a number.',
    '`a/B.cs:12 Foo` | similar | `c/D.cs:3 Bar` | not a verdict.',
    '`a/B.cs:12 Foo` | duplicate | - | a duplicate without a partner.',
    '`a/B.cs:12 Foo` | unrelated | - | different questions.',
    'B.cs:15 Baz | Diverging | src/D.cs:9 Qux | The old one is an oversight.',
  ].join('\n');
  assert.deepEqual(parseVerdictLines(text).map((e) => e.added.name + ':' + e.verdict), ['Foo:unrelated', 'Baz:diverging']);
});

test('only duplicates and diverging pairs called an oversight are kept', () => {
  const line = (verdict, note) => `a.cs:1 A | ${verdict} | b.cs:2 B | ${note}`;
  const kept = keepFindings(parseVerdictLines([
    line('duplicate', 'Same.'),
    line('diverging', 'The difference looks intended.'),
    line('diverging', 'The old one looks like an oversight.'),
    line('diverging', 'This is not an oversight, the callers differ.'),
    line('unrelated', 'The old one looks like an oversight.'),
  ].join('\n')));
  assert.deepEqual(kept.map((e) => e.note), ['Same.', 'The old one looks like an oversight.']);
});

// --- the credit check ---

test('a missing balance, 402 and 401 skip a key; other errors do not', () => {
  const answer = (status, type, message) => ({ status, json: { error: { type, message } }, text: '' });
  assert.equal(keyFailureOf(answer(400, 'invalid_request_error', 'Your credit balance is too low to access the API.')), 'no-credit');
  assert.equal(keyFailureOf(answer(402, 'billing_error', 'x')), 'no-credit');
  assert.equal(keyFailureOf(answer(401, 'authentication_error', 'invalid x-api-key')), 'unauthorized');
  assert.equal(keyFailureOf(answer(400, 'invalid_request_error', 'max_tokens: too large')), '');
  assert.equal(keyFailureOf(answer(429, 'rate_limit_error', 'slow down, credit')), '');
  assert.equal(keyFailureOf(answer(500, 'api_error', 'oops')), '');
});

// --- sizes ---

test('the input limit leaves out what does not fit, oldest first', () => {
  const { taken, left, total } = fitInput([{ number: 1, size: 60 }, { number: 2, size: 50 }, { number: 3, size: 30 }], 100);
  assert.deepEqual(taken.map((i) => i.number), [1, 3]);
  assert.deepEqual(left.map((i) => i.number), [2]);
  assert.equal(total, 90);
});

test('the estimate is half the standard price of Sonnet 5.5', () => {
  const { inputTokens, outputTokens, dollars } = estimate(4000000, 20);
  assert.equal(inputTokens, 1000000);
  assert.equal(outputTokens, 68000);
  assert.equal(dollars, 1 + 0.34);
});

// --- the whole flow with a fake API ---

function fakeApi({ creditless = [], failCreateWith = 0, endsAfterPolls = 1, results }) {
  const calls = [];
  const owner = new Map();
  let polls = 0;
  const reply = (status, body) => ({ status, text: async () => (typeof body === 'string' ? body : JSON.stringify(body)) });
  const fetchFn = async (url, init) => {
    const key = init.headers['x-api-key'];
    const route = `${init.method} ${url.replace('https://api.anthropic.com', '')}`;
    calls.push({ route, key });
    assert.equal(init.headers['anthropic-version'], '2026-10-21');
    if (route === 'POST /v1/messages/batches') {
      const body = JSON.parse(init.body);
      assert.equal(body.requests[0].params.model, 'claude-sonnet-5-5');
      assert.equal(body.requests[0].params.max_tokens, 16000);
      if (failCreateWith) {
        return reply(failCreateWith, { type: 'error', error: { type: 'api_error', message: `server trouble for ${key}` } });
      }
      if (creditless.includes(key)) {
        return reply(400, { type: 'error', error: { type: 'invalid_request_error', message: `Your credit balance is too low (${key})` } });
      }
      owner.set('msgbatch_1', key);
      return reply(200, { id: 'msgbatch_1', type: 'message_batch', processing_status: 'in_progress' });
    }
    if (owner.get('msgbatch_1') !== key) {
      return reply(404, { type: 'error', error: { type: 'not_found_error', message: `no such batch for ${key}` } });
    }
    if (route === 'GET /v1/messages/batches/msgbatch_1') {
      polls++;
      return reply(200, { id: 'msgbatch_1', processing_status: polls > endsAfterPolls ? 'ended' : 'in_progress' });
    }
    if (route === 'GET /v1/messages/batches/msgbatch_1/results') {
      return reply(200, results);
    }
    throw new Error(`unexpected call ${route}`);
  };
  return { fetchFn, calls };
}

const resultLine = (number, text) => JSON.stringify({
  custom_id: `pr-${number}`,
  result: { type: 'succeeded', message: { content: [{ type: 'thinking', thinking: '...' }, { type: 'text', text }] } },
});

function harness({ env, api, merges, existing = () => true, dryRun = false, maxWaitMs = 60000 }) {
  const log = [];
  const summary = [];
  const comments = [];
  const deps = {
    prompt: 'PROMPT',
    listMerges: () => merges,
    candidatesFor: (pr) => ({ added: 3, file: pr.number % 2 === 0 ? null : `ctx-${pr.number}.md` }),
    readContext: (file) => `context of ${file}`,
    existsAtHead: existing,
    postComment: (issue, body) => comments.push({ issue, body }),
    fetchFn: api.fetchFn,
    sleep: async () => {},
    log: (line) => log.push(line),
    appendSummary: (text) => summary.push(text),
  };
  const run = () => runReview({ since: '2026-11-26', dryRun, env, maxWaitMs, pollMs: 1000 }, deps);
  return { run, log, summary, comments };
}

const Merges = [
  { number: 12, title: 'fix: the twelfth' },
  { number: 11, title: 'feat: the eleventh' },
  { number: 10, title: 'refactor: the tenth' },
  { number: 9, title: 'fix: the ninth' },
];

function assertNoKeyLeak(texts, keys) {
  for (const text of texts) {
    for (const key of keys) {
      for (let i = 0; i + 5 <= key.length; i++) {
        assert.ok(!text.includes(key.slice(i, i + 5)), `a piece of a key is in the output: ${text}`);
      }
    }
  }
}

test('the first key without credit is skipped; the batch is made, asked and read with the second key', async () => {
  const answer = [
    '`a/One.cs:5 Foo` | duplicate | `a/Two.cs:9 Foo` | Same body.',
    '`a/One.cs:20 Bar` | diverging | `a/Two.cs:30 Bar` | The new one looks like an oversight.',
    '`a/One.cs:40 Baz` | duplicate | `a/Gone.cs:1 Baz` | Same, but Gone is merged by now.',
  ].join('\n');
  const api = fakeApi({ creditless: [KeyOne], results: [resultLine(11, answer), resultLine(9, 'nothing useful here')].join('\n') });
  const h = harness({
    env: { ANTHROPIC_API_KEYS: `${KeyOne}\n${KeyTwo}\n`, DUPLICATE_REVIEW_ISSUE: '77', GITHUB_EVENT_NAME: 'schedule' },
    api,
    merges: Merges,
    existing: (location) => location.path !== 'a/Gone.cs',
  });

  assert.equal(await h.run(), 0);

  const creates = api.calls.filter((c) => c.route === 'POST /v1/messages/batches').map((c) => c.key);
  assert.deepEqual(creates, [KeyOne, KeyTwo]);
  const later = api.calls.filter((c) => c.route !== 'POST /v1/messages/batches');
  assert.ok(later.length >= 3 && later.every((c) => c.key === KeyTwo), 'status and results must use the key that created the batch');
  const output = h.log.join('\n');
  assert.ok(output.includes('key 1 (...a1B9): skipped (no-credit)'), output);
  assert.ok(output.includes('Batch msgbatch_1 created with key 2 (...c3D4).'), output);
  assert.equal(h.comments.length, 1);
  assert.equal(h.comments[0].issue, '77');
  assert.ok(h.comments[0].body.includes('#11 (feat: the eleventh)'), h.comments[0].body);
  assert.ok(h.comments[0].body.includes('`a/One.cs:5 Foo`'));
  assert.ok(h.comments[0].body.includes('`a/One.cs:20 Bar`'));
  assert.ok(!h.comments[0].body.includes('Baz'), 'a pair that is gone from main must be dropped');
  assertNoKeyLeak([...h.log, ...h.summary, h.comments[0].body], [KeyOne, KeyTwo]);
});

test('every key without credit ends the run quietly with the skip message', async () => {
  const api = fakeApi({ creditless: [KeyOne, KeyTwo], results: '' });
  const h = harness({ env: { ANTHROPIC_API_KEYS: `${KeyOne}\n${KeyTwo}` }, api, merges: Merges });

  assert.equal(await h.run(), 0);

  assert.ok(h.summary.join('\n').includes(SkipMessage(2)), h.summary.join('\n'));
  assert.equal(SkipMessage(2), 'Duplicate review skipped: no API credit (2 keys tried).');
  assertNoKeyLeak([...h.log, ...h.summary], [KeyOne, KeyTwo]);
});

test('no key at all skips before any work', async () => {
  const api = fakeApi({ results: '' });
  const h = harness({ env: {}, api, merges: Merges });

  assert.equal(await h.run(), 0);

  assert.equal(api.calls.length, 0);
  assert.ok(h.summary.join('\n').includes('Duplicate review skipped: no API credit (0 keys tried).'));
});

test('another API error fails the run and names the key only by its label', async () => {
  const api = fakeApi({ failCreateWith: 529, results: '' });
  const h = harness({ env: { ANTHROPIC_API_KEYS: KeyOne }, api, merges: Merges });

  assert.equal(await h.run(), 1);

  const output = h.log.join('\n');
  assert.ok(output.includes('key 1 (...a1B9): creating the batch failed with HTTP 529 api_error'), output);
  assertNoKeyLeak([...h.log, ...h.summary], [KeyOne]);
});

test('a batch that does not end in time is reported by its id and the key label, exit 0', async () => {
  const api = fakeApi({ endsAfterPolls: 1000, results: '' });
  const h = harness({ env: { ANTHROPIC_API_KEYS: `${KeyOne}\n${KeyTwo}` }, api, merges: Merges, maxWaitMs: 3000 });

  assert.equal(await h.run(), 0);

  assert.ok(h.log.join('\n').includes('Batch msgbatch_1 (key 1 (...a1B9)) did not end in time'), h.log.join('\n'));
});

test('a dry run sends nothing and reads no key', async () => {
  const api = fakeApi({ results: '' });
  const h = harness({ env: { ANTHROPIC_API_KEYS: KeyOne }, api, merges: Merges, dryRun: true });

  assert.equal(await h.run(), 0);

  assert.equal(api.calls.length, 0);
  const output = h.log.join('\n');
  assert.ok(output.includes('pull requests with candidates: 2; sent: 2'), output);
  assert.ok(output.includes('estimated cost $'), output);
  assert.ok(output.includes('Dry run: no request was sent.'));
});

test('a pull request event never reaches the keys', async () => {
  const api = fakeApi({ results: '' });
  const h = harness({ env: { ANTHROPIC_API_KEYS: KeyOne, GITHUB_EVENT_NAME: 'pull_request' }, api, merges: Merges });

  assert.equal(await h.run(), 1);

  assert.equal(api.calls.length, 0);
});

test('findings without an issue number stay in the summary', async () => {
  const answer = 'a/One.cs:5 Foo | duplicate | a/Two.cs:9 Foo | Same body.';
  const api = fakeApi({ results: resultLine(11, answer) });
  const h = harness({ env: { ANTHROPIC_API_KEYS: KeyOne }, api, merges: Merges });

  assert.equal(await h.run(), 0);

  assert.equal(h.comments.length, 0);
  assert.ok(h.summary.join('\n').includes('DUPLICATE_REVIEW_ISSUE is not set'));
  assert.ok(h.summary.join('\n').includes('#11 (feat: the eleventh)'));
});

/** Runs every test; returns the number that failed. */
async function runSelfTest() {
  let failed = 0;
  for (const { name, body } of tests) {
    try {
      await body();
      process.stdout.write(`ok   ${name}\n`);
    } catch (error) {
      failed++;
      process.stdout.write(`FAIL ${name}\n     ${String(error.message).split('\n').join('\n     ')}\n`);
    }
  }
  process.stdout.write(`${tests.length - failed} of ${tests.length} self-tests passed.\n`);
  return failed;
}

module.exports = { runSelfTest };
