'use strict';

// The API keys of the weekly review. Several keys (one per line in the secret ANTHROPIC_API_KEYS) let the review run
// on more than one account. A key is never printed: a log line names it by its position and its last four characters
// (key 2 (...a1B9)), which is what the Console shows for a key. The logs of a public repository are readable by anyone,
// and the masking of GitHub secrets only works when a whole value is printed, so every line goes through a redactor.

/**
 * The keys in the text of the secret: one per line, blank lines and lines that start with `#` ignored, surrounding
 * spaces cut, a repeated key kept once. `legacyKey` (the old secret ANTHROPIC_API_KEY) is read only when the list is empty.
 * @param {string | undefined} text
 * @param {string | undefined} legacyKey
 * @returns {string[]}
 */
function parseKeys(text, legacyKey) {
  const keys = [];
  for (const raw of (text ?? '').split(/\r?\n/)) {
    const line = raw.trim();
    if (line.length > 0 && !line.startsWith('#') && !keys.includes(line)) {
      keys.push(line);
    }
  }
  const legacy = (legacyKey ?? '').trim();
  if (keys.length === 0 && legacy.length > 0) {
    keys.push(legacy);
  }
  return keys;
}

/**
 * How a log names a key: its 1-based position and its last four characters.
 * @param {number} index 0-based position in the list
 * @param {string} key
 */
function keyLabel(index, key) {
  return `key ${index + 1} (...${key.slice(-4)})`;
}

const MinimumLeak = 5;

/**
 * A function that removes from a text every run of five or more characters that the keys contain (so the last four
 * characters of the label stay the longest piece of a key that can be printed), and anything shaped like a key.
 * @param {string[]} keys
 * @returns {(text: string) => string}
 */
function makeRedactor(keys) {
  const pieces = new Set();
  for (const key of keys) {
    for (let length = key.length; length >= MinimumLeak; length--) {
      for (let start = 0; start + length <= key.length; start++) {
        pieces.add(key.slice(start, start + length));
      }
    }
  }
  // Longest first, so that a whole key is replaced as one piece
  const ordered = [...pieces].sort((left, right) => right.length - left.length);
  return (text) => {
    let result = String(text).replace(/sk-ant-[A-Za-z0-9_-]+/g, '[redacted]');
    for (const piece of ordered) {
      if (result.includes(piece)) {
        result = result.split(piece).join('[redacted]');
      }
    }
    return result;
  };
}

module.exports = { parseKeys, keyLabel, makeRedactor };
