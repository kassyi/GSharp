#!/usr/bin/env node
// Renames G# (GSharp) to Curius in a checkout of the GSharp repository, or in a branch made before the rename (#2797). Node built-ins and git only.
//
// Usage (run from anywhere; the script never commits, pushes or touches GitHub):
//   node rename-to-curius.mjs --repo <checkout>                 dry run: what would change, nothing written
//   node rename-to-curius.mjs --repo <checkout> --apply         git mv the paths, then rewrite file contents
//   node rename-to-curius.mjs --repo <checkout> --check         list the old names that are still left
//   node rename-to-curius.mjs --repo <checkout> --accept-received
//                                                                list (with --apply: move) every *.received.* under
//                                                                tests/ over its *.verified.*
// Options:
//   --henicos curius|keep      Henicos: move to Kassyi.Curius.* (default) or keep. With curius:
//                                Henicos.Benchmarks -> Kassyi.Curius.Benchmarks (also .Tests, __ and _x00002e spellings)
//                                Henicos.Cli        -> Kassyi.Curius.<demo-app>
//                                Henicos.slnx       -> Curius.slnx, any other Henicos/henicos/HENICOS -> Curius/curius/CURIUS
//                                "G# (Henicos)", "Henicos / G#" and the like -> "Curius"
//   --demo-app <Name>          last part of the new name of Henicos.Cli (default DemoApp)
//   --diag-prefix keep|<P>     user-facing diagnostics, GSH everywhere (GSH0001, GSH-01, GSH_01_, "GSH" in
//                              StartsWith/regex, Gsh0003 in test names, gsh0080 locals): <P> (default CURI) or keep
//   --test-diag-prefix keep|<P> developer diagnostics that never ship (default CDEV) or keep:
//                                HNT#### -> <P>#### with the same number (hint analyzers for the repo's own code)
//   --gsht keep|<P>+<N>        GSHT0001 (test snapshot generator): default <test-diag-prefix>+11, GSHT0001 -> CDEV0012
//   --build-diag keep|<P>+<N>  GS0001-GS0006 (MSBuild task / spill diagnostics, "gsharp:suppress GS0001"):
//                              GS#### -> <P>(<N>+####). Default <diag-prefix>+5000: GS0001 -> CURI5001, so the build
//                              IDs stay out of the analyzer IDs (CURI0001 is already ObjectCreationNotSupported).
//   --gcnr keep|<P>+<N>        GCNR0001/0002 (test-only consistency checks): default <test-diag-prefix>+12,
//                              GCNR0001 -> CDEV0013, GCNR0002 -> CDEV0014 (right after the HNT numbers and GSHT)
//   --artifact-ext rename|keep .gfatbin -> .cfatbin and .gsym.json -> .csym.json, also gfatbin/gsym inside names
//   --allow-ignored            go on although gitignored files sit in folders that will be renamed (see below)
//   The script stops when --repo is a folder inside a checkout and not its root.
//   Before anything is moved the script stops when: the working tree has changes;
//   a new ID would exceed 9999 or two old IDs would get the same new ID; a new prefix is already used next to old IDs;
//   two paths would get the same new name (untracked files that a renamed folder carries along included) or a new
//   path already exists (on a file system that ignores case, also when only the case differs); a tracked file is marked
//   assume-unchanged or skip-worktree (git status would hide its edits), or the checkout is sparse; a file to rewrite
//   cannot be written or has more than one hard link;
//   --log is a symlink, not a file, inside the checkout or in a missing folder; or
//   gitignored files (build output, DocTest/Program.cs, StackLinqEmbedded) sit in folders that git mv would rename.
//   New prefixes have 3-4 capital letters, must not contain GSH or HNT, and must not read as an old name (GSYM while
//   artifacts are renamed, a prefix ending in GS). Symlinks are never read, written or followed.
//   Lines marked "curius-rename: keep" are left as they are.
//   Binary and non-UTF-8 files are never rewritten. One that holds an old name is listed, and --check fails on it.
//   "[A-Z]{3}" in ID-shape regexes becomes "[A-Z]{3,4}" when a prefix has 4 letters. DiagnosticGenerator.IsValidId
//   (7 characters fixed) is not rewritten: change it by hand (see the rename pull request, #2797).
//   A dry run writes nothing, not even the log.
//   --emit rename|keep         __gsharp_ / __GSHARP_ emitted names: rename (default) or keep
//   --env rename|keep          GSHARP_* env vars and preprocessor symbols: rename (default) or keep
//   --no-baselines             leave *.verified.* / *.expected.* contents alone (regenerate them instead)
//   --log <file>               write the moved paths and the rewritten files there (default: <checkout>/../curius-rename.log)
//
// Fixed decisions (as in the rename pull request, #2797):
//   GSharp/Gsharp -> Curius, gsharp -> curius, GSHARP -> CURIUS, G# -> Curius (same length as GSharp: 6 letters).
//   assets/branding/: paths are renamed, contents are not touched (artwork is redesigned by hand).
//   "G#35;" (Mermaid spelling of G#) is left for a manual edit and reported.
'use strict';

import { execFileSync } from 'node:child_process';
import fs from 'node:fs';
import path from 'node:path';

// ---------- options ----------
const args = process.argv.slice(2);
const opt = { repo: null, apply: false, check: false, accept: false, henicos: 'curius', demo: 'DemoApp',
    diag: 'CURI', hnt: 'CDEV', gs: null, gsht: null, gcnr: null, artifacts: 'rename', allowIgnored: false,
    emit: 'rename', env: 'rename', baselines: true, log: null };
for (let i = 0; i < args.length; i++) {
    const a = args[i];
    const v = () => { if (i + 1 >= args.length) die(`${a} needs a value`); return args[++i]; };
    switch (a) {
        case '--repo': opt.repo = path.resolve(v()); break;
        case '--apply': opt.apply = true; break;
        case '--check': opt.check = true; break;
        case '--accept-received': opt.accept = true; break;
        case '--henicos': opt.henicos = v(); break;
        case '--demo-app': opt.demo = v(); break;
        case '--diag-prefix': opt.diag = v(); break;
        case '--test-diag-prefix': opt.hnt = v(); break;
        case '--build-diag': opt.gs = v(); break;
        case '--gcnr': opt.gcnr = v(); break;
        case '--gsht': opt.gsht = v(); break;
        case '--artifact-ext': opt.artifacts = v(); break;
        case '--allow-ignored': opt.allowIgnored = true; break;
        case '--emit': opt.emit = v(); break;
        case '--env': opt.env = v(); break;
        case '--no-baselines': opt.baselines = false; break;
        case '--log': opt.log = path.resolve(v()); break;
        case '-h': case '--help': { const L = fs.readFileSync(new URL(import.meta.url), 'utf8').split('\n'); console.log(L.slice(1, L.findIndex((l, j) => j > 0 && !l.startsWith('//'))).join('\n')); } process.exit(0);
        default: die(`unknown option ${a}`);
    }
}
if (!opt.repo) die('--repo <checkout> is required');
if (!['rename', 'keep'].includes(opt.emit)) die('--emit is rename or keep');
if (!['rename', 'keep'].includes(opt.env)) die('--env is rename or keep');
if (!['curius', 'keep'].includes(opt.henicos)) die('--henicos is curius or keep');
if (!/^[A-Z][A-Za-z0-9]*$/.test(opt.demo)) die('--demo-app must be PascalCase, e.g. DemoApp');
// 3-4 letters: the repository's ID checks (DiagnosticParityTests, manage-diagnostics.js) accept no other length.
if (opt.diag !== 'keep' && !/^[A-Z]{3,4}$/.test(opt.diag)) die('--diag-prefix must be 3-4 capital letters, e.g. CURI');
if (opt.hnt !== 'keep' && !/^[A-Z]{3,4}$/.test(opt.hnt)) die('--test-diag-prefix must be 3-4 capital letters, e.g. CDEV');
// One prefix for what ships and one for what does not; they must differ, and neither may reuse an old one.
if (opt.diag !== 'keep' && opt.diag === opt.hnt) die('--diag-prefix and --test-diag-prefix must differ');
// <P>+<N>: prefix and the number added to the old one.
function parseShifted(name, val, fallback) {
    if (val === null) return fallback;
    if (val === 'keep') return 'keep';
    const m = /^([A-Z]{3,4})\+(\d{1,4})$/.exec(val);
    if (!m) die(`${name} is keep or <PREFIX>+<N>, e.g. CURI+5000`);
    return { p: m[1], base: Number(m[2]) };
}
opt.gs = parseShifted('--build-diag', opt.gs, opt.diag === 'keep' ? 'keep' : { p: opt.diag, base: 5000 });
opt.gsht = parseShifted('--gsht', opt.gsht, opt.hnt === 'keep' ? 'keep' : { p: opt.hnt, base: 11 });
opt.gcnr = parseShifted('--gcnr', opt.gcnr, opt.hnt === 'keep' ? 'keep' : { p: opt.hnt, base: 12 });
if (!['rename', 'keep'].includes(opt.artifacts)) die('--artifact-ext is rename or keep');
// Prefixes the repository (or Roslyn, NuGet, MSBuild, StyleCop) already uses for something else.
const TAKEN = ['GS', 'GSH', 'GSHT', 'HNT', 'SLQ', 'GCNR', 'MSB', 'CS', 'CA', 'SA', 'RS', 'NU', 'ES', 'IDE', 'IL', 'AD', 'BC', 'NETSDK'];
for (const p of [opt.diag, opt.hnt, opt.gs.p, opt.gsht.p, opt.gcnr.p]) if (p && TAKEN.includes(p)) die(`prefix ${p} is already used for other diagnostics`);
// The GSH and HNT rules run after the rules that write the new IDs and would rewrite such a prefix a second time
// (GSHX0001 -> CURIX0001, AGSH0012 -> ACURI0012).
for (const p of [opt.diag, opt.hnt, opt.gs.p, opt.gsht.p, opt.gcnr.p]) if (p && /GSH|HNT/.test(p)) die(`prefix ${p} contains GSH or HNT, which the rename rewrites`);
if (!opt.log) opt.log = path.join(path.dirname(opt.repo), 'curius-rename.log');   // written by --apply only

function die(msg) { console.error(`rename-to-curius: ${msg}`); process.exit(2); }
function git(...a) { return execFileSync('git', ['-C', opt.repo, ...a], { encoding: 'utf8', maxBuffer: 1 << 28 }); }
function trackedFiles() { return git('ls-files', '-z').split('\0').filter(Boolean); }

// ---------- the mapping ----------
const cap = p => p[0] + p.slice(1).toLowerCase();             // CURI -> Curi
// "GSH" not inside a longer word; "\bGSH" in regex sources and "_GSH" in test names count as well.
const B = String.raw`(?:(?<=\\b)|(?<![A-Za-z0-9]))`;

const henicosRules = opt.henicos === 'keep' ? [] : [
    // The prose alias goes first, so that "G# (Henicos)" does not become "Curius (Curius)".
    [/(G#|GSharp) ?\(Henicos\)/g, '$1'],
    [/Henicos ?\((G#|GSharp)\)/g, '$1'],
    [/Henicos ?\/ ?(G#|GSharp)/g, '$1'],
    [/(G#|GSharp) ?\/ ?Henicos/g, '$1'],
    // Split strings that spell the old names (check-queued-command self-test).
    [/'hen' \+ 'icos'/g, `'cur' + 'ius'`],
    // Projects. "." in names and paths, "__" in emitted names, "_x00002e" in escaped assembly names, "_" in a test input.
    [/Henicos(\.|__|_x00002e|_)Benchmarks/g, 'Kassyi$1Curius$1Benchmarks'],
    [/Henicos(\.|__|_x00002e|_)Cli(?![a-z])/g, `Kassyi$1Curius$1${opt.demo}`],
    [/Henicos\.slnx/g, 'Curius.slnx'],
    [/Henicos/g, 'Curius'], [/henicos/g, 'curius'], [/HENICOS/g, 'CURIUS'],
];
const productRules = [
    [/G# ?\(GSharp\)|GSharp ?\(G#\)|G# ?\/ ?GSharp|GSharp ?\/ ?G#/g, 'G#'],   // "G# (GSharp)" -> one name
    [/'gsh' \+ 'arp'/g, `'cur' + 'ius'`],
    [/GSharp/g, 'Curius'],
    [/Gsharp/g, 'Curius'],
    [/gsharp/g, 'curius'],
    [/GSHARP/g, 'CURIUS'],
    [/G#/g, 'Curius'],
];
// GS#### (build and task diagnostics) and GCNR#### (test-only checks) move by a fixed offset.
function shifted(s, n, what) {
    const v = s.base + Number(n);
    if (v > 9999) die(`${what}${n} -> ${s.p}${v} does not fit in four digits`);
    return `${s.p}${String(v).padStart(4, '0')}`;
}
const gsRules = opt.gs === 'keep' ? [] : [
    [new RegExp(`${B}GS(\\d{4})(?!\\d)`, 'g'), (_, n) => shifted(opt.gs, n, 'GS')],           // GS0001, "GS0006"
    [/(?<=[a-z])GS(\d{4})(?!\d)/g, (_, n) => shifted(opt.gs, n, 'GS')],                     // ReportsGS0003 in test names
    [/Gs(\d{4})(?!\d)/g, (_, n) => cap(shifted(opt.gs, n, 'GS'))],                            // CheckSuppressGs0001
    [/(?<![A-Za-z0-9])gs(\d{4})(?!\d)/g, (_, n) => shifted(opt.gs, n, 'GS').toLowerCase()],    // #...-gs0006 anchors
];
// GSHT0001 (test snapshot generator) joins the developer prefix right after the HNT numbers.
const gshtRules = opt.gsht === 'keep' ? [] : [
    [/GSHT(\d{4})/g, (_, n) => shifted(opt.gsht, n, 'GSHT')],
];
// Artifact extensions: the leading g stood for G#. .fatbin and .sym.json stay as they are.
const artifactRules = opt.artifacts === 'keep' ? [] : [
    [/gfatbin/g, 'cfatbin'], [/Gfatbin/g, 'Cfatbin'], [/GFATBIN/g, 'CFATBIN'],
    [/(?<![a-z])gsym/g, 'csym'], [/Gsym/g, 'Csym'], [/(?<![A-Z])GSYM/g, 'CSYM'],
];
const gcnrRules = opt.gcnr === 'keep' ? [] : [
    [/GCNR(\d{4})/g, (_, n) => shifted(opt.gcnr, n, 'GCNR')],
];
// Regexes that check the shape of an ID ("[A-Z]{3}\d{4}", "[A-Z]{3}-\d{2}") must accept the new prefix length.
// 3 stays allowed: SLQ0001 in diagnostics.yml keeps its name.
const lens = [3, opt.diag === 'keep' ? 3 : opt.diag.length,
    opt.hnt === 'keep' ? 3 : opt.hnt.length, opt.gsht === 'keep' ? 4 : opt.gsht.p.length,
    opt.gs === 'keep' ? 2 : opt.gs.p.length, opt.gcnr === 'keep' ? 4 : opt.gcnr.p.length].filter(n => n >= 3);
const lo = Math.min(...lens), hi = Math.max(...lens);
const idShapeRules = hi === 3 && lo === 3 ? [] : [
    [/\[A-Z\]\{3\}(?=\\d\{4\}|-\\d\{2\})/g, `[A-Z]{${lo === hi ? lo : `${lo},${hi}`}}`],
];
const diagRules = opt.diag === 'keep' ? [] : [
    [/GSH(?=\d{4})/g, opt.diag],                                          // GSH0001, also inside ReportGSH0110
    [new RegExp(`${B}GSH(?!ARP)`, 'g'), opt.diag],                       // GSHT0001, GSH_01_, GSH-01, "GSH" ...
    [/Gsh(?=\d{4})/g, cap(opt.diag)],                                     // ReportsGsh0003, Gsh0039
    [/Gsh(?=[A-Z])/g, 'Curius'],                                          // reducedGshDiags -> reducedCuriusDiags
    [/(?<![A-Za-z0-9])gsh(?=\d{4})/g, opt.diag.toLowerCase()],            // gsh0080 locals, #gsh0001 anchors
    [/(?<![A-Za-z0-9])gsh(?=[A-Z])/g, 'curius'],                          // gshDiagnostics -> curiusDiagnostics
];
const hntRules = opt.hnt === 'keep' ? [] : [
    [/HNT(?=\d{4})/g, opt.hnt],
    [new RegExp(`${B}HNT`, 'g'), opt.hnt],
    [/Hnt(?=\d{4})/g, cap(opt.hnt)],
    [/(?<![A-Za-z0-9])hnt(?=\d{4})/g, opt.hnt.toLowerCase()],
];

// Contents. Protected spans are swapped out first and put back unchanged. A line marked curius-rename: keep goes
// first, so that the spans inside it are not swapped out twice. --check and the path check use the same spans.
function protectRules() {
    const p = [{ rx: /^.*curius-rename: keep.*$/gm, why: 'kept on purpose (curius-rename: keep)' },
        { rx: /G#35;/g, why: 'Mermaid G#35; (manual)' }];                    // Mermaid entity: manual edit
    if (opt.emit === 'keep') p.push({ rx: /__(?:gsharp|GSHARP)_[A-Za-z0-9_]*/g, why: 'emitted name (kept by --emit keep)' });
    if (opt.env === 'keep') p.push({ rx: /(?<!__)\bGSHARP(?:_[A-Z0-9_]+)?\b/g, why: 'env var / symbol (kept by --env keep)' });
    // The broad GSH rule would turn a kept GSHT0001 into CURIT0001.
    if (opt.gsht === 'keep') p.push({ rx: /GSHT\d{4}/g, why: 'snapshot generator ID (kept by --gsht keep)' });
    return p;
}
const PROTECT = protectRules();
const stripProtected = s => PROTECT.reduce((t, { rx }) => t.replace(rx, '\u0000'), s);
const REPLACE = [...henicosRules, ...productRules, ...artifactRules, ...idShapeRules, ...gshtRules, ...gsRules, ...gcnrRules,
    ...diagRules, ...hntRules];
const OLD = new RegExp(['GSharp|Gsharp|gsharp|GSHARP|G#', "'gsh' \\+ 'arp'",
    ...(opt.henicos === 'keep' ? [] : ["[Hh]enicos|HENICOS|'hen' \\+ 'icos'"]),
    ...(opt.diag === 'keep' ? [] : [`GSH\\d{4}|${B}GSH|Gsh(?:\\d{4}|[A-Z])|(?<![A-Za-z0-9])gsh(?:\\d{4}|[A-Z])`]),
    ...(opt.hnt === 'keep' ? [] : [`HNT\\d{4}|${B}HNT|Hnt\\d{4}|(?<![A-Za-z0-9])hnt\\d{4}`]),
    ...(opt.gsht === 'keep' ? [] : ['GSHT\\d{4}']),
    ...(opt.artifacts === 'keep' ? [] : ['[gG]fatbin|GFATBIN|(?<![a-z])gsym|Gsym|(?<![A-Z])GSYM']),
    ...(opt.gs === 'keep' ? [] : [`${B}GS\\d{4}(?!\\d)|(?<=[a-z])GS\\d{4}(?!\\d)|Gs\\d{4}(?!\\d)|(?<![A-Za-z0-9])gs\\d{4}(?!\\d)`]),
    ...(opt.gcnr === 'keep' ? [] : ['GCNR\\d{4}']),
    ...idShapeRules.map(([rx]) => rx.source)].join('|'));

// --check reads the files in Node rather than with git grep: the patterns use lookbehind, which git grep -E lacks.
// Wider than OLD: any spelling without word boundaries, as a safety net for forms the rules above miss.
const OLD_G = new RegExp([OLD.source,
    ...(opt.henicos === 'keep' ? [] : ['enicos|ENICOS']),
    ...(opt.diag === 'keep' ? [] : ['GSH(?!ARP)|Gsh|gsh(?!arp)']),
    ...(opt.hnt === 'keep' ? [] : ['HNT|Hnt|hnt']),
    ...(opt.gs === 'keep' ? [] : ['GS\\d{4}|Gs\\d{4}']),
    ...(opt.gcnr === 'keep' ? [] : ['GCNR|Gcnr']),
    ...(opt.artifacts === 'keep' ? [] : ['gfatbin|Gfatbin|GFATBIN|gsym|Gsym|GSYM'])].join('|'), 'g');

function mapContent(text) {
    const saved = [];
    let t = text;
    for (const { rx } of PROTECT) t = t.replace(rx, m => { saved.push(m); return `\u0000${saved.length - 1}\u0000`; });
    for (const [rx, to] of REPLACE) t = t.replace(rx, to);
    return t.replace(/\u0000(\d+)\u0000/g, (_, i) => saved[Number(i)]);
}

// Path segments: the same mapping, one segment at a time.
const mapName = p => p.split('/').map(mapContent).join('/');

// A new prefix that the rules (or --check) read as an old name would be renamed a second time: GSYM with artifact
// renaming makes GSH0001.cs -> GSYM0001.cs in the plan, then CSYM0001.cs on the next git mv pass, and --check
// lists every GSYM0001 left in the contents. ABGS0001 is listed by --check as GS0001.
for (const p of new Set([opt.diag, opt.hnt, opt.gs.p, opt.gsht.p, opt.gcnr.p].filter(p => p && p !== 'keep'))) {
    const c = cap(p), l = p.toLowerCase();
    const sample = `"${p}" ${p}0001 a${p}0001 ${p}_01_ ${p}-01 ${c}0001 a${c}0001 ${l}0001 #${l}0001`;
    OLD_G.lastIndex = 0;
    if (mapContent(sample) !== sample || OLD_G.test(sample))
        die(`prefix ${p} reads as an old name to the rename rules or --check${/GSYM/.test(p) ? ' (GSYM is the old .gsym.json name; it is allowed with --artifact-ext keep)' : ''}`);
}

// ---------- classification (for the report only) ----------
function category(p) {
    const l = p.toLowerCase(), b = path.posix.basename(l);
    if (b.includes('.verified.') || b.includes('.received.') || b.includes('.expected.') || l.includes('/snapshots/')) return 'baseline';
    if (l.startsWith('assets/branding/')) return 'branding';
    if (/\.ya?ml$/.test(b) && !l.startsWith('.github/')) return 'yaml';
    if (b.endsWith('.cs') || b.endsWith('.cs.txt')) return l.startsWith('src/') || l.startsWith('tools/') ? 'cs-src' : 'cs-tests';
    if (/\.(csproj|props|targets|slnx|projitems|shproj|runsettings)$/.test(b)) return 'msbuild';
    if (/\.(cu|cpp|hpp|h)$/.test(b)) return 'cpp';
    if (l.startsWith('.github/')) return 'ci';
    if (l.startsWith('.agents/') || l.startsWith('.claude/') || ['claude.md', 'agents.md', 'gemini.md'].includes(b)) return 'agents';
    if (l.startsWith('docs/') || b.endsWith('.md')) return 'docs';
    if (l.startsWith('scripts/') || /\.(js|mjs|ts)$/.test(b) || b === 'justfile') return 'scripts';
    return 'other';
}
const isBaseline = p => category(p) === 'baseline';
// This script names every old spelling on purpose, so it is never rewritten or listed as a leftover.
const SELF = 'scripts/human/rename-to-curius.mjs';
const skipContent = p => p === SELF || p.startsWith('assets/branding/') || (!opt.baselines && isBaseline(p));

function readText(abs) {
    const buf = fs.readFileSync(abs);
    if (buf.includes(0)) return null;                            // binary
    const text = buf.toString('utf8');
    if (!Buffer.from(text, 'utf8').equals(buf)) return null;     // not valid UTF-8: leave it, report it
    return text;
}

// Whether a file that readText refuses (binary, UTF-16, Shift-JIS, ...) still holds an old name. Dropping the NUL
// bytes makes UTF-16 readable. In a real binary only the long names and the four-digit IDs count: two bytes can spell
// "G#" by chance.
// The IDs in capitals and on their own, so that words such as Settings2024 do not count.
const BIN_LONG = opt.henicos === 'keep' ? /gsharp/i : /gsharp|henicos/i;
const BIN_IDS = [opt.diag !== 'keep' && 'GSH', opt.gsht !== 'keep' && 'GSHT', opt.hnt !== 'keep' && 'HNT',
    opt.gs !== 'keep' && 'GS', opt.gcnr !== 'keep' && 'GCNR'].filter(Boolean);
const BIN_ID_RX = new RegExp(`(?<![A-Za-z0-9])(?:${BIN_IDS.join('|') || '(?!)'})\\d{4}(?!\\d)`);
// The two-digit forms of the diagnostics: GSH-01 in messages, GSH_01_ in generated names.
const BIN_DIAG_RX = opt.diag === 'keep' ? /(?!)/ : /(?<![A-Za-z0-9])GSH(?:-\d{2}(?!\d)|_\d{2}_)/;
const BIN_NAMES = { test: s => BIN_LONG.test(s) || BIN_ID_RX.test(s) || BIN_DIAG_RX.test(s) };
function holdsOldName(abs) {
    const buf = fs.readFileSync(abs);
    const utf16 = (buf[0] === 0xff && buf[1] === 0xfe) || (buf[0] === 0xfe && buf[1] === 0xff);
    // A NUL past the first 8000 bytes in a text file must not hide its short names (GSH0001, G#) from the report.
    const binary = !utf16 && buf.subarray(0, 8000).includes(0);
    return (binary ? BIN_NAMES : OLD).test(stripProtected(buf.toString('latin1').replaceAll('\0', '')));
}

// A tracked path is read and written only when it is a regular file whose folder lies inside the checkout:
// a symlink (or a folder reached through one) could point outside it.
let realRepo = null;
function insideRepo(abs) {
    realRepo ??= fs.realpathSync(opt.repo);
    const r = fs.realpathSync(abs);
    return r === realRepo || r.startsWith(realRepo + path.sep);
}
function logInsideRepo() {
    // The log's folder may not exist yet: resolve the nearest folder that does.
    let dir = path.dirname(opt.log), rest = [path.basename(opt.log)];
    while (!fs.existsSync(dir) && path.dirname(dir) !== dir) { rest.unshift(path.basename(dir)); dir = path.dirname(dir); }
    realRepo ??= fs.realpathSync(opt.repo);
    const r = path.join(fs.realpathSync(dir), ...rest);
    return r === realRepo || r.startsWith(realRepo + path.sep);
}
// git status leaves out a tracked file marked assume-unchanged (ls-files -v: lowercase tag) or skip-worktree (S), so
// its edits would pass the clean-tree checks. The run stops on such a file.
function hiddenFromStatus(rename) {
    let hidden = git('ls-files', '-v', '-z').split('\0').filter(e => /^([a-z]|S) /.test(e)).map(e => e.slice(2));
    const sparse = hidden.length > 0 && git('config', '--bool', '--default', 'false', 'core.sparseCheckout').trim() === 'true';
    // A sparse checkout marks every file outside its cone skip-worktree. Those files are not on disk, so the rename
    // could neither move nor rewrite them. Accepting snapshots touches tests/ only: there a skip-worktree file counts
    // only when it is on disk (put back by hand, its edits would be hidden).
    if (sparse && !rename) hidden = git('ls-files', '-v', '-z').split('\0').filter(e => /^[a-z] /.test(e)
        || (/^S /.test(e) && fs.lstatSync(path.join(opt.repo, e.slice(2)), { throwIfNoEntry: false }))).map(e => e.slice(2));
    else if (sparse)
        die(`this is a sparse checkout (${hidden.length} file(s) marked skip-worktree or assume-unchanged); the rename needs every file. Run git sparse-checkout disable first.`);
    if (hidden.length) die(`git status does not show edits of ${hidden.length} file(s) marked assume-unchanged or skip-worktree: ${hidden.slice(0, 5).join(', ')}\n  Clear the marks first: git update-index --no-assume-unchanged <file>, then git update-index --no-skip-worktree <file>.`);
}
// Whether the file system of the checkout ignores case, read from it (core.ignorecase can be false on such a file
// system): a tracked file is found under its name with the case of its letters swapped, and that name is not listed.
function foldsCase(files) {
    const tracked = new Set(files);
    for (const f of files) {
        const dir = path.posix.dirname(f), base = path.posix.basename(f);
        const swapped = [...base].map(c => c === c.toLowerCase() ? c.toUpperCase() : c.toLowerCase()).join('');
        if (swapped === base || tracked.has(path.posix.join(dir, swapped))) continue;
        const abs = path.join(opt.repo, dir);
        // lstat: a dangling symlink is still a name. A tracked file that is not on disk proves nothing.
        if (!fs.lstatSync(path.join(abs, base), { throwIfNoEntry: false })) continue;
        return !!fs.lstatSync(path.join(abs, swapped), { throwIfNoEntry: false }) && !fs.readdirSync(abs).includes(swapped);
    }
    return false;
}
function fileKind(abs) {
    const st = fs.lstatSync(abs, { throwIfNoEntry: false });
    if (!st) return 'missing';
    return st.isFile() && insideRepo(path.dirname(abs)) ? 'file' : 'link';
}

// ---------- checks before anything moves ----------
// Stops when two old IDs would get the same new ID, a new ID does not fit in four digits, or a new prefix is already
// in use (one name with two meanings). Gitignored files in folders that git mv renames keep the old folder names
// (the content rewrite reads tracked files only), so --apply stops on them unless --allow-ignored is given.
function preflight(files) {
    const fams = [
        opt.diag !== 'keep' && { name: 'GSH', rx: /GSH(\d{4})/g, to: n => `${opt.diag}${n}` },
        opt.gsht !== 'keep' && { name: 'GSHT', rx: /GSHT(\d{4})/g, to: n => shifted(opt.gsht, n, 'GSHT') },
        // Every spelling that the content rules rewrite: GS0001, ReportsGS0003, Gs0001, gs0001.
        opt.gs !== 'keep' && { name: 'GS', rx: /(?:(?<![A-Z0-9])GS|Gs|(?<![A-Za-z0-9])gs)(\d{4})(?!\d)/g, to: n => shifted(opt.gs, n, 'GS') },
        opt.hnt !== 'keep' && { name: 'HNT', rx: /(?<![A-Z])HNT(\d{4})/g, to: n => `${opt.hnt}${n}` },
        opt.gcnr !== 'keep' && { name: 'GCNR', rx: /GCNR(\d{4})/g, to: n => shifted(opt.gcnr, n, 'GCNR') },
    ].filter(Boolean);
    const seen = fams.map(() => new Set());
    const news = [...new Set([opt.diag, opt.hnt, opt.gs.p, opt.gsht.p, opt.gcnr.p].filter(p => p && p !== 'keep'))];
    const newRx = news.length ? new RegExp(`(?<![A-Za-z0-9])(?:${news.join('|')})\\d{4}`, 'g') : null;
    const inUse = [];
    for (const f of files) {
        if (f === SELF || f.startsWith('assets/branding/')) continue;
        const abs = path.join(opt.repo, f);
        if (fileKind(abs) !== 'file') continue;
        const text = readText(abs);
        if (text === null) continue;
        // A file the rename will rewrite must be writable, or the run would stop after the moves.
        if (opt.apply && !skipContent(f) && OLD.test(text) && mapContent(text) !== text) {
            try { fs.accessSync(abs, fs.constants.W_OK); } catch { die(`${f} cannot be written; make it writable first`); }
            // Writing in place would change every other name of the file too (assets/branding/ included).
            if (fs.statSync(abs).nlink > 1) die(`${f} has more than one hard link; make it a file of its own first`);
        }
        // Old IDs from the text without its kept spans (a kept GS5000 is not renamed, so it cannot overflow or
        // collide); new-prefix IDs from the whole text, kept lines included, since those stay next to the new IDs.
        const scan = stripProtected(text);
        // A file whose contents stay (--no-baselines) keeps its old IDs, so they cannot overflow or collide.
        if (!skipContent(f)) fams.forEach((fam, k) => { for (const m of scan.matchAll(fam.rx)) seen[k].add(m[1]); });
        if (newRx) for (const m of text.matchAll(newRx)) if (inUse.length < 10) inUse.push(`${f}: ${m[0]}`);
    }
    if (inUse.length) die(`a new prefix is already in use before the rename (run --check instead if this checkout is already renamed):\n  ${inUse.join('\n  ')}`);
    const owner = new Map();
    fams.forEach((fam, k) => {
        const nums = [...seen[k]].sort();
        for (const n of nums) {
            const to = fam.to(n), from = `${fam.name}${n}`;
            if (owner.has(to)) die(`${owner.get(to)} and ${from} would both become ${to}`);
            owner.set(to, from);
        }
        if (nums.length) console.log(`  ${fam.name.padEnd(4)} ${String(nums.length).padStart(3)} IDs: ${fam.name}${nums[0]}..${fam.name}${nums.at(-1)} -> ${fam.to(nums[0])}..${fam.to(nums.at(-1))}`);
    });

    const oldDirs = new Set();
    for (const f of files) {
        const segs = f.split('/');
        for (let i = 0; i < segs.length - 1; i++) if (mapName(segs[i]) !== segs[i]) { oldDirs.add(segs.slice(0, i + 1).join('/')); break; }
    }
    const under = p => { const segs = p.replace(/\/$/, '').split('/'); return segs.some((_, i) => oldDirs.has(segs.slice(0, i + 1).join('/'))); };
    const ignored = git('ls-files', '--others', '--ignored', '--exclude-standard', '--directory', '-z').split('\0').filter(Boolean)
        .filter(p => !p.startsWith('tmp/') && !p.startsWith('node_modules/') && under(p));
    if (ignored.length) {
        const msg = `${ignored.length} gitignored files or folders sit in folders that git mv renames, and would keep the old names:\n  `
            + ignored.slice(0, 15).join('\n  ') + (ignored.length > 15 ? `\n  ... ${ignored.length - 15} more` : '')
            + '\n  Delete them first or add --allow-ignored.';
        if (opt.apply && !opt.allowIgnored) die(msg);
        console.log(`warning: ${msg}`);
    }
}

// ---------- modes ----------
// git status prints paths from the root of the checkout, so the guards below would miss every edit under a subfolder.
if (git('rev-parse', '--show-prefix').trim()) die('--repo must be the root of the checkout, not a folder inside it');

if (opt.accept) acceptReceived();
else if (opt.check) checkLeftovers();
else run();

function run() {
    const status = git('status', '--porcelain', '--untracked-files=no').trim();
    if (opt.apply && status) die('the working tree has changes; commit or stash them first (git status)');
    if (opt.apply) hiddenFromStatus(true);
    if (opt.apply && fs.lstatSync(opt.log, { throwIfNoEntry: false })?.isSymbolicLink()) die(`--log ${opt.log} is a symlink; give another file`);
    // Inside the checkout a renamed folder can carry a tracked symlink onto the log path during the run.
    if (opt.apply && logInsideRepo()) die(`--log ${opt.log} is inside the checkout; give a file outside it`);
    if (opt.apply && !fs.statSync(path.dirname(opt.log), { throwIfNoEntry: false })?.isDirectory()) die(`--log ${opt.log}: its folder does not exist`);
    const logStat = opt.apply ? fs.lstatSync(opt.log, { throwIfNoEntry: false }) : undefined;
    if (logStat && !logStat.isFile()) die(`--log ${opt.log} is not a file; give another path`);

    const files = trackedFiles();
    console.log('checks before moving anything:');
    preflight(files);

    // 1. paths
    const moves = files.filter(f => mapName(f) !== f);
    console.log(`paths to rename: ${moves.length} of ${files.length} tracked files`);
    const dirMoves = new Set();
    for (const f of moves) {
        const segs = f.split('/');
        for (let i = 0; i < segs.length; i++) if (mapName(segs[i]) !== segs[i]) { dirMoves.add(segs.slice(0, i + 1).join('/')); break; }
    }
    console.log(`  top-level renames (files inside are renamed afterwards as well): ${dirMoves.size}`);
    for (const m of [...dirMoves].sort().slice(0, 15)) console.log(`    ${m} -> ${mapName(m)}`);
    if (dirMoves.size > 15) console.log(`    ... ${dirMoves.size - 15} more`);
    // The final path of everything before the first move: two paths may not get one name (docs/G#.md and
    // docs/GSharp.md, or GSharp/Curius and GSharp/GSharp, whose child name does not change), and no target may exist
    // already, or the moves would stop halfway. A folder that git mv renames carries its untracked and ignored
    // entries along under their own names (GSharp/Curius.txt -> Curius/Curius.txt), so they take part as well.
    const movedDirs = new Set();
    for (const f of files) {
        const segs = f.split('/');
        for (let i = 0; i < segs.length - 1; i++) if (mapName(segs[i]) !== segs[i]) movedDirs.add(segs.slice(0, i + 1).join('/'));
    }
    // On a file system that ignores case (git sets core.ignorecase there), Curius.txt and curius.TXT are one file.
    const foldCase = git('config', '--bool', '--default', 'false', 'core.ignorecase').trim() === 'true' || foldsCase(files);
    const owner = new Map();
    const claim = (src, to, what) => {
        const k = foldCase ? to.toLowerCase() : to;
        const same = (a, b) => foldCase ? a.toLowerCase() === b.toLowerCase() : a === b;
        if (owner.has(k) && !same(owner.get(k).src, src)) die(`${owner.get(k).what} and ${what} would both become ${to}`);
        owner.set(k, { src, what });
    };
    const segMap = new Map(), mapSeg = s => { if (!segMap.has(s)) segMap.set(s, mapContent(s)); return segMap.get(s); };
    for (const f of files) {
        const segs = f.split('/');
        let src = '', to = '';
        for (let i = 0; i < segs.length; i++) {
            src += (i ? '/' : '') + segs[i]; to += (i ? '/' : '') + mapSeg(segs[i]);
            claim(src, to, src);
            if (to !== src && fs.lstatSync(path.join(opt.repo, to), { throwIfNoEntry: false })) die(`cannot move ${src}: ${to} already exists`);
        }
    }
    const carried = git('ls-files', '--others', '--directory', '-z').split('\0').filter(Boolean).map(p => p.replace(/\/$/, ''));
    for (const u of carried) {
        const segs = u.split('/'), out = [];
        for (let i = 0; i < segs.length; i++) {
            out.push(i < segs.length - 1 && movedDirs.has(segs.slice(0, i + 1).join('/')) ? mapName(segs[i]) : segs[i]);
            if (i === segs.length - 1 && out.join('/') !== u) claim(u, out.join('/'), `${u} (not tracked; git mv carries it along)`);
        }
    }

    // The log is opened before the first move, so a log that cannot be written stops the run while the tree is clean.
    // O_NOFOLLOW (where the platform has it) refuses a symlink put at the log path after the checks above. It is written
    // when the process exits, so a run that stops halfway still lists what it moved and rewrote.
    const logFd = opt.apply ? fs.openSync(opt.log, fs.constants.O_WRONLY | fs.constants.O_CREAT | (fs.constants.O_NOFOLLOW ?? 0)) : null;
    const moved = [], changed = [];
    let finished = false, writing = null;
    if (opt.apply) process.on('exit', () => {
        fs.ftruncateSync(logFd, 0);
        // writeFileSync on a descriptor writes until every byte is stored, or throws.
        fs.writeFileSync(logFd, [`# applied ${new Date().toISOString()}`,
            `# options ${JSON.stringify({ ...opt, repo: undefined, log: undefined })}`,
            ...(finished ? [] : ['# stopped before the end: the lists below are what was done']),
            '# moved', ...moved, '# rewritten', ...changed,
            ...(writing ? ['# rewrite failed (restore it with git checkout)', writing] : [])].join('\n') + '\n');
        fs.closeSync(logFd);
    });
    if (opt.apply) {
        // Shallowest first; re-read after each pass so that a moved directory takes its children with it.
        for (;;) {
            const left = trackedFiles().filter(f => mapName(f) !== f);
            if (!left.length) break;
            let target = null;
            for (const f of left) {
                const segs = f.split('/');
                const i = segs.findIndex(s => mapName(s) !== s);
                const cand = segs.slice(0, i + 1).join('/');
                if (!target || cand.split('/').length < target.split('/').length) target = cand;
            }
            // Parent segments of target are already final, so only the last segment changes.
            const dest = path.posix.join(path.posix.dirname(target), mapName(path.posix.basename(target)));
            if (fs.existsSync(path.join(opt.repo, dest))) die(`cannot move ${target}: ${dest} already exists`);
            git('mv', '--', target, dest);
            moved.push(`${target} -> ${dest}`);
        }
        console.log('  paths renamed (git mv).');
    }

    // 2. contents (after the moves when applying, so the new paths are read)
    const after = opt.apply ? trackedFiles() : files;
    const perCat = {}, skipped = [], manual = [], links = [];
    for (const f of after) {
        if (skipContent(f)) continue;
        const abs = path.join(opt.repo, f);
        const kind = fileKind(abs);
        if (kind === 'link') { links.push(f); continue; }
        if (kind === 'missing') continue;
        const text = readText(abs);
        if (text === null) { if (holdsOldName(abs)) skipped.push(f); continue; }
        if (!OLD.test(text)) continue;
        if (/G#35;/.test(text)) manual.push(`${f}: Mermaid "G#35;" (G#): edit by hand`);
        const out = mapContent(text);
        if (out === text) continue;
        const c = category(f);
        perCat[c] = (perCat[c] || 0) + 1;
        // Written in place: --apply starts from a clean tree, so git checkout restores a file that a failed write cut off.
        if (opt.apply) { writing = f; fs.writeFileSync(abs, out); writing = null; }
        changed.push(f);
    }
    console.log(`files whose contents ${opt.apply ? 'were' : 'would be'} rewritten: ${changed.length}`);
    for (const [c, n] of Object.entries(perCat).sort((a, b) => b[1] - a[1])) console.log(`  ${c.padEnd(9)} ${n}`);
    if (skipped.length) console.log(`binary / non-UTF-8 files with an old name, left as they are (edit by hand): ${skipped.join(', ')}`);
    if (links.length) console.log(`symlinks (or paths through one) left as they are: ${links.join(', ')}`);
    if (manual.length) console.log(`manual edits:\n  ${manual.join('\n  ')}`);
    if (opt.apply) {
        finished = true;
        console.log(`list of files: ${opt.log}`);
    }
    if (!opt.apply) console.log('dry run: nothing was written. Add --apply to do it.');
}

function checkLeftovers() {
    const TWICE = /\bCurius\b \(Curius\)|\bCurius ?\/ ?Curius\b/;   // "G# (Henicos)" and the like that slipped through
    const groups = {};
    const add = (why, l) => (groups[why] ||= []).push(l.length > 200 ? l.slice(0, 200) + '...' : l);
    for (const f of trackedFiles()) {
        if (f === SELF || f.startsWith('assets/branding/')) continue;
        const abs = path.join(opt.repo, f);
        if (fileKind(abs) !== 'file') continue;
        let text;
        let binaryWithOldName;
        try {
            text = readText(abs);
            binaryWithOldName = text === null && holdsOldName(abs);
        } catch (e) { add('file that cannot be read: unexpected', `${f}: ${e.code ?? e.message}`); continue; }
        if (text === null) {
            if (binaryWithOldName) add('binary / non-UTF-8 file with an old name (edit by hand): unexpected', f);
            continue;
        }
        const lines = text.split('\n');
        for (let i = 0; i < lines.length; i++) {
            const line = lines[i];
            const l = `${f}:${i + 1}:${line.trim()}`;
            if (TWICE.test(line)) add('name written twice ("Curius (Curius)"): edit by hand', l);
            OLD_G.lastIndex = 0;
            if (!OLD_G.test(line)) continue;
            // An old name kept on purpose (a wire-format constant, the former env var that must stop a build), or a
            // span that the options keep. Only the spans are exempt: an old name beside one is still unexpected.
            OLD_G.lastIndex = 0;
            if (OLD_G.test(stripProtected(line))) { add(`${category(f)}: unexpected`, l); continue; }
            add(PROTECT.find(({ rx }) => { rx.lastIndex = 0; return rx.test(line); }).why, l);
        }
    }
    // Branding paths are renamed too (only their contents are left alone), so they are checked.
    const paths = trackedFiles().filter(f => OLD.test(stripProtected(f)));
    if (paths.length) groups['path still has the old name'] = paths;
    if (!Object.keys(groups).length) { console.log('no old names left (contents of assets/branding not checked).'); return; }
    for (const [why, ls] of Object.entries(groups)) {
        console.log(`\n## ${why}: ${ls.length}`);
        for (const l of ls.slice(0, 40)) console.log(`  ${l}`);
        if (ls.length > 40) console.log(`  ... ${ls.length - 40} more`);
    }
    process.exitCode = Object.keys(groups).some(k => k.endsWith('unexpected') || k.startsWith('path')) ? 1 : 0;
}

function acceptReceived() {
    // Verify writes <name>.received.<ext> next to <name>.verified.<ext> when a snapshot differs.
    const all = [];
    // Symlinks are not followed (Dirent reports them as links), and tests/ itself must be a real folder in the checkout.
    const root = path.join(opt.repo, 'tests');   // only tests/: tmp/worktree/* holds other branches' snapshots
    if (!fs.lstatSync(root).isDirectory() || !insideRepo(root)) die('tests/ is a symlink or not a folder inside the checkout');
    (function walk(dir) {
        for (const e of fs.readdirSync(dir, { withFileTypes: true })) {
            if (['.git', 'bin', 'obj', 'node_modules', 'tmp', 'TestResults'].includes(e.name)) continue;
            const p = path.join(dir, e.name);
            if (e.isDirectory()) walk(p);
            else if (e.isFile() && e.name.includes('.received.')) all.push(p);
        }
    })(root);
    if (!all.length) { console.log('no *.received.* files under tests/.'); return; }
    // A verified file with uncommitted edits, or one that git does not track (untracked or ignored), is left alone:
    // replacing it would lose content that git has not recorded.
    hiddenFromStatus(false);
    const edited = new Set(git('status', '--porcelain=v1', '-z', '--untracked-files=all', '--', 'tests').split('\0')
        .filter(Boolean).map(e => path.join(opt.repo, e.slice(3))));
    const tracked = new Set(git('ls-files', '-z', '--', 'tests').split('\0').filter(Boolean).map(e => path.join(opt.repo, e)));
    const target = r => path.join(path.dirname(r), path.basename(r).replace('.received.', '.verified.'));
    // Two received files that map to one verified file (a.received.verified.txt and a.verified.received.txt): neither
    // is taken, since one would overwrite the other.
    const claims = new Map();
    for (const r of all) claims.set(target(r), (claims.get(target(r)) ?? 0) + 1);
    // A received file that is the target of another one, or whose target is another received file, is left alone too:
    // the moves would replace one another's contents.
    const sources = new Set(all), targets = new Set(all.map(target));
    let accepted = 0;
    for (const r of all) {
        const v = target(r);
        if (claims.get(v) > 1) { console.log(`${path.relative(opt.repo, r)}: another received file also maps to ${path.basename(v)}, left alone`); continue; }
        if (sources.has(v) || targets.has(r)) { console.log(`${path.relative(opt.repo, r)}: it or ${path.basename(v)} is part of another received pair, left alone`); continue; }
        if (!fs.existsSync(v)) { console.log(`${path.relative(opt.repo, r)}: no ${path.basename(v)} next to it, left alone`); continue; }
        if (edited.has(v) || !tracked.has(v)) { console.log(`${path.relative(opt.repo, v)} has uncommitted changes or is not committed yet; commit or stash it first. Left alone`); continue; }
        console.log(`${path.relative(opt.repo, r)} -> ${path.basename(v)}`);
        if (opt.apply) fs.renameSync(r, v);
        accepted++;
    }
    console.log(opt.apply ? `${accepted} accepted.` : `${accepted} would be accepted. Add --apply to do it.`);
}
