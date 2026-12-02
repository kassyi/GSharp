// Self-tests of the just plugin: estimate keys (`stepKeys`), plugin-less core fallback, and `shortName`.

import { createRequire } from "node:module";
import * as path from "node:path";
import { EntryScript } from "../../constants.ts";
import { loadConfig } from "../../config.ts";
import { commandKeys, type KeyContext } from "../../estimate-key.ts";
import type { AssertModule } from "../../plugin-api.ts";
import { PluginHost } from "../../plugin-host.ts";
import { shortCommand } from "../../view.ts";

const require = createRequire(import.meta.url);
const justfileReader = require("./justfile.js") as {
  envExposures(justfile: string, recipes: readonly string[], names: readonly string[]): string[];
  justVariables(justfile: string): Map<string, string>;
  recipeParameters(justfile: string, recipe: string): string[];
};

const Windows: KeyContext = { cwd: "C:\\work\\repo\\wt\\feat-a", worktree: "c:\\work\\repo\\wt\\feat-a" };

export async function checks(assert: AssertModule): Promise<void> {
  const loaded = loadConfig({ mode: "status", fromDirectory: path.dirname(EntryScript), warn: () => {} });
  const host = await PluginHost.load(loaded.config, loaded.configRoot, () => {}, {
    ...process.env,
    JOB_QUEUE_PLUGINS: undefined,
  });
  assert.ok(
    host.plugins.some((p) => p.name === "just"),
    "just plugin loaded from repo config",
  );

  // Moved from estimate-checks.ts: just recipe keys via PluginHost
  assert.deepStrictEqual(commandKeys("just test-category Runtime", Windows, host), {
    normalized: "just test-category Runtime",
    shape: "just:test-category",
    kind: "just",
  });
  assert.deepStrictEqual(commandKeys("just --dry-run", Windows, host), {
    normalized: "just --dry-run",
    shape: "just:",
    kind: "just",
  });
  assert.deepStrictEqual(commandKeys("just build && just test", Windows, host), {
    normalized: "just build ; just test",
    shape: "just:build&just:test",
    kind: "just&just",
  });

  // Without plugins: core generic key only
  assert.deepStrictEqual(commandKeys("just test-category Runtime", Windows), {
    normalized: "just test-category Runtime",
    shape: "just",
    kind: "just",
  });

  // shortName strips leading `just` per step
  assert.strictEqual(shortCommand("just test-category Runtime", host), "test-category Runtime");
  assert.strictEqual(shortCommand("just build && just test", host), "build && test");
  assert.strictEqual(shortCommand("export CI=true; just doctest > tmp/d.log 2>&1", host), "doctest");
  assert.strictEqual(shortCommand("just", host), "just", "single `just` word is preserved");
  assert.strictEqual(shortCommand("just test-category Runtime"), "just test-category Runtime", "without plugins");
  checkJustfileValues(assert);
  checkJustfileEnvExposures(assert);
}

// The values just gives the top-level variables and the parameter names of a recipe header
function checkJustfileValues(assert: AssertModule): void {
  const justfile = [
    'plain := "a&b"',
    "raw := 'x\\y'",
    'export exported := "--filter Category=Stress"',
    'escaped := "say \\"hi\\""',
    'computed := plain + "c"',
    'args := "GLOBAL"',
    'colon := "trailing:"',
    'test *args="":',
    "    echo {{args}}",
    "@quiet +files $env='1':",
    "    echo",
    'r base="a b" *args="":',
    "    echo {{base}} {{args}}",
    'complex base="a \\"b\\" c" tag=\'x y\' expr=(a + b) *args="":',
    "    echo",
  ].join("\r\n");
  assert.deepStrictEqual(
    [...justfileReader.justVariables(justfile)],
    [
      ["plain", "a&b"],
      ["raw", "x\\y"],
      ["exported", "--filter Category=Stress"],
      ["escaped", 'say "hi"'],
      ["args", "GLOBAL"],
      ["colon", "trailing:"],
    ],
    "a variable assigned an expression is left out",
  );
  assert.deepStrictEqual(justfileReader.recipeParameters(justfile, "test"), ["args"]);
  assert.deepStrictEqual(justfileReader.recipeParameters(justfile, "quiet"), ["files", "env"]);
  assert.deepStrictEqual(justfileReader.recipeParameters(justfile, "r"), ["base", "args"]);
  assert.deepStrictEqual(justfileReader.recipeParameters(justfile, "complex"), ["base", "tag", "expr", "args"]);
  assert.deepStrictEqual(justfileReader.recipeParameters(justfile, "absent"), []);
}

/** Verifies envExposures: a clean justfile gives nothing, and each unsafe form gives its own reason. */
function checkJustfileEnvExposures(assert: AssertModule): void {
  const target = "GSHARP_CUDA_TRAP_TESTS";
  const shared = ["test", "test-differential-cuda"];
  const find = (lines: string[]): string[] => justfileReader.envExposures(lines.join("\n"), shared, [target]);

  const clean = [
    'set windows-shell := ["pwsh.exe", "-NoLogo", "-Command"]',
    `# ${target} in comment`,
    "# set export",
    `other := "${target}_EXTRA"`,
    "test *args='':",
    "    echo ok",
    "[windows]",
    `[env("${target}", "1")]`,
    "test-gpu-trap pause_ms='3000':",
    `    ${target}=1 dotnet test`,
    "    set export",
    "    just test-gpu-trap",
  ];
  assert.deepStrictEqual(find(clean), [], "clean justfile has no exposures");
  const afterShared = ["test:", "    echo ok", `[env("${target}", "1")]`, "other:", "    echo ok"];
  assert.deepStrictEqual(find(afterShared), [], "an [env] on a non-shared recipe after a shared one passes");

  const trapRecipe = ["trap:", `    ${target}=1 dotnet test`];
  const trapHit = `recipe "trap" (run by a shared recipe) body mentions ${target}`;
  const noRead = "brings in lines the check cannot read";
  const unsafeCases: readonly [string, string[], string[]][] = [
    ["top-level export", [`export ${target} := "1"`, "test:", "    echo ok"], [`line 1: top-level mentions ${target}`]],
    [
      "top-level lowercase export",
      [`export ${target.toLowerCase()} := "1"`, "test:", "    echo ok"],
      [`line 1: top-level mentions ${target}`],
    ],
    ["set export", ["set export", "test:", "    echo ok"], ["line 1: set export"]],
    ["set dotenv-load", ["set dotenv-load", "test:", "    echo ok"], ["line 1: set dotenv-load"]],
    ["set dotenv_load", ["set dotenv_load", "test:", "    echo ok"], ["line 1: set dotenv_load"]],
    ["set dotenv-path", ['set dotenv-path := ".env"', "test:"], ["line 1: set dotenv-path"]],
    ["import", ["import 'ci.just'", "test:", "    echo ok"], [`line 1: import ${noRead}`]],
    ["import?", ["import? 'ci.just'", "test:"], [`line 1: import ${noRead}`]],
    ["mod", ["mod ci", "test:"], [`line 1: mod ${noRead}`]],
    ["mod?", ["mod? ci", "test:"], [`line 1: mod ${noRead}`]],
    [
      "shared recipe attribute",
      [`[env("${target}", "1")]`, "test:", "    echo ok"],
      [`line 1: recipe "test" attribute mentions ${target}`],
    ],
    [
      "stacked attributes",
      ["[windows]", `[env("${target}", "1")]`, "test:", "    echo ok"],
      [`line 2: recipe "test" attribute mentions ${target}`],
    ],
    [
      "multi-line attribute",
      ["[env(", `    "${target}", "1")]`, "test:", "    echo ok"],
      [`line 2: recipe "test" attribute mentions ${target}`],
    ],
    ["header parameter", [`test $${target}="1":`, "    echo ok"], [`line 1: recipe "test" header mentions ${target}`]],
    ["pwsh $env:", ["test:", `    $env:${target} = "1"`], [`line 2: recipe "test" body mentions ${target}`]],
    ["pwsh Set-Item", ["test:", `    Set-Item Env:${target} 1`], [`line 2: recipe "test" body mentions ${target}`]],
    ["sh assignment", ["test:", `    ${target}=1 dotnet test`], [`line 2: recipe "test" body mentions ${target}`]],
    [
      "second platform variant",
      ["[windows]", "test:", "    echo win", "[unix]", "test:", `    ${target}=1 echo unix`],
      [`line 6: recipe "test" body mentions ${target}`],
    ],
    [
      "name split by a continuation",
      ["test:", "    GSHARP_CUDA_\\", "    TRAP_TESTS=1 dotnet test"],
      [`line 2: recipe "test" body mentions ${target}`],
    ],
    ["prior dependency", ["test: trap", "    echo ok", ...trapRecipe], [`line 4: ${trapHit}`]],
    ["dependency with an argument", ['test: (trap "x")', "    echo ok", ...trapRecipe], [`line 4: ${trapHit}`]],
    ["subsequent dependency", ["test: && trap", "    echo ok", ...trapRecipe], [`line 4: ${trapHit}`]],
    [
      "transitive dependency",
      ["test: mid", "    echo ok", "mid: trap", "    echo mid", ...trapRecipe],
      [`line 6: ${trapHit}`],
    ],
    [
      "attribute of a dependency",
      ["test: trap", "    echo ok", `[env("${target}", "1")]`, "trap:", "    echo ok"],
      [`line 3: recipe "trap" (run by a shared recipe) attribute mentions ${target}`],
    ],
    ["just_executable call", ["test:", "    {{just_executable()}} trap"], ['line 2: recipe "test" body runs just']],
    ["just call", ["test:", "    just trap"], ['line 2: recipe "test" body runs just']],
    ["just by path", ["test:", "    /usr/bin/just trap"], ['line 2: recipe "test" body runs just']],
    ["just.exe", ["test:", "    just.exe trap"], ['line 2: recipe "test" body runs just']],
    ["just by Windows path", ["test:", "    C:\\bin\\just trap"], ['line 2: recipe "test" body runs just']],
    ["just split by a continuation", ["test:", "    ju\\", "    st trap"], ['line 2: recipe "test" body runs just']],
    [
      "attached dotnet -e option",
      ["test:", `    dotnet test -e${target}=1`],
      [`line 2: recipe "test" body mentions ${target}`],
    ],
    ["dependency after a quoted #", ['test: (setup "a#b") trap', "    echo ok", ...trapRecipe], [`line 4: ${trapHit}`]],
    [
      "comment ending in a backslash",
      ["# C:\\tools\\", "test: trap", "    echo ok", ...trapRecipe],
      [`line 5: ${trapHit}`],
    ],
    [
      "just call in a dependency",
      ["test: other", "    echo ok", "other:", "    @just trap"],
      ['line 4: recipe "other" (run by a shared recipe) body runs just'],
    ],
  ];
  // Regular-expression characters in a name are literal
  const named = (lines: string[], name: string): string[] =>
    justfileReader.envExposures(lines.join(String.fromCharCode(10)), shared, [name]);
  assert.deepStrictEqual(named(["export AXB := 1"], "A.B"), [], "a dot in a name is not a wildcard");
  assert.deepStrictEqual(named(["export A.B := 1"], "A.B"), ["line 1: top-level mentions A.B"], "a dot in a name");
  assert.deepStrictEqual(named(["export F(X := 1"], "F(X"), ["line 1: top-level mentions F(X"], "a ( in a name");
  assert.deepStrictEqual(named(["export A-B := 1"], "A-B"), ["line 1: top-level mentions A-B"], "a - in a name");
  assert.deepStrictEqual(named(["export AB := 1"], "A-B"), [], "a - in a name is not a range");
  for (const [label, lines, expected] of unsafeCases) {
    assert.deepStrictEqual(find(lines), expected, label);
  }
}
