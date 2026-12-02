'use strict';

// The answer of the model: one line per added method,
//   `<added path>:<line> <name>` | <verdict> | <existing path>:<line> <name> or - | <one sentence>
// The model writes the backticks and the paths in slightly different ways, and a sentence may hold a `|`, so a line
// is cut at its first three ` | ` only. A line that does not fit is dropped (the person would not trust a guess).

const Verdicts = new Set(['duplicate', 'diverging', 'unrelated']);

/** `path:12 Name` with optional backticks around it, or null. */
function parseLocation(text) {
  const match = /^`?([^\s`:]+):(\d+)\s+([^\s`]+)`?$/.exec(text.trim());
  return match ? { path: match[1], line: Number(match[2]), name: match[3] } : null;
}

/**
 * @param {string} text the whole answer
 * @returns {{added: {path: string, line: number, name: string}, verdict: string, existing: {path: string, line: number, name: string} | null, note: string}[]}
 */
function parseVerdictLines(text) {
  const entries = [];
  for (const raw of text.split('\n')) {
    const fields = [];
    let rest = raw.trim();
    for (let i = 0; i < 3; i++) {
      const cut = rest.indexOf(' | ');
      if (cut < 0) {
        break;
      }
      fields.push(rest.slice(0, cut));
      rest = rest.slice(cut + 3);
    }
    if (fields.length !== 3) {
      continue;
    }
    const verdict = fields[1].replace(/[`*\s]/g, '').toLowerCase();
    const added = parseLocation(fields[0]);
    const existing = fields[2].trim().replace(/`/g, '') === '-' ? null : parseLocation(fields[2]);
    if (!Verdicts.has(verdict) || !added || (verdict !== 'unrelated' && !existing)) {
      continue;
    }
    entries.push({ added, verdict, existing, note: rest.trim() });
  }
  return entries;
}

// "looks like an oversight" and "is now an oversight" count; "not an oversight" does not
const NegatedOversight = /\b(?:not|no|isn't|never)\b[^.|]{0,30}\boversight\b/i;

/** The lines worth a person's time: every duplicate, and a diverging pair whose sentence calls the difference an oversight. */
function keepFindings(entries) {
  return entries.filter((entry) =>
    entry.verdict === 'duplicate'
    || (entry.verdict === 'diverging' && /oversight/i.test(entry.note) && !NegatedOversight.test(entry.note)));
}

module.exports = { parseVerdictLines, keepFindings };
