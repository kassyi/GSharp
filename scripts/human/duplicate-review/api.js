'use strict';

// The Message Batches API calls of the weekly review, as raw HTTP (Node's fetch; no SDK, no package). `fetchFn` is
// injected so that the self-test never reaches the network.
//   POST /v1/messages/batches                 create; the body is {requests: [{custom_id, params}]}
//   GET  /v1/messages/batches/{id}            status; processing_status is "ended" when every request is done
//   GET  /v1/messages/batches/{id}/results    one JSON object per line: {custom_id, result: {type, message | error}}
// A batch belongs to the account of the key that created it: status and results are read with that key only.

const BaseUrl = 'https://api.anthropic.com';
const ApiVersion = '2026-10-21';
const Model = 'claude-sonnet-5-5';
const MaxTokens = 16000;

class ApiError extends Error {}

/** The deadline of the run passed while a request or a wait was going on; the batch itself is fine and keeps running. */
class DeadlineReached extends Error {}

/**
 * @param {typeof fetch} fetchFn
 * @param {string} key
 * @param {string} method
 * @param {string} urlPath
 * @param {unknown} [body]
 * @param {{deadline: number, now: () => number, timers?: {setTimeout: Function, clearTimeout: Function}}} [clock]
 *   when given, the request (the response and the read of its body) is aborted at the deadline: DeadlineReached
 * @returns {Promise<{status: number, text: string, json: any}>}
 */
async function send(fetchFn, key, method, urlPath, body, clock) {
  const controller = new AbortController();
  const timers = clock && clock.timers ? clock.timers : { setTimeout, clearTimeout };
  const timer = clock ? timers.setTimeout(() => controller.abort(), Math.max(0, clock.deadline - clock.now())) : null;
  let response;
  let text;
  try {
    response = await fetchFn(BaseUrl + urlPath, {
      method,
      headers: { 'x-api-key': key, 'anthropic-version': ApiVersion, 'content-type': 'application/json' },
      body: body === undefined ? undefined : JSON.stringify(body),
      signal: controller.signal,
    });
    text = await response.text();
  } catch (error) {
    if (controller.signal.aborted) {
      throw new DeadlineReached('a request was still going on at the deadline');
    }
    throw error;
  } finally {
    if (timer !== null) {
      timers.clearTimeout(timer);
    }
  }
  let json = null;
  try {
    json = JSON.parse(text);
  } catch (error) {
    json = null; // the results of a batch are JSON lines, not one document
  }
  return { status: response.status, text, json };
}

/** The error type and message of a response, empty strings when the body has none. */
function errorOf(response) {
  const error = response.json && response.json.error ? response.json.error : {};
  return { type: String(error.type ?? ''), message: String(error.message ?? '') };
}

/**
 * Why a key cannot be used for the review, or '' when the response is not one of those failures: 'unauthorized' for a
 * 401, 'no-credit' for a 402 or a 400 invalid_request_error whose message names the credit or the balance.
 */
function keyFailureOf(response) {
  if (response.status === 401) {
    return 'unauthorized';
  }
  const { type, message } = errorOf(response);
  if (response.status === 402 || (type === 'invalid_request_error' && /credit|balance/i.test(message))) {
    return 'no-credit';
  }
  return '';
}

/** One request of a batch for the pull request `number`: the context file, then the instructions. */
function batchRequest(number, context, prompt) {
  return {
    custom_id: `pr-${number}`,
    params: {
      model: Model,
      max_tokens: MaxTokens,
      messages: [{ role: 'user', content: `${context}\n\n---\n\n${prompt}` }],
    },
  };
}

/**
 * Creates the batch with the first key that can. A key without credit or refused with 401 is skipped; any other
 * failure stops the review (ApiError). The message of an ApiError names the key by `label` only.
 * @returns {Promise<{index: number, key: string, id: string} | {tried: number}>}
 */
async function createBatch(fetchFn, keys, requests, label, log, clock) {
  for (let index = 0; index < keys.length; index++) {
    const name = label(index);
    let response;
    try {
      response = await send(fetchFn, keys[index], 'POST', '/v1/messages/batches', { requests }, clock);
    } catch (error) {
      if (error instanceof DeadlineReached) {
        throw new ApiError(`${name}: the batch was not created before the time limit of this run`);
      }
      throw new ApiError(`${name}: the request could not be sent (${error.message})`);
    }
    if (response.status >= 200 && response.status < 300 && response.json && response.json.id) {
      return { index, key: keys[index], id: String(response.json.id) };
    }
    const failure = keyFailureOf(response);
    if (failure) {
      log(`${name}: skipped (${failure})`);
      continue;
    }
    const { type, message } = errorOf(response);
    throw new ApiError(`${name}: creating the batch failed with HTTP ${response.status} ${type} ${message}`.trim());
  }
  return { tried: keys.length };
}

/**
 * The batch object, retrying a failed poll (429, 5xx, a lost connection) a few times with a growing pause. A pause
 * that would end after the deadline is not taken: DeadlineReached.
 * @param {{sleep: (ms: number) => Promise<void>, now: () => number, deadline: number, timers?: object}} clock
 */
async function retrieveBatch(fetchFn, key, id, clock, attempts = 5) {
  for (let attempt = 1; ; attempt++) {
    let response = null;
    let problem = '';
    try {
      response = await send(fetchFn, key, 'GET', `/v1/messages/batches/${id}`, undefined, clock);
    } catch (error) {
      if (error instanceof DeadlineReached) {
        throw error;
      }
      problem = `the request could not be sent (${error.message})`;
    }
    if (response && response.status === 200 && response.json) {
      return response.json;
    }
    if (response) {
      const { type, message } = errorOf(response);
      problem = `HTTP ${response.status} ${type} ${message}`.trim();
    }
    const retryable = !response || response.status === 429 || response.status >= 500;
    if (!retryable || attempt >= attempts) {
      throw new ApiError(`reading the batch failed: ${problem}`);
    }
    const pause = attempt * 5000;
    if (clock.now() + pause >= clock.deadline) {
      throw new DeadlineReached(problem);
    }
    await clock.sleep(pause);
  }
}

/**
 * Waits until the batch has ended, polling every `pollMs`. The time is measured on the wall clock (`now`) against a
 * `deadline` that was set when the process started, so the time of the requests and of the pauses counts.
 * @param {{pollMs: number, deadline: number, sleep: (ms: number) => Promise<void>, now: () => number}} options
 * @returns {Promise<{ended: true, batch: any} | {ended: false}>}
 */
async function waitForBatch(fetchFn, key, id, { pollMs, deadline, sleep, now, timers }) {
  for (;;) {
    let batch;
    try {
      batch = await retrieveBatch(fetchFn, key, id, { sleep, now, deadline, timers });
    } catch (error) {
      if (error instanceof DeadlineReached) {
        return { ended: false };
      }
      throw error;
    }
    if (batch.processing_status === 'ended') {
      return { ended: true, batch };
    }
    if (now() + pollMs >= deadline) {
      return { ended: false };
    }
    await sleep(pollMs);
  }
}

/**
 * The results of an ended batch by `custom_id`: the text of the answer for a request that succeeded, or an object
 * {error} for one that did not (errored, canceled, expired). The order of the lines means nothing.
 * @returns {Promise<Map<string, {text: string} | {error: string}>>}
 */
async function fetchResults(fetchFn, key, id, clock) {
  const response = await send(fetchFn, key, 'GET', `/v1/messages/batches/${id}/results`, undefined, clock);
  if (response.status !== 200) {
    const { type, message } = errorOf(response);
    throw new ApiError(`reading the results failed: HTTP ${response.status} ${type} ${message}`.trim());
  }
  const results = new Map();
  for (const line of response.text.split('\n')) {
    if (line.trim().length === 0) {
      continue;
    }
    let entry;
    try {
      entry = JSON.parse(line);
    } catch (error) {
      continue; // a broken line holds no answer; the request then counts as missing
    }
    const outcome = entry.result ?? {};
    if (outcome.type === 'succeeded' && outcome.message && Array.isArray(outcome.message.content)) {
      const text = outcome.message.content.filter((block) => block.type === 'text').map((block) => block.text).join('\n');
      results.set(String(entry.custom_id), { text });
    } else {
      results.set(String(entry.custom_id), { error: String(outcome.type ?? 'unknown') });
    }
  }
  return results;
}

module.exports = {
  ApiError, DeadlineReached, ApiVersion, Model, MaxTokens, keyFailureOf, batchRequest, createBatch, waitForBatch, fetchResults,
};
