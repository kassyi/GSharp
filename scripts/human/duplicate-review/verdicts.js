'use strict';

// The answer of the model: one line per added method,
//   `<added path>:<line> <name>` | <verdict> | <existing path>:<line> <name> or - | <intent> | <one sentence>
// where <intent> is `intended` or `oversight` for a diverging pair and `-` otherwise. (The first version of the
// prompt had no intent column; such a line is still read, and its intent is taken from the sentence.)
// The model writes the backticks and the paths in slightly different ways, and a sentence may hold a `|`, so a line
// is cut at its first four ` | ` only. A line that does not fit is dropped (the person would not trust a guess).

const Verdicts = new Set(['duplicate', 'diverging', 'unrelated']);
const Intents = new Set(['intended', 'oversight', '-']);

/** `path:12 Name` with optional backticks around it, or null. */
function parseLocation(text) {
  const match = /^`?([^\s`:]+):(\d+)\s+([^\s`]+)`?$/.exec(text.trim());
  return match ? { path: match[1], line: Number(match[2]), name: match[3] } : null;
}

// Only a negation right in front of the word turns it round: "not an oversight", "no oversight", "isn't an oversight".
// "not intended, it looks like an oversight" still calls the difference an oversight.
const NegatedOversight = /\b(?:not|no|isn't|never)\s+(?:an?\s+|the\s+)?oversight\b/i;

/** The intent of a pair from a sentence that has no intent column of its own. */
function intentOfSentence(note) {
  return /oversight/i.test(note) && !NegatedOversight.test(note) ? 'oversight' : 'intended';
}

/**
 * @param {string} text the whole answer
 * @returns {{added: {path: string, line: number, name: string}, verdict: string, existing: {path: string, line: number, name: string} | null, intent: string, note: string}[]}
 */
function parseVerdictLines(text) {
  const entries = [];
  for (const raw of text.split('\n')) {
    const fields = [];
    let rest = raw.trim();
    for (let i = 0; i < 4; i++) {
      const cut = rest.indexOf(' | ');
      if (cut < 0) {
        break;
      }
      fields.push(rest.slice(0, cut));
      rest = rest.slice(cut + 3);
    }
    let intent = '';
    if (fields.length === 4 && Intents.has(fields[3].replace(/[`*\s]/g, '').toLowerCase())) {
      intent = fields[3].replace(/[`*\s]/g, '').toLowerCase();
    } else if (fields.length >= 3) {
      // The old format: the fourth field, when there is one, belongs to the sentence
      rest = fields.length === 4 ? `${fields[3]} | ${rest}` : rest;
      fields.length = 3;
    } else {
      continue;
    }
    const verdict = fields[1].replace(/[`*\s]/g, '').toLowerCase();
    const added = parseLocation(fields[0]);
    const existing = fields[2].trim().replace(/`/g, '') === '-' ? null : parseLocation(fields[2]);
    if (!Verdicts.has(verdict) || !added || (verdict !== 'unrelated' && !existing)) {
      continue;
    }
    const note = rest.trim();
    entries.push({ added, verdict, existing, intent: intent || intentOfSentence(note), note });
  }
  return entries;
}

/** The lines worth a person's time: every duplicate, and a diverging pair whose intent is an oversight. */
function keepFindings(entries) {
  return entries.filter((entry) => entry.verdict === 'duplicate' || (entry.verdict === 'diverging' && entry.intent === 'oversight'));
}

/** `path:line name`, the same text for a method whichever side of a pair it stands on. */
function locationKey(location) {
  return `${location.path}:${location.line} ${location.name}`;
}

/**
 * The findings without the second report of a pair: when a pull request adds both methods, the model answers once for
 * each of them, and the pair comes back as A with B and as B with A. The first one is kept.
 * @template {{entry: {added: object, existing: object | null}}} T
 * @param {T[]} findings
 * @returns {T[]}
 */
function dropMirroredPairs(findings) {
  const seen = new Set();
  return findings.filter(({ entry }) => {
    const sides = [locationKey(entry.added), entry.existing ? locationKey(entry.existing) : '-'].sort();
    const key = sides.join('\n');
    if (seen.has(key)) {
      return false;
    }
    seen.add(key);
    return true;
  });
}

module.exports = { parseVerdictLines, keepFindings, dropMirroredPairs };
