#!/usr/bin/env node
'use strict';

// Compares the generated output of two builds byte for byte, to show that a change (a refactoring, a cleanup, a
// change of tests or docs only) leaves every generated file as it was.
//
// Both checkouts must be built the same way first (same projects, same configuration, same OS), for example:
//   git worktree add --detach tmp/worktree/base origin/main
//   dotnet build tests/Compiler/Kassyi.GSharp.Tests.Cpu -nodeReuse:false   (in both checkouts)
//
// Before comparing, the text of each file is normalized: the absolute path of each checkout (with / or \\, also
// JSON-escaped as \\\\) becomes <repo>, because [CallerFilePath] values embedded in the output differ between two
// checkouts. The symbol hash (the `// gsharp-symbols: <hash>` first line, and "symbols" / "gsharp_symbols" values in
// *.gsym.json) is derived from those paths, so it is masked as <hash>. A file that differs only in that hash is not a
// difference; it is counted and shown as "hash-only". Any other difference still fails.
//
// Compared: the AOT sources (*.g.cu, *.g.cpp, *.g.hpp, *.g.h), the symbol files (*.gsym.json) and the generated C#
// (*.g.cs) under every obj/ directory of the two checkouts (bin/, tmp/, .git/, node_modules/ and TestResults/ are not
// searched). A file present in only one checkout counts as a difference. GSharpSharedTypeKeyedSites.g.cs is skipped:
// its keys hash the absolute source path, so it always differs between two checkouts.
//
// Usage:
//   node scripts/agent/check-generated-identical.js --base <checkout> --head <checkout> [--under <dir>] [--show <n>]
//       [--base-build-start <time>] [--head-build-start <time>]
//   node scripts/agent/check-generated-identical.js --self-test
//
// Options:
//   --base <dir>   The checkout of the base (for example origin/main)
//   --head <dir>   The checkout of the change
//   --under <dir>  Compare only below this directory, relative to each checkout (default: the whole checkout)
//   --show <n>     Print at most n differences (default 20)
//   --base-build-start <time>, --head-build-start <time>
//                  When the build of that checkout started (an ISO date, or milliseconds since the epoch). A file
//                  present in that checkout only and last written before its own build started is a leftover of an
//                  older build: it is listed as "stale" and not counted as a difference. Give the time of a full
//                  rebuild: a build that leaves unchanged output unwritten makes current files look stale. Without
//                  the option such files stay differences.
//   --self-test    Run the built-in checks and exit
//   --help         Show this help
// Relative checkout paths resolve against the repository root.
// Exit code: 0 when the outputs are identical, 1 on a difference or when a checkout has no generated files,
// 2 on a wrong command line.

const fs = require('fs');
const path = require('path');
const os = require('os');

const repoRoot = path.resolve(__dirname, '..', '..');
const generatedPatterns = [/\.g\.cu$/, /\.g\.cpp$/, /\.g\.hpp$/, /\.g\.h$/, /\.gsym\.json$/, /\.g\.cs$/];
const skippedFiles = new Set(['GSharpSharedTypeKeyedSites.g.cs']);
const skippedDirs = new Set(['.git', 'node_modules', 'TestResults', 'tmp', 'bin']);

function usage() {
    const lines = fs.readFileSync(__filename, 'utf8').split(/\r?\n/);
    const start = lines.findIndex(line => line.startsWith('// Usage:'));
    const end = lines.findIndex((line, index) => index > start && !line.startsWith('//'));
    return lines.slice(start, end).map(line => line.replace(/^\/\/ ?/, '')).join('\n');
}

function fail(message) {
    console.error(`check-generated-identical: ${message}\n\n${usage()}`);
    process.exit(2);
}

// An ISO date or milliseconds since the epoch. A number below 1e11 is refused: it is seconds (`date +%s`), not
// milliseconds, and would mean a day in 1970.
function parseTime(option, text) {
    const time = /^\d+$/.test(text) ? Number(text) : Date.parse(text);
    if (!Number.isFinite(time) || (/^\d+$/.test(text) && time < 1e11)) {
        fail(`${option} needs an ISO date or milliseconds since the epoch`);
    }
    return time;
}

function parseArgs(argv) {
    const options = { base: null, head: null, under: '.', show: 20, baseBuildStart: null, headBuildStart: null };
    for (let i = 0; i < argv.length; i++) {
        const arg = argv[i];
        const value = () => {
            if (i + 1 >= argv.length) {
                fail(`${arg} needs a value`);
            }
            return argv[++i];
        };
        if (arg === '--help' || arg === '-h') {
            console.log(usage());
            process.exit(0);
        } else if (arg === '--self-test') {
            process.exit(selfTest() ? 0 : 1);
        } else if (arg === '--base-build-start') {
            options.baseBuildStart = parseTime(arg, value());
        } else if (arg === '--head-build-start') {
            options.headBuildStart = parseTime(arg, value());
        } else if (arg === '--base') {
            options.base = path.resolve(repoRoot, value());
        } else if (arg === '--head') {
            options.head = path.resolve(repoRoot, value());
        } else if (arg === '--under') {
            options.under = value();
        } else if (arg === '--show') {
            options.show = Number(value());
            if (!Number.isInteger(options.show) || options.show < 0) {
                fail('--show needs a non-negative integer');
            }
        } else {
            fail(`unknown argument ${arg}`);
        }
    }
    if (!options.base || !options.head) {
        fail('--base and --head are required');
    }
    for (const dir of [options.base, options.head]) {
        if (!fs.existsSync(dir) || !fs.statSync(dir).isDirectory()) {
            fail(`${dir} is not a directory`);
        }
    }
    return options;
}

// The generated files below <root>/<under> that sit inside an obj/ directory, keyed by their path relative to root.
function collectGenerated(root, under) {
    const files = new Map();
    const walk = (dir, insideObj) => {
        for (const entry of fs.readdirSync(dir, { withFileTypes: true })) {
            const full = path.join(dir, entry.name);
            if (entry.isDirectory()) {
                if (!skippedDirs.has(entry.name)) {
                    walk(full, insideObj || entry.name === 'obj');
                }
            } else if (insideObj && !skippedFiles.has(entry.name) && generatedPatterns.some(p => p.test(entry.name))) {
                files.set(path.relative(root, full).split(path.sep).join('/'), full);
            }
        }
    };
    const start = path.join(root, under);
    if (fs.existsSync(start)) {
        walk(start, false);
    }
    return files;
}

// A pattern matching a checkout root in any separator style: / and any run of \ (escaped once, twice or more).
function rootPattern(root) {
    const separator = '(?:\\\\+|/)';
    const parts = root.split(/[\\/]+/).filter(part => part.length > 0).map(part => part.replace(/[.*+?^${}()|[\]\\]/g, '\\$&'));
    const lead = /^[\\/]/.test(root) ? separator : '';
    // The root ends where a separator, a quote, white space or the text follows; /work/base+assets is another folder.
    return new RegExp(lead + parts.join(separator) + '(?=[\\\\/"\'`\\s]|$)', 'gi');
}

// The root patterns of both checkouts, each as given and as its real path, the longer first (a worktree can sit
// inside the other checkout, and its root must be replaced before the outer one takes its prefix).
function rootPatterns(...checkouts) {
    const spellings = new Set();
    for (const checkout of checkouts) {
        spellings.add(checkout);
        spellings.add(fs.realpathSync.native(checkout));
    }
    return [...spellings].sort((a, b) => b.length - a.length).map(rootPattern);
}

const headerHash = /^(﻿?\/\/ gsharp-symbols: )([0-9a-fA-F]+)/;
const symbolHashes = /("(?:gsharp_symbols|symbols)"\s*:\s*")([0-9a-fA-F]+)(")/g;

// The file whose hash a generated file must agree with: <name> for <name>.gsym.json, <name>.gsym.json for <name>.
function companion(relative) {
    return relative.endsWith('.gsym.json') ? relative.slice(0, -'.gsym.json'.length) : relative + '.gsym.json';
}

// Normalizes the text of a generated file: checkout roots to <repo>, then the symbol hash to <hash> as mask says:
// 'source' masks the first-line header, 'symbols' the hash fields of a symbol file, null nothing.
function normalize(text, roots, mask) {
    let result = text;
    for (const pattern of roots) {
        result = result.replace(pattern, '<repo>');
    }
    if (mask === 'source') {
        result = result.replace(headerHash, '$1<hash>');
    } else if (mask === 'symbols') {
        result = result.replace(symbolHashes, '$1<hash>$3');
    }
    return result;
}

// The text of a file, or null when it is not valid UTF-8 (a lossy decode would make two different bytes equal).
function readText(file) {
    try {
        return new TextDecoder('utf-8', { fatal: true }).decode(fs.readFileSync(file));
    } catch (error) {
        if (error instanceof TypeError) {
            return null;
        }
        throw error;
    }
}

// Masking the hash hides it from the comparison, so each checkout must show that its hashes agree: every hash in a
// symbol file equals the first-line hash of the source file it belongs to (<name>.gsym.json next to <name>).
function hashMismatches(kind, files) {
    const mismatches = [];
    for (const [relative, file] of files) {
        const source = relative.endsWith('.gsym.json') ? files.get(relative.slice(0, -'.gsym.json'.length)) : undefined;
        if (source === undefined) {
            continue;
        }
        const header = headerHash.exec(readText(source) ?? '');
        const symbols = [...(readText(file) ?? '').matchAll(symbolHashes)].map(match => match[2]);
        if (header === null || symbols.length === 0 || symbols.some(hash => hash.toLowerCase() !== header[2].toLowerCase())) {
            mismatches.push(`hash mismatch in ${kind}: ${relative} does not carry the hash of its source file`);
        }
    }
    return mismatches;
}

function firstDifferentLineOfText(a, b) {
    const x = a.split('\n');
    const y = b.split('\n');
    const length = Math.min(x.length, y.length);
    for (let i = 0; i < length; i++) {
        if (x[i] !== y[i]) {
            return i + 1;
        }
    }
    return length + 1;
}

// Compares two checkouts; returns { differences, hashOnly, stale, baseCount, headCount }.
function compare(options) {
    const base = collectGenerated(options.base, options.under);
    const head = collectGenerated(options.head, options.under);
    const result = { differences: [], hashOnly: [], stale: [], baseCount: base.size, headCount: head.size };
    if (base.size === 0 || head.size === 0) {
        return result;
    }
    const roots = rootPatterns(options.base, options.head);
    const single = (kind, relative, file, buildStart) => {
        const old = buildStart !== null && fs.statSync(file).mtimeMs < buildStart;
        (old ? result.stale : result.differences).push(`only in ${kind}${old ? ' (older than its build)' : ''}: ${relative}`);
    };
    result.differences.push(...hashMismatches('base', base), ...hashMismatches('head', head));
    for (const [relative, baseFile] of base) {
        const headFile = head.get(relative);
        if (headFile === undefined) {
            single('base', relative, baseFile, options.baseBuildStart);
            continue;
        }
        if (fs.readFileSync(baseFile).equals(fs.readFileSync(headFile))) {
            continue;
        }
        const a = readText(baseFile);
        const b = readText(headFile);
        if (a === null || b === null) {
            result.differences.push(`differs: ${relative} (not valid UTF-8, compared byte for byte)`);
            continue;
        }
        // The hash is masked only when hashMismatches checked it on both sides: the source and its symbol file are in
        // both checkouts. An orphan file keeps its hash, so a changed hash stays a difference.
        const checked = base.has(companion(relative)) && head.has(companion(relative));
        const mask = !checked ? null : relative.endsWith('.gsym.json') ? 'symbols' : 'source';
        const na = normalize(a, roots, mask);
        const nb = normalize(b, roots, mask);
        if (na !== nb) {
            result.differences.push(`differs: ${relative} (first difference on line ${firstDifferentLineOfText(na, nb)})`);
        } else if (normalize(a, roots, null) !== normalize(b, roots, null)) {
            result.hashOnly.push(`hash-only: ${relative}`);
        }
    }
    for (const [relative, headFile] of head) {
        if (!base.has(relative)) {
            single('head', relative, headFile, options.headBuildStart);
        }
    }
    return result;
}

function main() {
    const options = parseArgs(process.argv.slice(2));
    const result = compare(options);
    if (result.baseCount === 0 || result.headCount === 0) {
        console.log(`FAILED: no generated files found (base ${result.baseCount}, head ${result.headCount}); build both checkouts first`);
        process.exit(1);
    }
    const differences = result.differences;
    differences.slice(0, options.show).forEach(d => console.log(`FAIL ${d}`));
    if (differences.length > options.show) {
        console.log(`... ${differences.length - options.show} more`);
    }
    result.stale.slice(0, options.show).forEach(d => console.log(`stale ${d}`));
    result.hashOnly.slice(0, options.show).forEach(d => console.log(`note ${d}`));
    const verdict = differences.length === 0 ? 'OK' : 'FAILED';
    console.log(`${verdict}: ${differences.length} difference(s), ${result.hashOnly.length} hash-only (paths and symbol hash normalized), ${result.stale.length} stale; compared ${result.baseCount} base and ${result.headCount} head file(s)`);
    process.exit(differences.length === 0 ? 0 : 1);
}

function selfTest() {
    const work = fs.mkdtempSync(path.join(os.tmpdir(), 'check-generated-identical-selftest-'));
    let ok = true;
    const check = (name, condition) => {
        console.log(`${condition ? 'ok  ' : 'FAIL'} ${name}`);
        ok = ok && condition;
    };
    try {
        // The base is a worktree inside the head checkout, as tmp/worktree/<name> is; the head walk skips tmp/.
        const head = path.join(work, 'repo');
        const base = path.join(head, 'tmp', 'worktree', 'repo2');
        const write = (checkout, relative, content) => {
            const file = path.join(checkout, 'obj', relative);
            fs.mkdirSync(path.dirname(file), { recursive: true });
            fs.writeFileSync(file, content);
            return file;
        };
        const run = (extra = {}) => compare({ base, head, under: '.', show: 20, baseBuildStart: null, headBuildStart: null, ...extra });
        const fwd = checkout => checkout.split(path.sep).join('/');
        const back = (checkout, run) => checkout.split(/[\\/]/).join('\\'.repeat(run));
        const cpp = (checkout, hash, body) =>
            `﻿// gsharp-symbols: ${hash}\nconst char* p = "${fwd(checkout)}/T.cs";\nconst char* q = "${back(checkout, 2)}\\\\T.cs";\n` +
            `const char* r = "${back(checkout, 4)}";\n${body}\n`;
        const sym = (checkout, hash) => `{"gsharp_symbols":"${hash}"}\n{"cs":"${back(checkout, 2)}","symbols":"${hash}"}\n`;
        const reset = () => {
            write(base, 'x.g.cpp', cpp(base, '1111111111111111', 'int f;'));
            write(head, 'x.g.cpp', cpp(head, '2222222222222222', 'int f;'));
            write(base, 'x.g.cpp.gsym.json', sym(base, '1111111111111111'));
            write(head, 'x.g.cpp.gsym.json', sym(head, '2222222222222222'));
        };
        reset();
        let r = run();
        check('paths (/, \\\\, \\\\\\\\, nested worktree, BOM) and hashes differ only: identical', r.differences.length === 0 && r.hashOnly.length === 2);
        write(head, 'x.g.cpp', cpp(head, '2222222222222222', 'int g;'));
        r = run();
        check('a real difference next to the paths is reported', r.differences.length === 1 && /x\.g\.cpp/.test(r.differences[0]));
        reset();
        write(head, 'x.g.cpp.gsym.json', sym(head, '2222222222222222').replace('"cs":"', '"cs":"other'));
        r = run();
        check('a real difference in the symbol file is reported', r.differences.length === 1);
        reset();
        write(head, 'x.g.cpp.gsym.json', sym(head, '3333333333333333'));
        r = run();
        check('a symbol file whose hash is not its source file hash is reported', r.differences.length === 1 && /hash mismatch in head/.test(r.differences[0]));
        reset();
        write(base, 'bytes.g.h', Buffer.from([0x61, 0xff, 0x0a]));
        write(head, 'bytes.g.h', Buffer.from([0x61, 0xfe, 0x0a]));
        r = run();
        check('two different invalid UTF-8 bytes are a difference', r.differences.length === 1 && /bytes\.g\.h/.test(r.differences[0]));
        fs.rmSync(path.join(base, 'obj', 'bytes.g.h'));
        fs.rmSync(path.join(head, 'obj', 'bytes.g.h'));
        const old = write(base, 'old.g.cpp', 'int old;\n');
        fs.utimesSync(old, new Date('2020-01-01'), new Date('2020-01-01'));
        r = run();
        check('one-sided file stays a difference without a build start', r.differences.length === 1 && r.stale.length === 0);
        r = run({ baseBuildStart: Date.now() - 60000 });
        check('old one-sided file is stale with its own build start', r.differences.length === 0 && r.stale.length === 1);
        r = run({ headBuildStart: Date.now() - 60000 });
        check('the head build start does not make a base file stale', r.differences.length === 1 && r.stale.length === 0);
        fs.rmSync(old);
        write(base, 'current.g.cpp', 'int current;\n');
        r = run({ baseBuildStart: Date.now() - 60000, headBuildStart: Date.now() + 60000 });
        check('a base file written by the base build stays a difference when the head built later', r.differences.length === 1 && /current\.g\.cpp/.test(r.differences[0]));
        fs.rmSync(path.join(base, 'obj', 'current.g.cpp'));
        write(head, 'new.g.cpp', 'int fresh;\n');
        r = run({ baseBuildStart: Date.now() - 60000, headBuildStart: Date.now() - 60000 });
        check('a new one-sided file is still a difference', r.differences.length === 1 && /new\.g\.cpp/.test(r.differences[0]));
        fs.rmSync(path.join(head, 'obj', 'new.g.cpp'));
        write(base, 'sibling.g.cs', `const string P = "${fwd(base)}+assets/T.cs";\n`);
        write(head, 'sibling.g.cs', `const string P = "${fwd(head)}+assets/T.cs";\n`);
        r = run();
        check('a folder next to the checkout root is not the root', r.differences.length === 1 && /sibling\.g\.cs/.test(r.differences[0]));
        fs.rmSync(path.join(base, 'obj', 'sibling.g.cs'));
        fs.rmSync(path.join(head, 'obj', 'sibling.g.cs'));
        write(base, 'x.g.cpp', cpp(base, '1111111111111111', '// {"symbols":"1111111111111111"}'));
        write(head, 'x.g.cpp', cpp(head, '2222222222222222', '// {"symbols":"2222222222222222"}'));
        r = run();
        check('a symbols field outside a symbol file is compared', r.differences.length === 1 && /x\.g\.cpp/.test(r.differences[0]));
        reset();
        write(base, 'orphan.g.cpp.gsym.json', sym(base, '1111111111111111'));
        write(head, 'orphan.g.cpp.gsym.json', sym(head, '2222222222222222'));
        r = run();
        check('a symbol file without its source keeps its hash', r.differences.length === 1 && /orphan/.test(r.differences[0]));
    } finally {
        fs.rmSync(work, { recursive: true, force: true });
    }
    console.log(ok ? 'self-test OK' : 'self-test FAILED');
    return ok;
}

main();
