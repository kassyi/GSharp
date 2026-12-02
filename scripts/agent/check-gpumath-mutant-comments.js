#!/usr/bin/env node
// Verifies that the member citations in the comments of the GpuMath tests
// (tests/Stdlib/Kassyi.GSharp.Stdlib.GpuMath.Tests) still point at the code they describe in
// src/Stdlib/Kassyi.GSharp.Stdlib.GpuMath.
//
// A mutant comment names the member (method, constructor, property, operator, field or the method that holds
// a local function) of the product code that it changes, and quotes the changed code in backticks:
//   // mutant: GpuBigUInt.cs:ClearWord `0u` -> `1u`
//
// Citation forms: `File.cs:Member` (sets the file for what follows) and `:Member` (the same file, another
// member), e.g. `File.cs:Foo / :Bar`. A comment without a file name uses the last `File.cs` named earlier in
// the same file. A line number is not accepted in any form (`File.cs:N`, `:N`, `LN`, `line N`, `/ N`): lines
// move with every unrelated change, members do not.
//
// The range of a member is the declaration from its first token to the closing brace (or the `;` of an
// expression body), local functions and lambdas included. Overloads and same-named members of other types in
// the file are one range: all their bodies together. A file that has no such member, or whose braces cannot be
// matched, fails; the range is never widened.
//
// Match rules, applied to the range of the cited member only:
//   exact       the backtick quote, whitespace-normalized, is in the range exactly once; `...` in a quote
//               matches anything, and a trailing `;` may be left out. Zero occurrences is "gone" and two or
//               more is "ambiguous" (lengthen the quote until it is unique); both fail.
//   FUZZY       accepted, but printed on every run so that it stays visible:
//     qualifier the quote leaves out a receiver (`Type.`) or a numeric cast that the code has; counted once
//               like an exact quote, on the code without them.
//     helper    the clause names a helper in parentheses after the quote (`ax -= a` (DeviceAddSub(...)))
//               and that helper is called in the range.
//     shift     a shift shorthand (`>> 1`, `<< n`) for a `Shift*` helper call in the range with the
//               same operand.
// A quote after `after` (`after \`x\``) is context and is matched like any other quote.
// A citation without a quote: a few prose words (ThrowIfNull, Array.Copy, PadTo, WriteLimbs, memset,
// throw removed) must be in the range.
//
// Usage (from anywhere in the repository):
//   node scripts/agent/check-gpumath-mutant-comments.js [--root <repo-root>] [--verbose] [--self-test]
// Exits 1 on any mismatch, 2 on a usage error.
'use strict';

const fs = require('fs');
const path = require('path');

function printHelp() {
    console.log([
        'Usage: node scripts/agent/check-gpumath-mutant-comments.js [--root <dir>] [--verbose] [--self-test] [--help]',
        '',
        'Options:',
        '  --root <dir>  Repository root to check (default: resolved from script path)',
        '  --verbose     Print exact matches as well as FUZZY matches and mismatches',
        '  --self-test   Check the member range scanner against built-in sources and exit',
        '  --help        Show this help message',
    ].join('\n'));
}

function parseArgs(argv) {
    const options = { repoRoot: path.resolve(__dirname, '..', '..'), verbose: false, selfTest: false };
    for (let i = 0; i < argv.length; i++) {
        const arg = argv[i];
        if (arg === '--help' || arg === '-h') {
            printHelp();
            process.exit(0);
        } else if (arg === '--verbose') {
            options.verbose = true;
        } else if (arg === '--self-test') {
            options.selfTest = true;
        } else if (arg === '--root') {
            if (i + 1 >= argv.length) {
                console.error('Error: --root requires a directory argument.');
                process.exit(2);
            }
            options.repoRoot = path.resolve(argv[++i]);
        } else {
            console.error(`Error: unknown option '${arg}'. Run with --help for usage.`);
            process.exit(2);
        }
    }
    return options;
}

function listCsFiles(dir, out = []) {
    for (const entry of fs.readdirSync(dir, { withFileTypes: true })) {
        if (entry.name === 'bin' || entry.name === 'obj') {
            continue;
        }
        const full = path.join(dir, entry.name);
        if (entry.isDirectory()) {
            listCsFiles(full, out);
        } else if (entry.name.endsWith('.cs')) {
            out.push(full);
        }
    }
    return out;
}

function readText(file) {
    return fs.readFileSync(file, 'utf8').replace(/^﻿/, '');
}

function readLines(file) {
    return readText(file).split(/\r?\n/);
}

// ---------------------------------------------------------------------------------------------
// Member ranges of a C# source

// The source with comments, string and character literals and preprocessor lines replaced by spaces
// (newlines kept), so that braces can be counted and declarations read without being fooled by them.
function maskSource(src) {
    const out = src.split('');
    const n = src.length;
    const blank = (from, to) => {
        for (let k = from; k < to; k++) {
            if (out[k] !== '\n' && out[k] !== '\r') {
                out[k] = ' ';
            }
        }
    };
    const stringStart = /[$@]*"/y;
    const charLiteral = /'(?:\\(?:u[0-9a-fA-F]{4}|x[0-9a-fA-F]{1,4}|.)|[^\\'\n])'/y;
    let atLineStart = true;
    let i = 0;
    while (i < n) {
        const c = src[i];
        const d = src[i + 1];
        let end = i + 1;
        if (c === '/' && d === '/') {
            end = i;
            while (end < n && src[end] !== '\n') {
                end++;
            }
            blank(i, end);
        } else if (c === '/' && d === '*') {
            const close = src.indexOf('*/', i + 2);
            end = close < 0 ? n : close + 2;
            blank(i, end);
        } else if (c === '#' && atLineStart) {
            end = i;
            while (end < n && src[end] !== '\n') {
                end++;
            }
            blank(i, end);
        } else if (c === '"' || c === '$' || c === '@') {
            stringStart.lastIndex = i;
            const m = stringStart.exec(src);
            if (m) {
                end = maskStringEnd(src, i + m[0].length, m[0].slice(0, -1).includes('@'));
                blank(i, end);
            }
        } else if (c === '\'') {
            charLiteral.lastIndex = i;
            const m = charLiteral.exec(src);
            if (m) {
                end = i + m[0].length;
                blank(i, end);
            }
        }
        for (let k = i; k < end; k++) {
            if (src[k] === '\n') {
                atLineStart = true;
            } else if (!/\s/.test(src[k])) {
                atLineStart = false;
            }
        }
        i = end;
    }
    return out.join('');
}

// The index after the string whose opening quote ends just before `from`.
function maskStringEnd(src, from, verbatim) {
    const n = src.length;
    let quotes = 1;
    while (src[from - 1 + quotes] === '"' && from - 1 + quotes < n) {
        quotes++;
    }
    if (quotes >= 3 && src[from] === '"') {
        // Raw string literal: ends at a run of the same number of quotes.
        const close = src.indexOf('"'.repeat(quotes), from - 1 + quotes);
        return close < 0 ? n : close + quotes;
    }
    for (let k = from; k < n; k++) {
        if (verbatim) {
            if (src[k] === '"') {
                if (src[k + 1] === '"') {
                    k++;
                } else {
                    return k + 1;
                }
            }
        } else if (src[k] === '\\') {
            k++;
        } else if (src[k] === '"' || src[k] === '\n') {
            return k + 1;
        }
    }
    return n;
}

// The text with everything inside the outermost parentheses replaced by spaces (the parentheses stay).
function blankParens(text) {
    let depth = 0;
    let out = '';
    for (const ch of text) {
        if (ch === '(') {
            out += depth === 0 ? ch : ' ';
            depth++;
        } else if (ch === ')') {
            depth = Math.max(0, depth - 1);
            out += depth === 0 ? ch : ' ';
        } else {
            out += depth > 0 ? ' ' : ch;
        }
    }
    return out;
}

function stripAttributes(header) {
    let h = header.trim();
    while (h.startsWith('[')) {
        let depth = 0;
        let k = 0;
        for (; k < h.length; k++) {
            if (h[k] === '[') {
                depth++;
            } else if (h[k] === ']') {
                depth--;
                if (depth === 0) {
                    break;
                }
            }
        }
        if (k >= h.length) {
            break;
        }
        h = h.slice(k + 1).trim();
    }
    return h;
}

const Modifiers = new Set([
    'public', 'private', 'protected', 'internal', 'static', 'readonly', 'sealed', 'abstract', 'virtual',
    'override', 'extern', 'unsafe', 'new', 'async', 'partial', 'ref', 'required', 'volatile', 'const',
    'fixed', 'where', 'this', 'base', 'params', 'in', 'out', 'unmanaged', 'delegate', 'event', 'implicit',
    'explicit', 'operator',
]);

// Generic arguments, nested up to three levels: `<T>`, `<A, B<C>>`.
const GenericArguments = (() => {
    let level = '<[^<>()]*>';
    for (let i = 0; i < 2; i++) {
        level = `<(?:[^<>()]|${level})*>`;
    }
    return level;
})();

const LoneEquals =/(?<![=!<>])=(?!=)/;

// A field or property initializer, or an expression body: a `{` in it opens an expression, not a member body.
function isInitializerHeader(header) {
    return LoneEquals.test(blankParens(stripAttributes(header)));
}

function isTypeHeader(header) {
    const beforeParen = blankParens(stripAttributes(header)).split('(')[0];
    return /\b(?:class|struct|interface|enum|record|namespace)\b/.test(beforeParen) ||
        /^\s*extension\s*(?:<|$)/.test(beforeParen);
}

// The name of the member that a declaration header introduces, or null.
function memberName(header) {
    const h = stripAttributes(header);
    const blanked = blankParens(h);
    const equals = blanked.search(LoneEquals);
    const prefix = equals < 0 ? blanked : blanked.slice(0, equals);
    const op = prefix.match(/\boperator\s*([^\s\w(][^\s\w(]*)\s*\(/);
    if (op) {
        return 'operator' + op[1];
    }
    const callLike = new RegExp(`([A-Za-z_]\\w*)\\s*(?:${GenericArguments})?\\s*\\(`, 'g');
    let m;
    while ((m = callLike.exec(prefix)) !== null) {
        if (!Modifiers.has(m[1])) {
            return m[1];
        }
    }
    const trimmed = prefix.trimEnd();
    if (/\]$/.test(trimmed) && /\bthis\s*\[/.test(trimmed)) {
        return 'this';
    }
    const last = trimmed.match(/([A-Za-z_]\w*)\s*(?:<[^<>]*>)?$/);
    return last && !Modifiers.has(last[1]) ? last[1] : null;
}

// Scans a C# source for its members: { members: [{ name, startLine, endLine }], error }.
// Types are entered; the body of a member (with its local functions and lambdas) is skipped as a whole.
function scanMembers(src) {
    const masked = maskSource(src);
    const n = masked.length;
    const lineStarts = [0];
    for (let i = 0; i < n; i++) {
        if (masked[i] === '\n') {
            lineStarts.push(i + 1);
        }
    }
    const lineAt = index => {
        let lo = 0;
        let hi = lineStarts.length - 1;
        while (lo < hi) {
            const mid = (lo + hi + 1) >> 1;
            if (lineStarts[mid] <= index) {
                lo = mid;
            } else {
                hi = mid - 1;
            }
        }
        return lo + 1;
    };
    const closeOf = open => {
        let depth = 0;
        for (let k = open; k < n; k++) {
            if (masked[k] === '{') {
                depth++;
            } else if (masked[k] === '}') {
                depth--;
                if (depth === 0) {
                    return k;
                }
            }
        }
        return -1;
    };
    const firstCode = (from, to) => {
        let k = from;
        while (k < to && /\s/.test(masked[k])) {
            k++;
        }
        return k;
    };

    const members = [];
    let typeDepth = 0;
    let headerStart = 0;
    let i = 0;
    while (i < n) {
        const c = masked[i];
        if (c === '{') {
            const header = masked.slice(headerStart, i);
            if (isInitializerHeader(header)) {
                const close = closeOf(i);
                if (close < 0) {
                    return { members, error: `unmatched '{' at line ${lineAt(i)}` };
                }
                i = close + 1;
            } else if (isTypeHeader(header)) {
                typeDepth++;
                i++;
                headerStart = i;
            } else {
                const close = closeOf(i);
                if (close < 0) {
                    return { members, error: `unmatched '{' at line ${lineAt(i)}` };
                }
                const name = memberName(header);
                if (name) {
                    members.push({ name, startLine: lineAt(firstCode(headerStart, i)), endLine: lineAt(close) });
                }
                i = close + 1;
                headerStart = i;
            }
        } else if (c === '}') {
            typeDepth--;
            if (typeDepth < 0) {
                return { members, error: `unmatched '}' at line ${lineAt(i)}` };
            }
            i++;
            headerStart = i;
        } else if (c === ';') {
            const header = masked.slice(headerStart, i);
            if (header.trim() && !/^\s*(?:using|namespace|extern|global)\b/.test(header)) {
                const name = memberName(header);
                if (name) {
                    members.push({ name, startLine: lineAt(firstCode(headerStart, i)), endLine: lineAt(i) });
                }
            }
            i++;
            headerStart = i;
        } else {
            i++;
        }
    }
    return typeDepth === 0 ? { members, error: null } : { members, error: 'unmatched "{" at end of file' };
}

// ---------------------------------------------------------------------------------------------
// Product files

function createProductIndex(repoRoot, srcRoot) {
    const files = listCsFiles(srcRoot);
    const linesCache = new Map();
    const membersCache = new Map();
    return {
        resolve(spec) {
            const normalized = spec.replace(/\\/g, '/');
            if (normalized.startsWith('src/')) {
                const full = path.join(repoRoot, normalized);
                return fs.existsSync(full) ? full : null;
            }
            const matches = files.filter(f => {
                const rel = path.relative(srcRoot, f).replace(/\\/g, '/');
                return rel === normalized || path.basename(f) === normalized || rel.endsWith('/' + normalized);
            });
            return matches.length === 1 ? matches[0] : null;
        },
        lines(full) {
            if (!linesCache.has(full)) {
                linesCache.set(full, readLines(full));
            }
            return linesCache.get(full);
        },
        // { byName: Map(name -> [{ startLine, endLine }]), error }
        members(full) {
            if (!membersCache.has(full)) {
                const scan = scanMembers(readText(full));
                const byName = new Map();
                for (const member of scan.members) {
                    if (!byName.has(member.name)) {
                        byName.set(member.name, []);
                    }
                    byName.get(member.name).push(member);
                }
                membersCache.set(full, { byName, error: scan.error });
            }
            return membersCache.get(full);
        },
    };
}

// ---------------------------------------------------------------------------------------------
// Parsing the citations of a test file

function maskBackticks(text) {
    return text.replace(/`[^`]*`/g, m => ' '.repeat(m.length));
}

// Consecutive `//` lines (not `///`) form one comment block.
function extractBlocks(lines) {
    const blocks = [];
    let current = [];
    for (let i = 0; i < lines.length; i++) {
        const trimmed = lines[i].trim();
        if (trimmed.startsWith('//') && !trimmed.startsWith('///')) {
            current.push({ lineNo: i + 1, text: trimmed });
        } else if (current.length > 0) {
            blocks.push(current);
            current = [];
        }
    }
    if (current.length > 0) {
        blocks.push(current);
    }
    return blocks;
}

// A member token: an identifier, or `operator` followed by its symbol (`operator==`).
const MemberToken = '(operator[^\\s\\w,;.`()]+|[A-Za-z_]\\w*)';
const FileMemberPattern = new RegExp('([A-Za-z0-9_./\\\\]+\\.cs):' + MemberToken, 'g');
const FileLinePattern = /([A-Za-z0-9_./\\]+\.cs):(\d+)(?:-(\d+))?/g;
const ColonMemberPattern = new RegExp('(?<=[\\s,;(/:]|^):' + MemberToken, 'g');
const ColonLinePattern = /(?<=[\s,;(/:]|^):(\d+)(?:-(\d+))?/g;
const LLinePattern = /\bL(\d+)(?:-(\d+))?\b/g;
const LineWordPattern = /\bline\s+(\d+)(?:-(\d+))?\b/g;

const ContinuationPattern = new RegExp(
    '^(\\s*\\/\\s*|\\s*\\([^)]*\\)\\s*,\\s*)(\\d+)(?:-(\\d+))?' +
    '(?!\\s*(?:words|bits|limbs|blocks|threads|iterations|ul|u\\b|L\\b))'
);

// A line-number citation of any form: found only to be rejected.
function parseLineNumbers(masked) {
    return [FileLinePattern, ColonLinePattern, LLinePattern, LineWordPattern]
        .flatMap(pattern => [...masked.matchAll(pattern)])
        .map(m => ({ index: m.index, length: m[0].length, lineNumber: m[0] }));
}

function parseMemberCitations(masked) {
    const withFile = [...masked.matchAll(FileMemberPattern)]
        .map(m => ({ index: m.index, length: m[0].length, fileSpec: m[1], member: m[2] }));
    const bare = [...masked.matchAll(ColonMemberPattern)]
        .map(m => ({ index: m.index, length: m[0].length, member: m[1] }));
    return [...withFile, ...bare];
}

// The citations of one comment line in order, each with its file; updates context.file.
function parseLineCitations(masked, context) {
    const members = parseMemberCitations(masked);
    const lineNumbers = parseLineNumbers(masked);
    const all = [...members, ...lineNumbers].sort((a, b) => a.index - b.index);
    const citations = [];
    let consumedTo = 0;
    for (const c of all) {
        if (c.index < consumedTo) {
            continue;
        }
        consumedTo = c.index + c.length;
        if (c.lineNumber !== undefined) {
            citations.push({ lineNumber: c.lineNumber, offset: c.index, endOffset: consumedTo });
            continue;
        }
        if (c.fileSpec) {
            context.file = c.fileSpec;
        }
        citations.push({
            fileSpec: context.file,
            member: c.member,
            offset: c.index,
            endOffset: consumedTo,
        });
        // `/ N` or `(...), N` right after a citation: a line number that was left behind.
        for (;;) {
            const cont = masked.slice(consumedTo).match(ContinuationPattern);
            if (!cont) {
                break;
            }
            citations.push({
                lineNumber: cont[0].trim(),
                offset: consumedTo + cont[1].length,
                endOffset: consumedTo + cont[0].length,
            });
            consumedTo += cont[0].length;
        }
    }
    return citations;
}

function hasCitation(masked) {
    return parseMemberCitations(masked).length > 0 || parseLineNumbers(masked).length > 0;
}

// The comment line plus the following lines of the block until a line with a citation or a new mutant item.
function collectClauseText(block, idx) {
    let text = block[idx].text;
    for (let look = idx + 1; look < block.length; look++) {
        const nextText = block[look].text;
        if (hasCitation(maskBackticks(nextText)) || /\/\/\s*(?:mutant|equivalent):/.test(nextText) ||
            /^\/\/\s*-\s/.test(nextText)) {
            break;
        }
        text += ' ' + nextText.replace(/^\/\/\s*/, '');
    }
    return text;
}

// Citations that share one trailing clause (`File.cs:Foo / :Bar`) form a group.
function groupCitations(citations, clauseText, testLine) {
    const groups = [];
    let gStart = 0;
    while (gStart < citations.length) {
        let gEnd = gStart;
        while (gEnd + 1 < citations.length) {
            const between = clauseText.slice(citations[gEnd].endOffset, citations[gEnd + 1].offset);
            const maskedBetween = maskBackticks(between);
            const separated = /`/.test(between) || /;/.test(maskedBetween) ||
                /\b(?:removed|replaced|mutated)\b/.test(maskedBetween);
            if (separated) {
                break;
            }
            gEnd++;
        }
        const clauseStart = citations[gEnd].endOffset;
        const clauseEnd = gEnd + 1 < citations.length ? citations[gEnd + 1].offset : clauseText.length;
        groups.push({
            testLine,
            clause: clauseText.slice(clauseStart, clauseEnd),
            targets: citations.slice(gStart, gEnd + 1),
        });
        gStart = gEnd + 1;
    }
    return groups;
}

function parseCitationsInFile(testFile) {
    const context = { file: null };
    const groups = [];
    for (const block of extractBlocks(readLines(testFile))) {
        for (let idx = 0; idx < block.length; idx++) {
            const { lineNo, text } = block[idx];
            const masked = maskBackticks(text);
            const bareFile = masked.match(/([A-Za-z0-9_./\\]+\.cs)\b/);
            if (bareFile && !/[A-Za-z0-9_./\\]+\.cs:[A-Za-z0-9_]/.test(masked)) {
                context.file = bareFile[1];
            }
            const citations = parseLineCitations(masked, context);
            if (citations.length > 0) {
                groups.push(...groupCitations(citations, collectClauseText(block, idx), lineNo));
            }
        }
    }
    return groups;
}

// ---------------------------------------------------------------------------------------------
// Matching quotes against the cited code

// The quotes of the original code: a quote after `->` or `mutated` is the mutated code and is skipped,
// unless another `->` follows it.
function extractOriginalQuotes(clause) {
    const quotes = [];
    const tokenScan = /->|\bmutated\b|`([^`]+)`/g;
    let inMutatedRhs = false;
    let m;
    while ((m = tokenScan.exec(clause)) !== null) {
        if (m[0] === '->' || m[0] === 'mutated') {
            inMutatedRhs = true;
        } else if (m[1] !== undefined) {
            const afterQuote = clause.slice(tokenScan.lastIndex);
            if (!inMutatedRhs || /^\s*->/.test(afterQuote)) {
                quotes.push({ text: m[1].trim() });
                inMutatedRhs = false;
            }
        }
    }
    return quotes;
}

function normalizeWs(s) {
    return s.replace(/\s+/g, ' ').trim();
}

// How many times the quote is in the haystack; `...` in the quote matches anything.
function countParts(haystack, parts) {
    let count = 0;
    let from = haystack.indexOf(parts[0]);
    while (from !== -1) {
        let pos = from + parts[0].length;
        let all = true;
        for (let i = 1; i < parts.length && all; i++) {
            const idx = haystack.indexOf(parts[i], pos);
            if (idx === -1) {
                all = false;
            } else {
                pos = idx + parts[i].length;
            }
        }
        if (all) {
            count++;
        }
        from = haystack.indexOf(parts[0], from + 1);
    }
    return count;
}

// A trailing `;` of the quote may be left out.
function countWildcard(haystack, quote) {
    const parts = quote.split('...').map(normalizeWs).filter(Boolean);
    if (parts.length === 0) {
        return 0;
    }
    const count = countParts(haystack, parts);
    const last = parts[parts.length - 1];
    if (count === 0 && last.endsWith(';')) {
        const shortened = [...parts.slice(0, -1), last.slice(0, -1).trim()].filter(Boolean);
        return shortened.length > 0 ? countParts(haystack, shortened) : 0;
    }
    return count;
}

// Removes receivers (`Type.Member` -> `Member`) and numeric casts from the code only.
function stripQualifiersAndCasts(s) {
    return normalizeWs(
        s
            .replace(/\(\s*(?:long|ulong|int|uint|short|ushort|byte|sbyte|double|float)\s*\)\s*/g, '')
            .replace(/\b(?:[A-Za-z_][A-Za-z0-9_]*\??\.)+([A-Za-z_][A-Za-z0-9_]*)/g, '$1')
    );
}

// { kind, count } with kind 'exact', 'qualifier', 'helper' or 'shift', or null when the quote is not in the
// code. `codes` are the whitespace-normalized texts of the ranges; the quote is counted across all of them.
function matchQuote(codes, quote, clause) {
    const exact = codes.reduce((sum, code) => sum + countWildcard(code, quote), 0);
    if (exact > 0) {
        return { kind: 'exact', count: exact };
    }
    const stripped = codes.reduce((sum, code) => sum + countWildcard(stripQualifiersAndCasts(code), quote), 0);
    if (stripped > 0) {
        return { kind: 'qualifier', count: stripped };
    }
    const helperHint = maskBackticks(clause).match(/\(([A-Za-z_][A-Za-z0-9_.]*)\s*\(/);
    if (helperHint && codes.some(code => new RegExp(`\\b${helperHint[1].split('.').pop()}\\s*[<(]`).test(code))) {
        return { kind: 'helper', count: 1 };
    }
    const shift = quote.match(/^(>>|<<)\s*([A-Za-z0-9_]+)$/);
    if (shift && codes.some(code => new RegExp(`\\bShift[A-Za-z0-9_]*\\s*\\(.*\\b${shift[2]}\\b`).test(code))) {
        return { kind: 'shift', count: 1 };
    }
    return null;
}

// ---------------------------------------------------------------------------------------------
// Checking

// Resolves a citation to its product file and the text of every range of the member, or returns { error }.
function resolveCitation(products, repoRoot, citation) {
    if (citation.lineNumber !== undefined) {
        return {
            error: `line number citation '${citation.lineNumber}' is not accepted; ` +
                'cite the enclosing member instead (File.cs:Member, then :Member)',
        };
    }
    if (!citation.fileSpec) {
        return { error: `citation :${citation.member} has no resolved file context` };
    }
    const full = products.resolve(citation.fileSpec);
    if (!full) {
        return { error: `cannot resolve product file '${citation.fileSpec}'` };
    }
    const prodRel = path.relative(repoRoot, full).replace(/\\/g, '/');
    const scan = products.members(full);
    if (scan.error) {
        return { error: `${prodRel}: cannot determine member ranges (${scan.error})` };
    }
    const ranges = scan.byName.get(citation.member);
    if (!ranges) {
        return { error: `${prodRel} has no member named '${citation.member}'` };
    }
    const lines = products.lines(full);
    const codes = ranges.map(r =>
        normalizeWs(lines.slice(r.startLine - 1, r.endLine).map(l => l.trim()).join(' ')));
    return { prodRel, member: citation.member, label: `${prodRel}:${citation.member}`, codes };
}

const ProseChecks = [
    [/\bThrowIfNull\b/, /ThrowIfNull/],
    [/\bArray\.Copy\b/, /Array\.Copy/],
    [/\bPadTo\b/, /PadTo/],
    [/\bWriteLimbs\b/, /WriteLimbs/],
    [/\bmemset\b/i, /ClearMemory|Memset|Clear\(/],
    [/\bthrow\s+removed\b/i, /\bthrow\b|ThrowIf/],
];

// Checks one quote against the ranges of one or several targets; records the outcome.
function checkQuote(result, where, targets, quote, clause) {
    const codes = targets.flatMap(t => t.codes);
    const labels = targets.map(t => t.label).join(' / ');
    const match = matchQuote(codes, quote.text, clause);
    const line = `${where} -> ${labels} \`${quote.text}\``;
    if (match === null) {
        result.failures.push(`${where}: ${labels} quote \`${quote.text}\` is gone from the member`);
    } else if (match.count > 1) {
        result.failures.push(`${where}: ${labels} quote \`${quote.text}\` is ambiguous ` +
            `(${match.count} occurrences in the member; lengthen it until it is unique)`);
    } else if (match.kind === 'exact') {
        result.exact.push(line);
    } else {
        result.fuzzy.push(`${line} (${match.kind})`);
    }
}

function checkGroup(result, products, repoRoot, relTest, group) {
    const where = `${relTest}:${group.testLine}`;
    const targets = [];
    let resolvedAll = true;
    for (const citation of group.targets) {
        result.citations++;
        const resolved = resolveCitation(products, repoRoot, citation);
        if (resolved.error) {
            result.failures.push(`${where}: ${resolved.error}`);
            resolvedAll = false;
        } else {
            targets.push(resolved);
        }
    }
    if (!resolvedAll) {
        return;
    }

    const quotes = extractOriginalQuotes(group.clause);
    if (quotes.length === 0) {
        const combined = targets.flatMap(t => t.codes).join(' ');
        for (const [trigger, expected] of ProseChecks) {
            if (trigger.test(group.clause) && !expected.test(combined)) {
                result.failures.push(`${where}: ${targets.map(t => t.label).join(' / ')} ` +
                    `prose '${trigger}' not matched in the member`);
            }
        }
        return;
    }

    result.quotedClauses++;
    // One quote over several members (`:Foo / :Bar`) must be in each of them, unless the
    // clause says they are representative (`and the like`).
    const eachTarget = targets.length > 1 && quotes.length === 1 && !/\band the like\b/i.test(group.clause);
    for (const quote of quotes) {
        if (eachTarget) {
            for (const target of targets) {
                checkQuote(result, where, [target], quote, group.clause);
            }
        } else {
            checkQuote(result, where, targets, quote, group.clause);
        }
    }
}

function report(result, verbose) {
    if (verbose) {
        result.exact.forEach(l => console.log(`OK ${l}`));
    }
    result.fuzzy.forEach(l => console.log(`FUZZY ${l}`));
    result.failures.forEach(f => console.error(f));
    const counts = `${result.citations} citations (${result.quotedClauses} quoted clauses; ` +
        `${result.exact.length} exact and ${result.fuzzy.length} FUZZY quote matches)`;
    if (result.failures.length > 0) {
        console.error(`\nFAILED: ${result.failures.length} mismatch(es) across ${counts}.`);
        return 1;
    }
    console.log(`OK: 0 mismatches across ${counts}.`);
    return 0;
}

// ---------------------------------------------------------------------------------------------
// Self-test of the member range scanner

const SelfTestSource = [
    'using System;',                                        // 1
    '#if DEBUG',                                            // 2
    'namespace Demo;',                                      // 3
    '',                                                     // 4
    'public static class Outer',                            // 5
    '{',                                                    // 6
    '    public static int Twice(int x) => x * 2;',         // 7   expression body
    '',                                                     // 8
    '    public static int Over(int a)',                    // 9   overload 1
    '    {',                                                // 10
    '        return a;',                                    // 11
    '    }',                                                // 12
    '',                                                     // 13
    '    public static int Over(int a, int b)',             // 14  overload 2
    '    {',                                                // 15
    '        return a + b;',                                // 16
    '    }',                                                // 17
    '',                                                     // 18
    '    public static int WithLocal(int n)',               // 19  method with a local function
    '    {',                                                // 20
    '        int Inner(int k)',                             // 21
    '        {',                                            // 22
    '            return k + 1;',                            // 23
    '        }',                                            // 24
    '',                                                     // 25
    '        return Inner(n);',                             // 26
    '    }',                                                // 27
    '',                                                     // 28
    '    public static string Braces()',                    // 29  braces in literals and comments
    '    {',                                                // 30
    '        // } not a brace',                             // 31
    '        var a = "}{";',                                // 32
    '        var b = @"a ""}"" {";',                        // 33
    '        var c = \'{\';',                               // 34
    '        var d = """ { """;',                           // 35
    '        return a + b + c + d + $"{a}";',               // 36
    '    }',                                                // 37
    '',                                                     // 38
    '    public static T Max<T>(T a, T b) where T : struct, IComparable<T>', // 39  generic method
    '    {',                                                // 40
    '        return a.CompareTo(b) > 0 ? a : b;',          // 41
    '    }',                                                // 42
    '',                                                     // 43
    '    public int Value',                                 // 44  property with get and set
    '    {',                                                // 45
    '        get { return field; }',                        // 46
    '        set { field = value; }',                       // 47
    '    }',                                                // 48
    '',                                                     // 49
    '    public int Auto { get; set; }',                    // 50  auto property
    '',                                                     // 51
    '    private static readonly int[] Table = { 1, 2 };',  // 52  field with a brace initializer
    '',                                                     // 53
    '    public static Func<int, int> Lam => x =>',         // 54  expression body with a lambda block
    '    {',                                                // 55
    '        return x;',                                    // 56
    '    };',                                               // 57
    '',                                                     // 58
    '    public readonly struct Nested',                    // 59  nested type
    '    {',                                                // 60
    '        public int Inner() => 1;',                     // 61
    '',                                                     // 62
    '        public int Over(int z)',                       // 63  same name as the overloads of Outer
    '        {',                                            // 64
    '            return z;',                                // 65
    '        }',                                            // 66
    '    }',                                                // 67
    '',                                                     // 68
    '    public static bool operator ==(Outer a, Outer b)', // 69  operator
    '    {',                                                // 70
    '        return true;',                                 // 71
    '    }',                                                // 72
    '',                                                     // 73
    '    extension<T>(Wrap<T> source)',                     // 74  extension block: its members, not the block
    '    {',                                                // 75
    '        public Wrap<Pair<T, T>> Pairs<U>(U u)',        // 76  generic return type before the name
    '        {',                                            // 77
    '            return default;',                          // 78
    '        }',                                            // 79
    '    }',                                                // 80
    '}',                                                    // 81
    '#endif',                                               // 82
].join('\n');

const SelfTestExpected = {
    Twice: [[7, 7]],
    Over: [[9, 12], [14, 17], [63, 66]],
    WithLocal: [[19, 27]],
    Braces: [[29, 37]],
    Max: [[39, 42]],
    Value: [[44, 48]],
    Auto: [[50, 50]],
    Table: [[52, 52]],
    Lam: [[54, 57]],
    Inner: [[61, 61]],
    'operator==': [[69, 72]],
    Pairs: [[76, 79]],
};

function runSelfTest() {
    const scan = scanMembers(SelfTestSource);
    const failures = [];
    if (scan.error) {
        failures.push(`scan error: ${scan.error}`);
    }
    const actual = {};
    for (const member of scan.members) {
        (actual[member.name] = actual[member.name] || []).push([member.startLine, member.endLine]);
    }
    const names = new Set([...Object.keys(SelfTestExpected), ...Object.keys(actual)]);
    for (const name of [...names].sort()) {
        const want = JSON.stringify(SelfTestExpected[name] || null);
        const got = JSON.stringify(actual[name] || null);
        if (want !== got) {
            failures.push(`member '${name}': expected ${want}, got ${got}`);
        }
    }
    if (failures.length > 0) {
        failures.forEach(f => console.error(f));
        console.error(`\nSELF-TEST FAILED: ${failures.length} mismatch(es).`);
        return 1;
    }
    console.log(`SELF-TEST OK: ${Object.keys(SelfTestExpected).length} member names, ${scan.members.length} ranges.`);
    return 0;
}

function main() {
    const { repoRoot, verbose, selfTest } = parseArgs(process.argv.slice(2));
    if (selfTest) {
        process.exit(runSelfTest());
    }
    const srcRoot = path.join(repoRoot, 'src', 'Stdlib', 'Kassyi.GSharp.Stdlib.GpuMath');
    const testRoot = path.join(repoRoot, 'tests', 'Stdlib', 'Kassyi.GSharp.Stdlib.GpuMath.Tests');
    if (!fs.existsSync(srcRoot) || !fs.existsSync(testRoot)) {
        console.error(`Error: expected GpuMath source and test directories under '${repoRoot}'.`);
        process.exit(2);
    }

    const products = createProductIndex(repoRoot, srcRoot);
    const result = { citations: 0, quotedClauses: 0, exact: [], fuzzy: [], failures: [] };
    for (const testFile of listCsFiles(testRoot).sort()) {
        const relTest = path.relative(repoRoot, testFile).replace(/\\/g, '/');
        for (const group of parseCitationsInFile(testFile)) {
            checkGroup(result, products, repoRoot, relTest, group);
        }
    }
    process.exit(report(result, verbose));
}

if (require.main === module) {
    main();
}

module.exports = {
    scanMembers, createProductIndex, countWildcard, normalizeWs, listCsFiles, parseCitationsInFile,
    extractOriginalQuotes, resolveCitation, matchQuote,
};
