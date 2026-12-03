'use strict';

// `node scripts/human/duplicate-review.js --self-test`: the parts of the review that need no network, no git and no
// key. The API is a fake `fetch` that behaves like the real one where it matters (an account owns its batches, a key
// without credit is refused with a 400 whose text names the balance, and an error body echoes the key it was sent).

const assert = require('node:assert/strict');
const { parseKeys, keyLabel, makeRedactor } = require('./keys');
const { parseVerdictLines, keepFindings } = require('./verdicts');
const { keyFailureOf } = require('./api');
const {
  runReview, fitInput, estimate, formatComment, SkipMessage, CommentLimit, SummaryLimitBytes, ArtifactName,
} = require('./flow');
const { declaresMethod } = require('./declarations');
const { DefaultMaxMinutes, defaultSince, candidateArguments } = require('./options');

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

const RequestMs = 1000;

function fakeApi({ creditless = [], failCreateWith = 0, endsAfterPolls = 1, results, pollFailsWith = 0, hang = '' }) {
  const calls = [];
  const clock = { t: Date.UTC(2026, 11, 3, 18, 0, 0) };
  // Timers on the fake clock: a request that hangs waits for the earliest one, which moves the clock to it and fires
  const pending = new Set();
  const timers = {
    setTimeout: (fn, ms) => {
      const timer = { fn, at: clock.t + ms };
      pending.add(timer);
      return timer;
    },
    clearTimeout: (timer) => pending.delete(timer),
  };
  const hangs = (init) => new Promise((resolve, reject) => {
    init.signal.addEventListener('abort', () => reject(Object.assign(new Error('The operation was aborted'), { name: 'AbortError' })));
    queueMicrotask(() => {
      const earliest = [...pending].sort((left, right) => left.at - right.at)[0];
      pending.delete(earliest);
      clock.t = Math.max(clock.t, earliest.at);
      earliest.fn();
    });
  });
  const owner = new Map();
  let polls = 0;
  const reply = (status, body) => ({ status, text: async () => (typeof body === 'string' ? body : JSON.stringify(body)) });
  const fetchFn = async (url, init) => {
    clock.t += RequestMs;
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
    if (hang === 'poll' && route === 'GET /v1/messages/batches/msgbatch_1') {
      return hangs(init);
    }
    if (hang === 'results' && route === 'GET /v1/messages/batches/msgbatch_1/results') {
      return hangs(init);
    }
    if (route === 'GET /v1/messages/batches/msgbatch_1') {
      polls++;
      if (pollFailsWith) {
        return reply(pollFailsWith, { type: 'error', error: { type: 'api_error', message: `busy for ${key}` } });
      }
      return reply(200, { id: 'msgbatch_1', processing_status: polls > endsAfterPolls ? 'ended' : 'in_progress' });
    }
    if (route === 'GET /v1/messages/batches/msgbatch_1/results') {
      return reply(200, results);
    }
    throw new Error(`unexpected call ${route}`);
  };
  return { fetchFn, calls, clock, timers, pending };
}

const resultLine = (number, text) => JSON.stringify({
  custom_id: `pr-${number}`,
  result: { type: 'succeeded', message: { content: [{ type: 'thinking', thinking: '...' }, { type: 'text', text }] } },
});

// Both pull requests of the harness with candidates (11 and 9) are answered, the second with nothing worth keeping
const answersOf = (answerOf11) => [resultLine(11, answerOf11), resultLine(9, 'a.cs:1 A | unrelated | - | - | Different questions.')].join('\n');

function harness({ env, api, merges, existing = () => true, dryRun = false, maxMs = 3600000, postFails = false }) {
  const log = [];
  const summary = [];
  const comments = [];
  const events = [];
  const reports = [];
  const startedAt = api.clock.t;
  const deps = {
    prompt: 'PROMPT',
    listMerges: () => merges,
    candidatesFor: (pr) => ({ added: 3, file: pr.number % 2 === 0 ? null : `ctx-${pr.number}.md` }),
    readContext: (file) => `context of ${file}`,
    existsAtHead: existing,
    postComment: (issue, body) => {
      events.push('post');
      if (postFails) {
        throw new Error('gh issue comment failed');
      }
      comments.push({ issue, body });
    },
    fetchFn: api.fetchFn,
    sleep: async (ms) => { api.clock.t += ms; },
    timers: api.timers,
    writeReport: (text) => reports.push(text),
    now: () => api.clock.t,
    log: (line) => log.push(line),
    appendSummary: (text) => {
      events.push('summary');
      summary.push(text);
    },
  };
  const run = () => runReview({ since: '2026-11-26T18:14:00Z', dryRun, env, deadline: startedAt + maxMs, pollMs: 60000 }, deps);
  return { run, log, summary, comments, events, reports, api, startedAt };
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

test('a batch that does not end in time: its id goes to the summary and the comment, and the run stays inside its deadline', async () => {
  const api = fakeApi({ endsAfterPolls: 100000, results: '' });
  const h = harness({
    env: { ANTHROPIC_API_KEYS: `${KeyOne}\n${KeyTwo}`, DUPLICATE_REVIEW_ISSUE: '77' }, api, merges: Merges, maxMs: 10 * 60000,
  });

  assert.equal(await h.run(), 0);

  const message = 'Batch msgbatch_1 (created with key 1 (...a1B9)) did not end before the time limit of this run';
  assert.ok(h.summary.join('\n').includes(message), h.summary.join('\n'));
  assert.equal(h.comments.length, 1);
  assert.ok(h.comments[0].body.includes(message), h.comments[0].body);
  assert.ok(api.clock.t <= h.startedAt + 10 * 60000, `the run went on to ${(api.clock.t - h.startedAt) / 60000} minutes`);
  assertNoKeyLeak([...h.log, ...h.summary, h.comments[0].body], [KeyOne, KeyTwo]);
});

test('the time of the requests counts: a deadline between two polls is not crossed by a slow request', async () => {
  // each poll costs 1 s of request time and the pause is 60 s: a 130 s deadline allows two polls, not three
  const api = fakeApi({ endsAfterPolls: 100000, results: '' });
  const h = harness({ env: { ANTHROPIC_API_KEYS: KeyOne }, api, merges: Merges, maxMs: 130000 });

  assert.equal(await h.run(), 0);

  const polls = api.calls.filter((c) => c.route === 'GET /v1/messages/batches/msgbatch_1').length;
  assert.ok(polls <= 3, `${polls} polls`);
  assert.ok(api.clock.t <= h.startedAt + 130000, `${(api.clock.t - h.startedAt) / 1000} s`);
});

test('a poll that keeps failing is given up at the deadline, not after its back-off', async () => {
  const api = fakeApi({ pollFailsWith: 503, results: '' });
  const h = harness({ env: { ANTHROPIC_API_KEYS: KeyOne }, api, merges: Merges, maxMs: 12000 });

  assert.equal(await h.run(), 0);

  assert.ok(h.summary.join('\n').includes('did not end before the time limit'), h.summary.join('\n'));
  assert.ok(api.clock.t <= h.startedAt + 12000, `${(api.clock.t - h.startedAt) / 1000} s`);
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
  const api = fakeApi({ results: answersOf(answer) });
  const h = harness({ env: { ANTHROPIC_API_KEYS: KeyOne }, api, merges: Merges });

  assert.equal(await h.run(), 0);

  assert.equal(h.comments.length, 0);
  assert.ok(h.summary.join('\n').includes('DUPLICATE_REVIEW_ISSUE is not set'));
  assert.ok(h.summary.join('\n').includes('#11 (feat: the eleventh)'));
});

test('a pair the model reports from both of its methods is posted once; a different pair stays', async () => {
  const answer = [
    'a/One.cs:5 Foo | duplicate | a/Two.cs:9 Foo | - | Same body.',
    'a/Two.cs:9 Foo | duplicate | a/One.cs:5 Foo | - | Same body, seen from the other side.',
    'a/Three.cs:7 Foo | duplicate | a/One.cs:5 Foo | - | A third copy.',
  ].join('\n');
  const api = fakeApi({ results: answersOf(answer) });
  const h = harness({ env: { ANTHROPIC_API_KEYS: KeyOne, DUPLICATE_REVIEW_ISSUE: '77' }, api, merges: Merges });

  assert.equal(await h.run(), 0);

  const body = h.comments[0].body;
  assert.ok(body.includes('Same body.'));
  assert.ok(!body.includes('seen from the other side'), body);
  assert.ok(body.includes('A third copy.'));
  assert.ok(h.log.some((line) => line.includes('findings still in main: 2')), h.log.join('\n'));
});

// --- the intent of a diverging pair ---

test('the intent column decides; the sentence is read only when there is no column', () => {
  const line = (rest) => `a.cs:1 A | diverging | b.cs:2 B | ${rest}`;
  const intents = parseVerdictLines([
    line('oversight | The old one ignores the partial part.'),
    line('intended | Each caller needs its own answer; no oversight here.'),
    line('The difference is not intended; it looks like an oversight.'),
    line('It is not an oversight, the callers differ.'),
    line("This isn't an oversight."),
    line('There is no oversight; both are intended.'),
    line('The new one is an oversight of the author.'),
  ].join('\n')).map((entry) => entry.intent);
  assert.deepEqual(intents, ['oversight', 'intended', 'oversight', 'intended', 'intended', 'intended', 'oversight']);
});

test('a diverging pair is kept for an oversight only, also when "not intended" is written', () => {
  const kept = keepFindings(parseVerdictLines([
    'a.cs:1 A | diverging | b.cs:2 B | The difference is not intended; it looks like an oversight.',
    'a.cs:2 B | diverging | b.cs:3 C | It is not an oversight.',
    'a.cs:3 C | diverging | b.cs:4 D | oversight | Result differs for partial methods.',
    'a.cs:4 D | diverging | b.cs:5 E | intended | Different callers.',
  ].join('\n')));
  assert.deepEqual(kept.map((entry) => entry.added.name), ['A', 'C']);
});

test('a pipe in the sentence stays in it when the intent column is there', () => {
  const [entry] = parseVerdictLines('a.cs:1 A | diverging | b.cs:2 B | oversight | One result | the other result.');
  assert.equal(entry.intent, 'oversight');
  assert.equal(entry.note, 'One result | the other result.');
});

// --- the re-check in main ---

test('a call is not a declaration', () => {
  const calls = [
    '        return Name(x);', '        await Name(x);', '        var v = new Name(x);', '        throw Name(x);',
    '        x = Name(y);', '        else Name(x);', '        yield return Name(x);', '        owner.Name(x);',
  ];
  for (const call of calls) {
    assert.equal(declaresMethod(`class C\n{\n${call}\n}\n`, 'Name'), false, call);
  }
});

test('a declaration is one', () => {
  const declarations = [
    '    public static bool Name(int x)', '    private Task<int> Name<T>(T x) =>', '    internal static ImmutableArray<string> Name(',
    '    void Name()', '    public override string Name(int[] x)',
  ];
  for (const declaration of declarations) {
    assert.equal(declaresMethod(`class C\n{\n${declaration}\n}\n`, 'Name'), true, declaration);
  }
  assert.equal(declaresMethod('class C { bool Other(int x) => true; }', 'Name'), false);
});

// --- what the entry script computes ---

test('the default start of the window is seven days before the run, to the minute, in UTC', () => {
  assert.equal(defaultSince(Date.UTC(2026, 11, 3, 18, 14, 52, 500)), '2026-11-26T18:14:00Z');
  assert.equal(defaultSince(Date.UTC(2026, 0, 3, 0, 0, 0)), '2025-12-27T00:00:00Z');
});

test('the head of a pull request is its merge commit and the base is the first parent', () => {
  const args = candidateArguments('proj', { hash: 'abc123', number: 7, title: 'fix: t' }, 'work');
  assert.equal(args[args.indexOf('--head') + 1], 'abc123');
  assert.equal(args[args.indexOf('--base') + 1], 'abc123^1');
  assert.ok(!args.some((arg) => arg.includes('^2')));
});

test('the script default, its help and the timeout of the workflow agree on one number', () => {
  const fs = require('node:fs');
  const path = require('node:path');
  const root = path.resolve(__dirname, '..', '..', '..');
  const workflow = fs.readFileSync(path.join(root, '.github', 'workflows', 'duplicate-review.yml'), 'utf8');
  const script = fs.readFileSync(path.join(root, 'scripts', 'human', 'duplicate-review.js'), 'utf8');
  const timeout = Number(/timeout-minutes: (\d+)/.exec(workflow)[1]);
  assert.ok(timeout >= DefaultMaxMinutes + 30, `${timeout} minutes is too close to ${DefaultMaxMinutes}`);
  assert.ok(workflow.includes(`${DefaultMaxMinutes} minutes after it starts`), 'the workflow comment names another number');
  assert.ok(!/--max-minutes[ =]\d/.test(workflow), 'the workflow overrides the default');
  assert.ok(script.includes(`default ${DefaultMaxMinutes}`), 'the help names another number');
});

// --- the comment ---

function manyFindings(count, note) {
  const lines = [];
  for (let i = 0; i < count; i++) {
    lines.push(`a/One.cs:${i + 1} F${i} | duplicate | a/Two.cs:${i + 1} F${i} | ${note}`);
  }
  return lines.join('\n');
}

test('a comment over the limit is cut with a line that counts what is left out', () => {
  const findings = parseVerdictLines(manyFindings(300, 'x'.repeat(300))).map((entry) => ({ pr: { number: 5, title: 'fix: t' }, entry }));
  const whole = formatComment(findings, '2026-11-26T18:14:00Z', 1);
  const cut = formatComment(findings, '2026-11-26T18:14:00Z', 1, CommentLimit);
  assert.equal(whole.left, 0);
  assert.ok(whole.text.length > CommentLimit);
  assert.ok(cut.text.length <= CommentLimit, `${cut.text.length} characters`);
  assert.ok(cut.left > 0 && cut.left < 300);
  assert.ok(cut.text.includes(`${cut.left} more findings do not fit in a comment`), cut.text.slice(-300));
});

test('all findings are in the summary before the comment is posted, also when the comment is cut or cannot be posted', async () => {
  const answer = manyFindings(300, 'x'.repeat(300));
  const api = fakeApi({ results: answersOf(answer) });
  const env = { ANTHROPIC_API_KEYS: KeyOne, DUPLICATE_REVIEW_ISSUE: '77' };

  const cut = harness({ env, api, merges: Merges });
  assert.equal(await cut.run(), 0);
  assert.ok(cut.comments[0].body.length <= CommentLimit);
  const summaryText = cut.summary.join('\n');
  assert.equal(summaryText.split('a/One.cs:').length - 1, 300, 'the summary must list every finding');
  assert.ok(summaryText.includes('findings were left out of the comment for its size'));
  assert.ok(cut.events.indexOf('summary') >= 0 && cut.events.indexOf('summary') < cut.events.indexOf('post'), 'summary first');

  const failing = harness({ env, api: fakeApi({ results: answersOf(answer) }), merges: Merges, postFails: true });
  assert.equal(await failing.run(), 1);
  const failedSummary = failing.summary.join('\n');
  assert.equal(failedSummary.split('a/One.cs:').length - 1, 300, 'a failed comment must not lose the findings');
  assert.ok(failedSummary.includes('failed: gh issue comment failed'), failedSummary.slice(-300));
});

// --- failed requests, the unfinished notice, the size of the summary, the abort at the deadline ---

const erroredLine = (number) => JSON.stringify({
  custom_id: `pr-${number}`, result: { type: 'errored', error: { type: 'error', error: { type: 'api_error', message: 'overloaded' } } },
});

test('a request that errored fails the run, and the answers that came are still reported', async () => {
  const answer = 'a/One.cs:5 Foo | duplicate | a/Two.cs:9 Foo | Same body.';
  const api = fakeApi({ results: [resultLine(11, answer), erroredLine(9)].join('\n') });
  const h = harness({ env: { ANTHROPIC_API_KEYS: KeyOne, DUPLICATE_REVIEW_ISSUE: '77' }, api, merges: Merges });

  assert.equal(await h.run(), 1);

  assert.equal(h.comments.length, 1);
  assert.ok(h.comments[0].body.includes('`a/One.cs:5 Foo`'));
  const text = h.summary.join('\n');
  assert.ok(text.includes('no answer for #9 (fix: the ninth): errored'), text);
  assert.ok(text.includes('Answers: 1 of 2'), text);
});

test('an errored or missing request is never reported as "nothing found" with exit 0', async () => {
  for (const results of [erroredLine(11) + '\n' + erroredLine(9), resultLine(11, 'a.cs:1 A | unrelated | - | - | x.')]) {
    const h = harness({ env: { ANTHROPIC_API_KEYS: KeyOne }, api: fakeApi({ results }), merges: Merges });

    assert.equal(await h.run(), 1);

    const text = h.summary.join('\n');
    assert.ok(text.includes('requests did not succeed'), text);
    assert.ok(!text.includes('Duplicate review: nothing found.'), text);
  }
});

test('an unfinished batch whose notice cannot be posted fails the run; without an issue it ends with 0', async () => {
  const unfinished = () => fakeApi({ endsAfterPolls: 100000, results: '' });
  const failing = harness({
    env: { ANTHROPIC_API_KEYS: KeyOne, DUPLICATE_REVIEW_ISSUE: '77' }, api: unfinished(), merges: Merges, maxMs: 600000, postFails: true,
  });
  assert.equal(await failing.run(), 1);
  assert.ok(failing.summary.join('\n').includes('Batch msgbatch_1'), 'the id must be in the summary');

  const quiet = harness({ env: { ANTHROPIC_API_KEYS: KeyOne }, api: unfinished(), merges: Merges, maxMs: 600000 });
  assert.equal(await quiet.run(), 0);
});

test('the job summary stays under its limit with a line that names the artifact; the report and the artifact hold everything', async () => {
  const answer = manyFindings(2000, 'x'.repeat(1000));
  const h = harness({
    env: { ANTHROPIC_API_KEYS: KeyOne, DUPLICATE_REVIEW_ISSUE: '77' }, api: fakeApi({ results: answersOf(answer) }), merges: Merges,
  });

  assert.equal(await h.run(), 0);

  const bytes = h.summary.reduce((sum, piece) => sum + Buffer.byteLength(piece), 0);
  assert.ok(bytes <= SummaryLimitBytes, `${bytes} bytes in the summary`);
  assert.ok(h.summary.join('\n').includes(`the whole report is in the artifact ${ArtifactName}`));
  const report = h.reports[h.reports.length - 1];
  assert.equal(report.split('a/One.cs:').length - 1, 2000, 'the report must hold every finding');
  assert.ok(h.comments[0].body.includes(`they are in the artifact ${ArtifactName} of this run`), h.comments[0].body.slice(-400));
  assert.ok(h.comments[0].body.length <= CommentLimit);
});

test('the workflow uploads the report file the script writes, under the artifact name the comment names', () => {
  const fs = require('node:fs');
  const path = require('node:path');
  const root = path.resolve(__dirname, '..', '..', '..');
  const workflow = fs.readFileSync(path.join(root, '.github', 'workflows', 'duplicate-review.yml'), 'utf8');
  const script = fs.readFileSync(path.join(root, 'scripts', 'human', 'duplicate-review.js'), 'utf8');
  assert.ok(workflow.includes(`name: ${ArtifactName}`), 'the artifact name');
  assert.ok(workflow.includes('duplicate-review/report.md') && workflow.includes('--work-dir "$RUNNER_TEMP/duplicate-review"'));
  assert.ok(script.includes("path.join(workDir, 'report.md')"), 'the script writes report.md in the work folder');
});

test('a request that is still going on at the deadline is aborted, and the run ends with the batch id', async () => {
  for (const hang of ['poll', 'results']) {
    const api = fakeApi({ hang, endsAfterPolls: 0, results: '' });
    const h = harness({
      env: { ANTHROPIC_API_KEYS: KeyOne, DUPLICATE_REVIEW_ISSUE: '77' }, api, merges: Merges, maxMs: 600000,
    });

    assert.equal(await h.run(), 0, hang);

    assert.ok(h.summary.join('\n').includes('did not end before the time limit'), `${hang}: ${h.summary.join('\n')}`);
    assert.equal(h.comments.length, 1, hang);
    assert.equal(api.clock.t, h.startedAt + 600000, `${hang}: the abort comes at the deadline, not later`);
    assert.equal(api.pending.size, 0, 'every timer is cleared');
  }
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
