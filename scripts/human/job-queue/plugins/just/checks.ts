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

/** Verifies envExposures on clean justfiles, top-level/recipe/attribute/setting exposures, and case-insensitivity. */
function checkJustfileEnvExposures(assert: AssertModule): void {
  const target = "GSHARP_CUDA_TRAP_TESTS";
  const shared = ["test", "test-differential-cuda"];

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
  ].join("\r\n");
  assert.deepStrictEqual(justfileReader.envExposures(clean, shared, [target]), [], "clean justfile has no exposures");

  const unsafeCases: readonly [string, string[], string[], string][] = [
    ["top-level export", [`export ${target} := "1"`, "test:", "    echo ok"], shared, target],
    ["top-level lowercase export", [`export ${target.toLowerCase()} := "1"`, "test:", "    echo ok"], shared, target],
    ["top-level set export", ["set export", "OTHER := '1'", "test:", "    echo ok"], shared, target],
    ["top-level set dotenv-load", ["set dotenv-load", "test:", "    echo ok"], shared, target],
    ["top-level set dotenv-filename", ['set dotenv-filename := ".env"', "test:", "    echo ok"], shared, target],
    ["top-level set dotenv-path", ['set dotenv-path := ".env"', "test:", "    echo ok"], shared, target],
    ["top-level set dotenv-required", ["set dotenv-required", "test:", "    echo ok"], shared, target],
    ["shared recipe attribute", [`[env("${target}", "1")]`, "test:", "    echo ok"], shared, target],
    [
      "stacked shared recipe attributes",
      ["[windows]", `[env("${target}", "1")]`, "test:", "    echo ok"],
      shared,
      target,
    ],
    ["shared recipe header param", [`test $${target}="1":`, "    echo ok"], shared, target],
    ["shared recipe pwsh $env:", ["test:", `    $env:${target} = "1"`], shared, target],
    ["shared recipe pwsh Set-Item", ["test:", `    Set-Item Env:${target} 1`], shared, target],
    ["shared recipe sh assignment", ["test:", `    ${target}=1 dotnet test`], shared, target],
    [
      "second platform variant body",
      ["[windows]", "test:", "    echo win", "[unix]", "test:", `    ${target}=1 echo unix`],
      shared,
      target,
    ],
  ];
  for (const [label, lines, recipes, varName] of unsafeCases) {
    const findings = justfileReader.envExposures(lines.join("\n"), recipes, [varName]);
    assert.ok(findings.length > 0, `${label}: expected at least one finding`);
  }
}
