// Self-test of the dotnet plugin's `buildRoot` (memory-holder.ts): which worktree a job's dotnet command builds for, read
// from the command and the Directory.Build.targets above the built projects that defines the server key. The worktrees
// are made up in a temporary folder.

import * as fs from "node:fs";
import * as os from "node:os";
import * as path from "node:path";
import type { AssertModule } from "../../plugin-api.ts";
import { worktreeKey } from "../../system.ts";
import holder, { dotnetBuildRoot } from "./memory-holder.ts";

function touch(file: string, content = ""): void {
  fs.mkdirSync(path.dirname(file), { recursive: true });
  fs.writeFileSync(file, content);
}

/** A Directory.Build.targets that names the server's pipe from its own folder, as the repository's root file does. */
const DefinesKey =
  "<Project><PropertyGroup><_GSharpCompilerServerKey>x</_GSharpCompilerServerKey></PropertyGroup></Project>";
/** One that only imports the parent's, so that its folder is not the server's. */
const ImportsParent =
  "<Project><Import Project=\"$([MSBuild]::GetPathOfFileAbove('Directory.Build.targets', '$(MSBuildThisFileDirectory)../'))\" /></Project>";

/** The worktree a command builds for: the folder of the Directory.Build.targets above its projects, or undefined. */
export function checkDotnetBuildRoot(assert: AssertModule): void {
  const root = fs.mkdtempSync(path.join(os.tmpdir(), "job-queue-build-root-"));
  const link = path.join(root, "link-a");
  try {
    const a = path.join(root, "wt-a");
    const b = path.join(root, "wt-b");
    const loose = path.join(root, "loose");
    touch(path.join(a, "Directory.Build.targets"), DefinesKey);
    touch(path.join(a, "src", "App", "App.csproj"));
    touch(path.join(a, "App.slnx"));
    touch(path.join(b, "Directory.Build.targets"), DefinesKey);
    touch(path.join(b, "src", "Lib", "Lib.csproj"));
    touch(path.join(b, "probe", "probe.cs"));
    touch(path.join(b, "scratch", "inner", "Directory.Build.targets"), ImportsParent);
    touch(path.join(b, "scratch", "inner", "Inner.csproj"));
    touch(path.join(b, "own", "Directory.Build.targets"), DefinesKey);
    touch(path.join(b, "own", "Own.csproj"));
    touch(path.join(loose, "Loose.csproj"));
    touch(path.join(loose, "Directory.Build.targets"), ImportsParent);
    // git reports a worktree with links and junctions resolved (and short names expanded): so does the answer
    const resolved = (folder: string): string => worktreeKey(fs.realpathSync.native(folder));
    const keyA = resolved(a);
    const keyB = resolved(b);
    fs.symlinkSync(a, link, "junction");
    const q = (target: string): string => `"${target}"`;
    const rootOf = (command: string, cwd: string): string | undefined => dotnetBuildRoot(command, cwd);

    assert.strictEqual(rootOf("dotnet build", a), keyA, "no path: the directory it runs in");
    assert.strictEqual(rootOf("dotnet build", path.join(a, "src", "App")), keyA, "a folder below the root");
    assert.strictEqual(
      rootOf(`cd ${q(b)} && dotnet build`, a),
      keyB,
      "a cd into another worktree: the build is of that worktree",
    );
    assert.strictEqual(
      rootOf(`cd ${q(b)} && cd ${q(a)} && dotnet test`, loose),
      keyA,
      "the last cd before the step is the one that counts",
    );
    assert.strictEqual(rootOf(`dotnet test; cd ${q(b)}`, a), keyA, "a cd after the step does not move it");
    assert.strictEqual(
      rootOf(`Set-Location ${q(b)}; dotnet build -c Release`, a),
      keyB,
      "the PowerShell spelling of the cd",
    );
    assert.strictEqual(
      rootOf(`dotnet run ${q(path.join(b, "probe", "probe.cs"))}`, a),
      keyB,
      "a file-based app of another worktree, by its absolute path",
    );
    assert.strictEqual(
      rootOf(`dotnet run ${q(path.join(b, "probe", "probe.cs"))} -- ${q(path.join(a, "src"))}`, a),
      keyB,
      "what follows -- is the program's, not a project",
    );
    assert.strictEqual(
      rootOf("dotnet build --project ../wt-b/src/Lib/Lib.csproj", a),
      keyB,
      "--project with a path relative to the directory",
    );
    assert.strictEqual(rootOf("dotnet run --project=../wt-b/src/Lib", a), keyB, "--project=<folder>");
    assert.strictEqual(
      rootOf("dotnet run --project ../wt-b/src/New", a),
      keyB,
      "--project names its folder by position, though it is not there (yet)",
    );
    assert.strictEqual(
      rootOf("dotnet test --results-directory ../wt-b/src --logger trx", a),
      keyA,
      "the value of an option is no project, though it is a folder that exists",
    );
    assert.strictEqual(rootOf("dotnet publish -o ../wt-b/src", a), keyA, "nor is the output folder");
    assert.strictEqual(
      rootOf("dotnet build ../wt-b/src/Lib/Lib.csproj -c Release", a),
      keyB,
      "a positional project, with options after it",
    );
    assert.strictEqual(
      rootOf(`cd ${q(b)} && dotnet build ../wt-a/src/App/App.csproj`, a),
      keyA,
      "a relative path is resolved against the cd target",
    );
    assert.strictEqual(
      rootOf(`dotnet build App.slnx -c Release --no-restore && dotnet test App.slnx --no-build --filter "Name~A"`, a),
      keyA,
      "a solution file; the values of options are no projects",
    );
    assert.strictEqual(
      rootOf(`dotnet build ${q(path.join(a, "src", "App", "App.csproj"))} | tee build.log`, b),
      keyA,
      "a pipe after the step",
    );
    assert.strictEqual(
      rootOf("dotnet build scratch/inner/Inner.csproj", b),
      keyB,
      "a nested Directory.Build.targets that does not define the server key is passed over",
    );
    assert.strictEqual(
      rootOf("dotnet build own/Own.csproj", b),
      resolved(path.join(b, "own")),
      "one that defines it is the server's root",
    );
    assert.strictEqual(
      rootOf("dotnet build -c Release", loose) ?? "none",
      "none",
      "no Directory.Build.targets that defines the server key above the project",
    );
    assert.strictEqual(rootOf("dotnet build", link), keyA, "a junction to a worktree: the folder git reports");
    assert.strictEqual(
      rootOf(`cd ${q(link)} && dotnet build`, b),
      keyA,
      "a cd into a junction answers with the resolved folder",
    );
    for (const option of [
      "--source",
      "--packages",
      "--coverage-output",
      "--configfile",
      "--launch-profile",
      "-lp",
      "--version-suffix",
    ]) {
      assert.strictEqual(
        rootOf(`dotnet build ${option} ../wt-b/src`, a),
        keyA,
        `the value of ${option} is no project, though it is a folder that exists`,
      );
    }
    assert.strictEqual(
      rootOf("dotnet run ../wt-b/src/Lib", a),
      keyA,
      "after dotnet run a folder is an argument of the app; only --project names one",
    );
    assert.strictEqual(
      rootOf("dotnet run ../wt-b/src/Lib/Lib.csproj", a),
      keyB,
      "while a project file after dotnet run is read as one",
    );
    if (process.platform === "win32") {
      // Git Bash spells C:\x as /c/x; the same folder
      const drive = /^([A-Za-z]):[\\/](.*)$/.exec(b);
      assert.ok(drive !== null, "the temporary folder has a drive letter");
      const bashPath = `/${(drive?.[1] ?? "").toLowerCase()}/${(drive?.[2] ?? "").split("\\").join("/")}`;
      assert.strictEqual(rootOf(`cd ${bashPath} && dotnet build`, a), keyB, "a Git Bash path in a cd");
      assert.strictEqual(
        rootOf(`dotnet run ${bashPath}/probe/probe.cs`, a),
        keyB,
        "a Git Bash path to a file-based app",
      );
    }

    // What says nothing: scripts, other dotnet verbs, projects of two roots, a command that cannot be read
    for (const command of [
      "bash x.sh",
      "node mutants.js",
      "dotnet restore",
      "dotnet tool run x",
      "dotnet --info",
      "just test",
      `dotnet build ${q(path.join(a, "src", "App", "App.csproj"))} ${q(path.join(b, "src", "Lib", "Lib.csproj"))}`,
      `dotnet build ${q(path.join(a, "src", "App", "App.csproj"))} && dotnet test ${q(path.join(b, "src", "Lib"))}`,
      "dotnet build $(pwd)",
      `cd && dotnet build`,
      `cd ~/x && dotnet build`,
      `cd - && dotnet build`,
      `cd ${q(b)} && cd && dotnet build`,
      `dotnet build "$PROJECT/x.csproj"`,
      `cd $HOME/x && dotnet build`,
      "",
    ]) {
      assert.strictEqual(rootOf(command, a) ?? "none", "none", `no root from: ${command}`);
    }
    assert.strictEqual(rootOf("dotnet build", "") ?? "none", "none", "no directory: nothing to resolve from");

    assert.strictEqual(holder.buildRoot, dotnetBuildRoot, "the holder offers it");
  } finally {
    // The junction first: the removal of the folder must not walk into the worktree it points to
    try {
      fs.unlinkSync(link);
    } catch {
      // never made (an earlier step failed), or already gone
    }
    fs.rmSync(root, { recursive: true, force: true });
  }
}
