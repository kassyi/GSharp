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
//   node scripts/agent/check-generated-identical.js --base <checkout> --head <checkout> [--under <dir>] [--show <n>] [--build-start <time>]
//   node scripts/agent/check-generated-identical.js --self-test
//
// Options:
//   --base <dir>   The checkout of the base (for example origin/main)
//   --head <dir>   The checkout of the change
//   --under <dir>  Compare only below this directory, relative to each checkout (default: the whole checkout)
//   --show <n>     Print at most n differences (default 20)
//   --build-start <time>  A file present in only one checkout and last written before this time (an ISO date, or
//                  milliseconds since the epoch) is a leftover of an older build: it is listed as "stale" and not
//                  counted as a difference. Without it such files stay differences.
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

function parseArgs(argv) {
    const options = { base: null, head: null, under: '.', show: 20, buildStart: null };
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
        } else if (arg === '--build-start') {
            const text = value();
            options.buildStart = /^\d+$/.test(text) ? Number(text) : Date.parse(text);
            if (!Number.isFinite(options.buildStart)) {
                fail('--build-start needs an ISO date or milliseconds since the epoch');
            }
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

// A pattern matching a checkout root in any separator style: / , \ and the JSON-escaped \\ .
function rootPattern(root) {
    const parts = root.split(/[\\/]+/).filter(part => part.length > 0).map(part => part.replace(/[.*+?^${}()|[\]\\]/g, '\\$&'));
    const lead = /^[\\/]/.test(root) ? '(?:\\\\\\\\|\\\\|/)' : '';
    return new RegExp(lead + parts.join('(?:\\\\\\\\|\\\\|/)') + '(?![A-Za-z0-9_.-])', 'gi');
}

// Normalizes the text of a generated file: checkout roots to <repo> (the longer root first, since a worktree can sit
// inside the other checkout), then, when maskHash is set, the symbol hash to <hash>.
function normalize(text, roots, maskHash) {
    let result = text;
    for (const pattern of roots) {
        result = result.replace(pattern, '<repo>');
    }
    if (maskHash) {
        result = result
            .replace(/^(\/\/ gsharp-symbols: )[0-9a-fA-F]+/m, '$1<hash>')
            .replace(/("(?:gsharp_symbols|symbols)"\s*:\s*")[0-9a-fA-F]+(")/g, '$1<hash>$2');
    }
    return result;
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
    const roots = [options.base, options.head]
        .sort((a, b) => b.length - a.length)
        .map(rootPattern);
    const single = (kind, relative, file) => {
        const old = options.buildStart !== null && fs.statSync(file).mtimeMs < options.buildStart;
        (old ? result.stale : result.differences).push(`only in ${kind}${old ? ' (older than the build)' : ''}: ${relative}`);
    };
    for (const [relative, baseFile] of base) {
        const headFile = head.get(relative);
        if (headFile === undefined) {
            single('base', relative, baseFile);
            continue;
        }
        const a = fs.readFileSync(baseFile, 'utf8');
        const b = fs.readFileSync(headFile, 'utf8');
        const na = normalize(a, roots, true);
        const nb = normalize(b, roots, true);
        if (na !== nb) {
            result.differences.push(`differs: ${relative} (first difference on line ${firstDifferentLineOfText(na, nb)})`);
        } else if (normalize(a, roots, false) !== normalize(b, roots, false)) {
            result.hashOnly.push(`hash-only: ${relative}`);
        }
    }
    for (const [relative, headFile] of head) {
        if (!base.has(relative)) {
            single('head', relative, headFile);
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
        const write = (checkout, relative, text) => {
            const file = path.join(work, checkout, 'obj', relative);
            fs.mkdirSync(path.dirname(file), { recursive: true });
            fs.writeFileSync(file, text);
            return file;
        };
        const run = (extra = {}) => compare({ base: path.join(work, 'a'), head: path.join(work, 'b'), under: '.', show: 20, buildStart: null, ...extra });
        const fwd = checkout => path.join(work, checkout).split(path.sep).join('/');
        const esc = checkout => path.join(work, checkout).replace(/\\/g, '\\\\');
        const cpp = (checkout, hash, body) => `// gsharp-symbols: ${hash}\nconst char* p = "${fwd(checkout)}/T.cs";\nconst char* q = "${esc(checkout)}\\\\T.cs";\n${body}\n`;
        const sym = (checkout, hash) => `{"gsharp_symbols":"${hash}"}\n{"cs":"${esc(checkout)}","symbols":"${hash}"}\n`;
        write('a', 'x.g.cpp', cpp('a', '1111111111111111', 'int f;'));
        write('b', 'x.g.cpp', cpp('b', '2222222222222222', 'int f;'));
        write('a', 'x.g.cpp.gsym.json', sym('a', '1111111111111111'));
        write('b', 'x.g.cpp.gsym.json', sym('b', '2222222222222222'));
        let r = run();
        check('paths and hashes differ only: identical', r.differences.length === 0 && r.hashOnly.length === 2);
        write('b', 'x.g.cpp', cpp('b', '2222222222222222', 'int g;'));
        r = run();
        check('a real difference next to the paths is reported', r.differences.length === 1 && /x\.g\.cpp/.test(r.differences[0]));
        write('b', 'x.g.cpp', cpp('b', '2222222222222222', 'int f;'));
        write('b', 'x.g.cpp.gsym.json', sym('b', '2222222222222222').replace('"cs":"', '"cs":"other'));
        r = run();
        check('a real difference in the symbol file is reported', r.differences.length === 1);
        write('b', 'x.g.cpp.gsym.json', sym('b', '2222222222222222'));
        const old = write('a', 'old.g.cpp', 'int old;\n');
        fs.utimesSync(old, new Date('2020-01-01'), new Date('2020-01-01'));
        r = run();
        check('one-sided file stays a difference without --build-start', r.differences.length === 1 && r.stale.length === 0);
        r = run({ buildStart: Date.now() - 60000 });
        check('old one-sided file is stale with --build-start', r.differences.length === 0 && r.stale.length === 1);
        write('b', 'new.g.cpp', 'int fresh;\n');
        r = run({ buildStart: Date.now() - 60000 });
        check('new one-sided file is still a difference', r.differences.length === 1 && /new\.g\.cpp/.test(r.differences[0]));
    } finally {
        fs.rmSync(work, { recursive: true, force: true });
    }
    console.log(ok ? 'self-test OK' : 'self-test FAILED');
    return ok;
}

main();
