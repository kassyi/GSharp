'use strict';

// Hook rule, options validation, and justfile rewrite checks for the built-in just plugin.
//
// Usage: invoked by `node scripts/agent/check-queued-command.js --self-test`.

const fs = require('node:fs');
const os = require('node:os');
const path = require('node:path');
const justPlugin = require('./hook-rules.js');
const {
  DryRunTimeoutMs,
  expandsInShell,
  findJustfile,
  optionWords,
  queueLinesMayShareGpu,
  queuesEveryLine,
  recipeQueue,
  runJustDryRun,
  wordFitsParameter,
} = require('./justfile.js');

const DefaultOptions = {
  hookRecipes: '^(test\\S*|coverage-diff|fuzz-\\S+|mutate|long-checks|bench\\S*|doctest)$',
  hookDryRunRecipes: '^(mutate|long-checks)$',
};

const Templates = {
  runsBash: [
    '{B}',
    'cd x && {B}',
    'ls | {B}',
    '{B} 2>&1 | tail -5',
    'FOO=1 BAR="a b" {B}',
    'LD_PRELOAD=$(g++ -print-file-name=libasan.so) {B}',
    'timeout -s INT 600 {B}',
    'nohup {B} &',
    '( {B} )',
    'time ({B})',
    'if true; then\n  {B}\nfi',
    'for i in 1 2; do {B}; done',
    'f(){ {B}; }; f',
    'x=$({B})',
    'echo "$({B})"',
    'bash -lc "{B}"',
    'bash -c "echo \\"a\\"; {B}"',
    'cmd /c "{B}"',
    'wsl -- bash -lc "{B}"',
    '"$CS" --log-file "a b" {B}',
    'cat <<EOF\ntext\nEOF\n{B}',
    'echo a \\\n  && {B}',
    'git status && {B}',
  ],
  runsPwsh: [
    '{B}',
    'Set-Location "tmp\\"; {B}',
    '$out = {B}',
    '$o = ( {B} )',
    '$r = @({B})',
    'Write-Output "$({B})"',
    'if ($true) { {B} }',
    '1..2 | ForEach-Object { {B} }',
    '& {B}',
    'pwsh -NoProfile -Command "{B}"',
    'pwsh -Command "Write-Output `"a`"; {B}"',
    'cmd.exe /c "{B}"',
    "$b = @'\ntext\n'@\n{B}",
  ],
  namesBash: [
    'echo "{B}"',
    'git commit -m "run {B} first"',
    'git commit -m "$(cat <<\'EOF\'\nfix: run {B} first\nEOF\n)"',
    'grep -n "{B}" justfile',
    "cat > notes.md <<'EOF'\n{B}\nEOF",
    'ls # see; {B}',
    'echo "x\\"; {B}"',
    'msg="{B}"; echo "$msg"',
  ],
  namesPwsh: [
    'Write-Output "{B}"',
    "gh pr comment 1 --body @'\nIt's fine. Ran {B}.\n'@",
    'Select-String -Path justfile -Pattern "{B}"',
    'Get-ChildItem # see; {B}',
    '$msg = "{B}"; Write-Output $msg',
    'Test-Path "src\\x\\"; Write-Output "fix; {B}"',
  ],
};

function fillTemplate(template, build) {
  const before = template.slice(0, template.indexOf('{B}'));
  const single = (before.match(/'/g) || []).length % 2 === 1;
  const double = !single && (before.match(/"/g) || []).length % 2 === 1;
  const replaced = single ? build.replace(/'/g, '') : double ? build.replace(/"/g, "'") : build;
  return template.split('{B}').join(replaced);
}

function withJustConfig(fn, options = DefaultOptions) {
  const tmpDir = fs.mkdtempSync(path.join(os.tmpdir(), 'cqc-just-'));
  try {
    const configPath = path.join(tmpDir, 'job-queue.config.json');
    fs.writeFileSync(
      configPath,
      JSON.stringify({
        version: 1,
        entry: 'scripts/human/job-queue.js',
        plugins: [{ name: 'just', options }],
      }),
    );
    fs.writeFileSync(
      path.join(tmpDir, 'justfile'),
      [
        'queue := "node scripts/human/job-queue.js run"',
        '',
        // Each of these has a plain line before its queue line, so none queues itself in every line
        'test *args:',
        '  @echo test',
        '  {{queue}} --gpu -- dotnet test {{args}}',
        '',
        'test-differential-cpu *args:',
        '  @echo test',
        '  {{queue}} -- dotnet test Cpu {{args}}',
        '',
        'fuzz-diff *args:',
        '  @echo fuzz',
        '  {{queue}} --weight 2 -- node scripts/human/fuzz-differential.js {{args}}',
        '',
        'test-category category:',
        '  @echo test',
        '  {{queue}} --gpu-exclusive -- dotnet test {{category}}',
        '',
        'test-memory project:',
        '  node scripts/human/test-memory.js {{project}}',
        '',
        'mutate phase="compiler":',
        '  @echo mutate',
        '  {{queue}} {{if phase == "compiler-cuda" { "--gpu" } else if phase == "exclusive" { "--gpu-exclusive" } else { "" }}} -- node scripts/human/mutate.js',
        '',
        // Recipes for the "queues itself in every line" rule
        'test-x *args:',
        '  {{queue}} --gpu-exclusive -- dotnet test A {{args}}',
        '',
        'test-cont *args:',
        '  @{{queue}} --gpu -- dotnet test A \\',
        '      --filter X {{args}}',
        '  -{{queue}} -- node scripts/human/fuzz-differential.js',
        '',
        'test-note:',
        '  # runs nothing',
        '  {{queue}} -- dotnet test A',
        '',
        'test-mixed *args:',
        '  dotnet restore',
        '  {{queue}} --gpu-exclusive -- dotnet test A {{args}}',
        '',
        'test-shell:',
        '  if true; then {{queue}} -- dotnet test A; fi',
        '',
        'test-dep-ok: test-x',
        '  {{queue}} -- dotnet test B',
        '',
        'test-dep-plain: test-mixed',
        '  {{queue}} -- dotnet test B',
        '',
        'test-dep-only: test-x',
        '',
        'test-no-separator:',
        '  {{queue}} dotnet test A',
        '',
        'test-empty:',
        '',
        // Arguments and command lines of the queue call: what an argument or a line may do outside the queue
        'test-filter filter="" *args:',
        '  {{queue}} -- dotnet test A --filter "{{filter}}" {{args}}',
        '',
        'test-single name:',
        "  {{queue}} -- node x.js --name '{{name}}'",
        '',
        'test-redirect:',
        '  {{queue}} -- dotnet test A > tmp/o.log 2>&1',
        '',
        'test-quoted-and:',
        '  {{queue}} -- node a.js "x && y; z | w"',
        '',
        'test-cont-ok name:',
        '  {{queue}} {{ if name =~ "Cuda" { "--gpu-exclusive" } else { "" } }} -- \\',
        '      node x.js {{name}}',
        '',
        'bench-compare base="main":',
        '  {{queue}} -- node x.js {{base}}',
        '',
        'test-since since="":',
        `  {{queue}} -- node x.js {{ if since == "" { "" } else { '--since "' + since + '"' } }}`,
        '',
        'test-replace *args:',
        '  {{queue}} -- node x.js {{ replace(args, "a", "b") }}',
        '',
        'test-and:',
        '  {{queue}} -- dotnet test A && dotnet build B',
        '',
        'test-semi:',
        '  {{queue}} -- dotnet test A; dotnet build B',
        '',
        'test-pipe:',
        '  {{queue}} -- dotnet test A | tee out.log',
        '',
        'test-bg:',
        '  {{queue}} -- dotnet test A &',
        '',
        'test-cont-and:',
        '  {{queue}} -- dotnet test A \\',
        '      && dotnet build B',
        '',
      ].join('\n'),
    );
    return fn(fs.realpathSync.native(configPath), fs.realpathSync.native(tmpDir));
  } finally {
    fs.rmSync(tmpDir, { recursive: true, force: true });
  }
}

function checks(assert, { createEngine }) {
  assert.deepStrictEqual(justPlugin.runnerTargets, ['just'], 'just runnerTargets');

  // Strict options validation (direct and through createEngine)
  assert.throws(() => justPlugin.validateOptions(undefined), /just plugin options must be an object/);
  assert.throws(() => justPlugin.validateOptions({ hookDryRunRecipes: '^a$' }), /hookRecipes/);
  assert.throws(() => justPlugin.validateOptions({ hookRecipes: 123, hookDryRunRecipes: '^a$' }), /hookRecipes/);
  assert.throws(() => justPlugin.validateOptions({ hookRecipes: '[', hookDryRunRecipes: '^a$' }), /hookRecipes/);
  assert.throws(() => justPlugin.validateOptions({ hookRecipes: '^a$' }), /hookDryRunRecipes/);
  assert.throws(() => justPlugin.validateOptions({ hookRecipes: '^a$', hookDryRunRecipes: '' }), /hookDryRunRecipes/);
  assert.throws(() => justPlugin.validateOptions({ hookRecipes: '^a$', hookDryRunRecipes: '(' }), /hookDryRunRecipes/);

  withJustConfig((configPath) => {
    assert.throws(
      () => createEngine({ configPath, tolerant: false }),
      /hookRecipes/,
      'createEngine strict rejects numeric hookRecipes',
    );
  }, { hookRecipes: 123, hookDryRunRecipes: '^mutate$' });

  withJustConfig((configPath, tmpDir) => {
    const engine = createEngine({ configPath, tolerant: false });
    // The commands run in the folder of the fixture justfile, as the hook payload's cwd says
    const check = (command, kind) => engine.check(command, kind, { cwd: tmpDir });
    const checkDetailed = (command, kind) => engine.checkDetailed(command, kind, { cwd: tmpDir });

    const denied = [
      'just test --filter Foo > tmp/log.txt 2>&1',
      'just test-category Runtime',
      'just -f justfile test',
      'bash -c "cd x && just test"',
      'just args="a b" test',
      '(just test)',
      'just coverage-diff',
      'just long-checks',
      'just bench',
      'just bench-x',
      'just doctest',
      '"$X/just" test',
    ];
    for (const command of denied) {
      assert.notDeepStrictEqual(check(command), [], `just should deny: ${command}`);
    }

    const allowed = [
      'gh issue create --body "just test fails"',
      'just env-info',
      'just --list',
      'just --dry-run coverage-diff',
      'just long-checks --dry-run',
      'just --show bench',
      'just --dry-run bench-x',
      'just --dry-run doctest',
    ];
    for (const command of allowed) {
      assert.deepStrictEqual(check(command), [], `just should allow: ${command}`);
    }

    assert.notDeepStrictEqual(check('$res = just test', 'pwsh'), [], 'just pwsh: $res = just test');
    assert.notDeepStrictEqual(check('$o = (just test)', 'pwsh'), [], 'just pwsh: $o = (just test)');
    assert.notDeepStrictEqual(check('just profile=cpu fuzz-diff'), [], 'just variable before the recipe');

    const builds = ['just test', 'just -f justfile test-category Runtime'];
    for (const build of builds) {
      for (const t of Templates.runsBash) {
        const command = fillTemplate(t, build);
        assert.notDeepStrictEqual(check(command, 'bash'), [], `just form deny bash: ${command}`);
      }
      for (const t of Templates.runsPwsh) {
        const command = fillTemplate(t, build);
        assert.notDeepStrictEqual(check(command, 'pwsh'), [], `just form deny pwsh: ${command}`);
      }
      for (const t of Templates.namesBash) {
        const command = fillTemplate(t, build);
        assert.deepStrictEqual(check(command, 'bash'), [], `just form allow bash: ${command}`);
      }
      for (const t of Templates.namesPwsh) {
        const command = fillTemplate(t, build);
        assert.deepStrictEqual(check(command, 'pwsh'), [], `just form allow pwsh: ${command}`);
      }
    }

    assert.deepStrictEqual(
      checkDetailed('just test-category Runtime', 'bash'),
      [{ tool: 'just', verb: 'test-category', text: 'just test-category' }],
      'just checkDetailed test-category',
    );
    assert.deepStrictEqual(
      checkDetailed('valgrind just test', 'bash'),
      [{ tool: 'just', verb: 'test', text: 'just test' }],
      'just checkDetailed valgrind',
    );

    // A recipe that queues itself in every command line runs as written, so the queue splits its build before the
    // GPU turn; a recipe with another line, a dependency with another line or no body line keeps its rewrite
    const selfQueueing = [
      'just test-filter "Name~A|Name~B"',
      'just test-filter "A&B"',
      'just test-filter "" --no-build',
      'just test-filter x --no-build --verbosity=minimal',
      'just test-filter "FullyQualifiedName~A|Name~B"',
      'just test-single Name~A',
      'just test-since 2026-01-01',
      'just test-since',
      'just test-redirect',
      'just test-quoted-and',
      'just test-cont-ok x',
      'env FOO=1 just test-x',
      'just test-x',
      'just test-x --filter "Name~A" > tmp/log.txt 2>&1',
      'just test-cont',
      'just test-note',
      'just test-dep-ok',
      'just test-x | tail -5',
      'just test-x && just test-cont',
      'timeout 600 just test-x',
      'FOO=1 just test-x',
      'git status && just test-x',
      'just --dry-run test-mixed',
    ];
    for (const command of selfQueueing) {
      assert.deepStrictEqual(check(command), [], `just self-queueing allowed: ${command}`);
    }
    assert.deepStrictEqual(check('just test-x', 'pwsh'), [], 'just self-queueing allowed: pwsh');
    assert.deepStrictEqual(check('just test-x', 'cmd'), [], 'just self-queueing allowed: cmd');
    const stillDenied = [
      // an argument that would end the command the queue was given, in the line of the recipe
      'just test-x "; dotnet build Henicos.slnx"',
      "just test-x '&& dotnet build x'",
      'just test-x "A|B"',
      "just test-x '$(x)'",
      'just test-x \'a`b\'',
      'just test-x "a > b"',
      "just test-x '\"a'",
      "just test-x 'x\\'",
      `just test-filter 'a"b'`,
      "just test-filter 'a$b'",
      'just test-filter \'a`b\'',
      "just test-filter 'x\\'",
      `just test-filter "" '; echo'`,
      `just test-single "a'b"`,
      'just test-cont-ok "x; dotnet build y"',
      // moved from the allowed list: an argument that is not one plain token or one whole quoted string of plain
      // characters, or that stands in a placement where spaces and | & ( ) ! * are not safe
      `just test-filter x '--filter "A|B"'`,
      'just test-single "A;B"',
      "just test-single 'A;B'",
      "just test-single 'a b'",
      'just test-single "a b"',
      'just test-since "a b"',
      `just test-since 'a" ; dotnet build X ; "'`,
      'just test-filter "Name~A" "x y"',
      'just test-x "a b"',
      // more arguments than parameters: just runs the rest as recipes of their own
      'just test-single a test-x',
      'just test-single a b',
      'just test-since a b',
      // escapes, backticks, a pwsh \" and typographic quotes in an argument; a word that is not one whole string
      'just test-x a\\;dotnet\\ build',
      'just test-x a\\ b',
      'just test-filter "a\\"; dotnet build X; \\""',
      'just test-filter "a\\"b"',
      'just test-x a"b"',
      'just test-x "a"b',
      "just test-x 'a'b",
      'just test-x \u201Ca;b\u201D',
      'just test-x \u2018a\u2019',
      'just test-x @x',
      'just test-x --%',
      'just test-x %E%',
      'just test-filter "@x"',
      'just test-filter "\u201Ca b\u201D"',
      'just test-filter "a\nb"',
      'just test-x a<b',
      'just test-x a>b',
      'just test-x $HOME',
      'just test-x "$HOME"',
      'just test-filter "$HOME"',
      'just test-filter "a;b"',
      'just test-filter "a<b"',
      'just test-filter "a>b"',
      // a parameter that goes through a function
      'just test-replace a',
      // a line that runs more than the one command the queue was given
      'just test-and',
      'just test-semi',
      'just test-pipe',
      'just test-bg',
      'just test-cont-and',
      // a JUST_* setting, a change of directory by the launch prefix or by builtin / command
      'JUST_JUSTFILE=x just test-x',
      'FOO=1 JUST_JUSTFILE=x just test-x',
      'export JUST_JUSTFILE=x && just test-x',
      'env -C elsewhere just test-x',
      'env --chdir=elsewhere just test-x',
      'builtin cd elsewhere && just test-x',
      'command cd elsewhere && just test-x',
      'just test-mixed',
      'just test-shell',
      'just test-dep-plain',
      'just test-dep-only',
      'just test-no-separator',
      'just test-empty',
      'just test-undefined',
      'just test-x && just test-mixed',
      'cd elsewhere && just test-x',
      'cd elsewhere; just test-x',
      'git status && cd elsewhere && just test-x',
      'pushd elsewhere && just test-x',
      '(cd elsewhere && just test-x)',
      'cd elsewhere && bash -c "just test-x"',
      'bash -c "cd elsewhere && just test-x"',
      'just -f justfile test-x',
      'just --justfile other/justfile test-x',
      'just -d other test-x',
      'just --set queue echo test-x',
      'just queue=echo test-x',
      'just --dry-run=false test-x',
    ];
    for (const command of stillDenied) {
      assert.notDeepStrictEqual(check(command), [], `just still denied: ${command}`);
    }
    // pwsh: a backtick is its escape, \" does not close a string, a typographic quote can close one
    for (const command of [
      'just test-x a`;x',
      // splatting and the stop-parsing token: the words that reach just are not the ones that were written
      "$x = ';', 'dotnet', 'build'; just test-x @x",
      "$env:E='; dotnet build'; just test-x --% %E%",
      'just test-x --%',
      'just test-x "--%"',
      'just test-x %E%',
      'just test-x @x',
      'just test-x "a`";x"',
      'just test-filter "a\\"; dotnet build X; \\""',
      'just test-x \u201Ca;b\u201D',
      "just test-x 'a\u2019; dotnet build X; \u2018'",
    ]) {
      assert.notDeepStrictEqual(check(command, 'pwsh'), [], `just still denied (pwsh): ${command}`);
    }
    assert.deepStrictEqual(check('just test-filter "Name~A|Name~B"', 'pwsh'), [], 'just allowed (pwsh): quoted filter');
    assert.notDeepStrictEqual(check('Set-Location elsewhere; just test-x', 'pwsh'), [], 'just after Set-Location (pwsh)');
    assert.notDeepStrictEqual(check('cd elsewhere && just test-x', 'pwsh'), [], 'just after cd (pwsh)');
    assert.notDeepStrictEqual(check('$env:JUST_JUSTFILE="x"; just test-x', 'pwsh'), [], 'just after a JUST_ setting (pwsh)');

    // The justfile is the one that just runs from the directory of the command: the nearest one, upwards
    const queued = 'queue := "node scripts/human/job-queue.js run"\n';
    const folder = (files) => {
      const dir = fs.mkdtempSync(path.join(os.tmpdir(), 'cqc-just-cwd-'));
      for (const [name, text] of Object.entries(files)) {
        fs.writeFileSync(path.join(dir, name), text);
      }
      return dir;
    };
    const nested = path.join(tmpDir, 'sub', 'deep');
    fs.mkdirSync(nested, { recursive: true });
    const cwdFolders = [
      folder({ justfile: `${queued}test-x:\n  dotnet test A\n` }),
      folder({ justfile: 'test-x:\n  node scripts/human/job-queue.js run -- dotnet test A\n' }),
      folder({ justfile: `${queued}test-x:\n  {{queue}} -- dotnet test A\n`, '.justfile': 'a:\n  echo\n' }),
      folder({}),
    ];
    try {
      const inCwd = (command, dir) => engine.check(command, 'bash', { cwd: dir });
      assert.deepStrictEqual(inCwd('just test-x', nested), [], 'a subfolder uses the justfile above it');
      assert.deepStrictEqual(inCwd('just test-x', tmpDir), [], 'the folder of the justfile');
      assert.notDeepStrictEqual(inCwd('just test-x', cwdFolders[0]), [], 'a justfile whose recipe is plain is not allowed');
      assert.notDeepStrictEqual(inCwd('just test-x', cwdFolders[1]), [], 'a justfile without the queue variable');
      assert.notDeepStrictEqual(inCwd('just test-x', cwdFolders[2]), [], 'two justfiles in one folder: just refuses');
      assert.notDeepStrictEqual(inCwd('just test-x', cwdFolders[3]), [], 'no justfile at all');
      // B: a single leading `cd <plain word> &&` to an existing folder: the justfile is the one found from there
      const upper = path.dirname(tmpDir);
      const here = path.basename(tmpDir);
      const plainFolder = path.basename(cwdFolders[0]);
      const queueRun = 'node scripts/human/job-queue.js run';
      for (const command of [`cd ${here} && just test-x`, `cd ${here}/sub/deep && just test-x`, `cd ${here} && just test-filter "Name~A|Name~B"`]) {
        assert.deepStrictEqual(inCwd(command, upper), [], `B: allowed as written: ${command}`);
      }
      for (const command of [
        `cd ${plainFolder} && just test-x`, // the justfile there has a plain recipe: today's behavior
        `cd ${here} && just test-x ';b'`,
        'cd nowhere-xyz && just test-x',
        `cd ${here} && cd sub && just test-x`,
        `cd ${here}; just test-x`,
        `cd ${here} || just test-x`,
        `cd -P ${here} && just test-x`,
        `cd ${here} sub && just test-x`,
        `cd ~ && just test-x`,
        `git status && cd ${here} && just test-x`,
        `cd ${here} && JUST_JUSTFILE=x just test-x`,
        `cd ${here} && env -C elsewhere just test-x`,
        `cd ${here} && bash -c "cd elsewhere && just test-x"`,
      ]) {
        assert.notDeepStrictEqual(inCwd(command, upper), [], `B: still denied: ${command}`);
      }
      // `run -- "cd <dir> && just <recipe that queues itself>"` is as wrong as without the cd
      for (const command of [
        `${queueRun} -- "cd ${here} && just test-x"`,
        `${queueRun} --gpu -- "cd ${here} && just test-x --no-build"`,
        `cd ${here} && ${queueRun} -- "just test-x"`,
      ]) {
        assert.notDeepStrictEqual(inCwd(command, upper), [], `B: run -- cd && just <self-queueing> is denied: ${command}`);
      }
      for (const command of [
        `${queueRun} -- "cd ${plainFolder} && just test-x"`,
        `${queueRun} -- "cd nowhere-xyz && just test-x"`,
        `${queueRun} -- "cd ${here} && dotnet test A"`,
      ]) {
        assert.deepStrictEqual(inCwd(command, upper), [], `B: run -- cd && <not a self-queueing call> stays allowed: ${command}`);
      }
      assert.strictEqual(findJustfile(nested), path.join(tmpDir, 'justfile'), 'findJustfile climbs to the parent');
      assert.strictEqual(findJustfile(cwdFolders[2]), null, 'findJustfile: two candidates are none');
      fs.renameSync(path.join(cwdFolders[0], 'justfile'), path.join(cwdFolders[0], 'Justfile'));
      assert.strictEqual(path.basename(findJustfile(cwdFolders[0])), 'Justfile', 'findJustfile ignores the case');
      fs.renameSync(path.join(cwdFolders[0], 'Justfile'), path.join(cwdFolders[0], '.justfile'));
      assert.strictEqual(path.basename(findJustfile(cwdFolders[0])), '.justfile', 'findJustfile takes .justfile');
      // The rewrite reads the same file: from a subfolder it finds the justfile above it
      assert.deepStrictEqual(
        recipeQueue('test-x', nested, 'scripts/human/job-queue.js'),
        { gpu: true, gpuExclusive: true, options: [] },
        'recipeQueue searches upwards like just',
      );
    } finally {
      cwdFolders.forEach((dir) => fs.rmSync(dir, { recursive: true, force: true }));
    }
    assert.deepStrictEqual(
      checkDetailed('just test-mixed', 'bash'),
      [{ tool: 'just', verb: 'test-mixed', text: 'just test-mixed' }],
      'just checkDetailed of a recipe with a plain line',
    );
    assert.deepStrictEqual(
      queuesEveryLine(fs.readFileSync(path.join(tmpDir, 'justfile'), 'utf8'), 'test-x', 'scripts/human/job-queue.js'),
      true,
      'queuesEveryLine on the fixture',
    );
    // Justfiles just itself would refuse (or that hide the variable), so they are not run: the text is judged directly
    const queueVariable = 'queue := "node scripts/human/job-queue.js run"\n';
    const judged = (text, recipe) => queuesEveryLine(queueVariable + text, recipe, 'scripts/human/job-queue.js');
    assert.strictEqual(judged('test-x:\n  {{queue}} -- a\n', 'test-x'), true, 'queuesEveryLine: the plain case');
    assert.strictEqual(
      queuesEveryLine('test-x:\n  {{queue}} -- a\n', 'test-x', 'scripts/human/job-queue.js'),
      false,
      'queuesEveryLine needs the queue variable',
    );
    assert.strictEqual(judged('test-x queue:\n  {{queue}} -- a\n', 'test-x'), false, 'a parameter hides the queue');
    assert.strictEqual(judged('test-x: gone\n  {{queue}} -- a\n', 'test-x'), false, 'a dependency it cannot read');
    assert.strictEqual(judged('test-x:\n  {{queue}} a\n', 'test-x'), false, 'no -- after the queue');
    assert.strictEqual(judged('test-x:\n  #!/bin/sh\n  {{queue}} -- a\n', 'test-x'), false, 'a shebang line');
    for (const [line, expected] of [
      ['{{queue}} -- dotnet test A && dotnet build B', false],
      ['{{queue}} -- a; dotnet build B', false],
      ['{{queue}} -- a || b', false],
      ['{{queue}} -- a | b', false],
      ['{{queue}} -- a &', false],
      ['{{queue}} -- a `b`', false],
      ['{{queue}} -- a $(b)', false],
      ['{{queue}} -- a \\\n      && dotnet build B', false],
      ['{{queue}} -- a \\\n      b', true],
      ['{{queue}} -- a > o.log 2>&1', true],
      ['{{queue}} -- a &> o.log', true],
      ['{{queue}} -- a "x && y; z | w"', true],
      ["{{queue}} -- a 'x && y'", true],
      ['{{queue}} -- a \\; b', false], // was true: no backslash after the separator (PowerShell has no such escape)
      ['{{queue}} -- a "x\\"y"', false],
      ['{{queue}} -- a \\', false],
      ['{{queue}} {{ if x { "--gpu" } else { "" } }} -- a', true],
      ['{{queue}} -- a --filter "{{ if f == "" { "" } else { "&(" + f + ")" } }}"', true],
    ]) {
      assert.strictEqual(judged(`test-x f="":\n  ${line}\n`, 'test-x'), expected, `queuesEveryLine line: ${line}`);
    }
    // An argument is judged where the recipe puts its parameter
    const argumentCases = [
      // words are the raw words of the command: a plain token, or one whole quoted string
      ['test-x *args:\n  {{queue}} -- a {{args}}\n', ['--filter "A|B"'], false], // was true: one word with a quote in it
      ['test-x *args:\n  {{queue}} -- a {{args}}\n', ['--filter', '"A|B"'], false],
      ['test-x *args:\n  {{queue}} -- a {{args}}\n', ['--filter', '"Name~A"', 'x=1', 'a/b.cs'], true],
      ['test-x *args:\n  {{queue}} -- a {{args}}\n', ['A|B'], false],
      ['test-x *args:\n  {{queue}} -- a {{args}}\n', ['x', '; b'], false],
      ['test-x f:\n  {{queue}} -- a "{{f}}"\n', ['A|B&C'], false], // was true: unquoted in the command
      ['test-x f:\n  {{queue}} -- a "{{f}}"\n', ['"A|B&C"'], true],
      ['test-x f:\n  {{queue}} -- a "{{f}}"\n', ["'A b(!)*'"], true],
      ['test-x f:\n  {{queue}} -- a "{{f}}"\n', ['A"; b; "'], false],
      ['test-x f:\n  {{queue}} -- a "{{f}}"\n', ['$HOME'], false],
      ['test-x f:\n  {{queue}} -- a "{{f}}"\n', ['"$HOME"'], false],
      ['test-x f:\n  {{queue}} -- a "{{f}}"\n', ['"a;b"'], false],
      ["test-x f:\n  {{queue}} -- a '{{f}}'\n", ['A;B'], false], // was true
      ["test-x f:\n  {{queue}} -- a '{{f}}'\n", ["'A;B'"], false],
      ["test-x f:\n  {{queue}} -- a '{{f}}'\n", ['"A|B"'], false],
      ["test-x f:\n  {{queue}} -- a '{{f}}'\n", ['"AB"', ], true],
      ["test-x f:\n  {{queue}} -- a '{{f}}'\n", ["A'; b; '"], false],
      ['test-x f:\n  {{queue}} -- a {{f}} "{{f}}"\n', ['"A|B"'], false],
      ['test-x f:\n  {{queue}} -- a {{f}} "{{f}}"\n', ['AB'], true],
      ['test-x f:\n  {{queue}} -- a\n', ['A;B'], false], // was true: the word itself is not plain
      ['test-x f:\n  {{queue}} -- a\n', ['AB'], true],
      // inside quotes `!` and `*` are plain in every placement (a documented call: -m "**/Layout/**/*.cs")
      ['test-x *args:\n  {{queue}} -- a {{args}}\n', ['--filter', '"Category!=GpuExecution"', '-m', '"**/Layout/**/*.cs"'], true],
      ["test-x *args:\n  {{queue}} -- a {{args}}\n", ["'a!b*'"], true],
      ['test-x *args:\n  {{queue}} -- a {{args}}\n', ['a!b'], false], // not in quotes: not a plain token
      ['test-x *args:\n  {{queue}} -- a {{args}}\n', ['"a b*"'], false], // a space still needs the double-quoted placement
      ["test-x f:\n  {{queue}} -- a '{{f}}'\n", ['"a!*"'], true],
      // more arguments than parameters
      ['test-x f:\n  {{queue}} -- a {{f}}\n', ['a', 'b'], false],
      ['test-x f g:\n  {{queue}} -- a {{f}} {{g}}\n', ['a', 'b', 'c'], false],
      ['test-x f g *h:\n  {{queue}} -- a {{f}} {{g}} {{h}}\n', ['a', 'b', 'c', 'd'], true],
      ['test-x f +g:\n  {{queue}} -- a {{f}} {{g}}\n', ['a', 'b', 'c'], true],
      ['test-x:\n  {{queue}} -- a\n', ['other'], false],
      // a parameter in an expression: dq-safe only when the expression just joins it into a double-quoted word
      ['test-x f="":\n  {{queue}} -- a "{{ if f == "" { "" } else { "&(" + f + ")" } }}"\n', ['"A|B"'], true],
      ['test-x f="":\n  {{queue}} -- a {{ if f == "" { "" } else { "&(" + f + ")" } }}\n', ['"A|B"'], false],
      ['test-x f="":\n  {{queue}} -- a "{{ if f == "" { "" } else { \'"\' + f } }}"\n', ['"A|B"'], false],
      ['test-x f="":\n  {{queue}} -- a {{ if f == "" { "" } else { \'--s "\' + f + \'"\' } }}\n', ['"A b"'], false],
      ['test-x f="":\n  {{queue}} -- a {{ if f == "" { "" } else { \'--s "\' + f + \'"\' } }}\n', ['2026-01-01'], true],
      // a parameter that goes through a function
      ['test-x f:\n  {{queue}} -- a {{ replace(f, "a", "b") }}\n', ['x'], false],
      ['test-x f:\n  {{queue}} -- a "{{ uppercase(f) }}"\n', ['x'], false],
      ['test-x f:\n  {{queue}} -- a {{ uppercase("y") }}\n', [], true],
      ['test-x: (dep "; b")\n  {{queue}} -- a\n\ndep p:\n  {{queue}} -- b {{p}}\n', [], false],
      ['test-x: dep\n  {{queue}} -- a\n\ndep p="":\n  {{queue}} -- b {{p}}\n', [], true],
    ];
    for (const [text, args, expected] of argumentCases) {
      assert.strictEqual(
        queuesEveryLine(queueVariable + text, 'test-x', 'scripts/human/job-queue.js', args),
        expected,
        `queuesEveryLine arguments ${JSON.stringify(args)} of ${JSON.stringify(text)}`,
      );
    }
    // A feature of the justfile that rewrites the lines of its recipes: none of them queues itself
    const plainRecipe = 'test-x:\n  {{queue}} -- a\n';
    for (const [top, label] of [
      ['v := `echo hi`\n', 'a backtick in a top-level assignment'],
      ['v := shell("echo hi")\n', 'shell() at top level'],
      ['set positional-arguments\n', 'set positional-arguments'],
      ['set shell := ["bash", "-c"]\n', 'set shell'],
      ['import "other.just"\n', 'import'],
      ['mod other\n', 'mod'],
    ]) {
      assert.strictEqual(judged(top + plainRecipe, 'test-x'), false, `S1: ${label}`);
    }
    assert.strictEqual(judged('test-x f=`echo hi`:\n  {{queue}} -- a {{f}}\n', 'test-x'), false, 'S1: a backtick default');
    assert.strictEqual(judged('test-x:\n  {{queue}} -- a {{ `echo hi` }}\n', 'test-x'), false, 'S1: a backtick expression');
    assert.strictEqual(judged('test-x:\n  {{queue}} -- a {{ shell("echo hi") }}\n', 'test-x'), false, 'S1: shell() expression');
    assert.strictEqual(judged('[script]\ntest-x:\n  {{queue}} -- a\n', 'test-x'), false, 'S1: a [script] recipe');
    assert.strictEqual(judged('[script("bash")]\ntest-x:\n  {{queue}} -- a\n', 'test-x'), false, 'S1: [script("bash")]');
    assert.strictEqual(judged('test-x:\n  #!/bin/sh\n  {{queue}} -- a\n', 'test-x'), false, 'S1: a shebang recipe');
    assert.strictEqual(judged('set windows-shell := ["pwsh", "-c"]\n' + plainRecipe, 'test-x'), true, 'set windows-shell stays allowed');
    assert.strictEqual(judged('set dotenv-load\n' + plainRecipe, 'test-x'), true, 'set dotenv-load is not read as a line feature');
    // A shebang recipe elsewhere does not touch a recipe outside its dependencies
    assert.strictEqual(
      judged(plainRecipe + '\nother:\n  #!/bin/sh\n  echo\n', 'test-x'),
      true,
      'a shebang recipe the recipe does not depend on',
    );
    // Variables of the justfile: a bare use puts the string literal into the line, which is then judged
    const withVariable = (definition, line, extra = '') => `${extra}${definition}\ntest-x f="":\n  ${line}\n`;
    for (const [definition, line, expected, label, extra] of [
      ['opts := "--no-build"', '{{queue}} -- dotnet test {{opts}}', true, 'a plain literal'],
      ['opts := "--no-build; dotnet build X.slnx"', '{{queue}} -- dotnet test {{opts}}', false, 'a literal that ends the queue call'],
      ['opts := "--no-build; dotnet build X.slnx"', '{{queue}} -- dotnet test {{ opts }}', false, 'the same, with spaces in the braces'],
      ['opts := "--no-build && dotnet build X.slnx"', '{{queue}} -- dotnet test "{{opts}}"', true, 'metacharacters inside double quotes'],
      ["opts := 'a;b'", "{{queue}} -- dotnet test '{{opts}}'", true, 'a literal inside single quotes'],
      ['opts := "--no-build" + "; dotnet build X.slnx"', '{{queue}} -- dotnet test {{opts}}', false, 'a concatenation'],
      ['other := "x"\nopts := other', '{{queue}} -- dotnet test {{opts}}', false, 'a variable defined from another'],
      ['opts := replace("a", "a", "b")', '{{queue}} -- dotnet test {{opts}}', false, 'a function'],
      ['opts := "a\\nb"', '{{queue}} -- dotnet test {{opts}}', false, 'a literal with an escape'],
      ['opts := "a"\nopts := "b"', '{{queue}} -- dotnet test {{opts}}', false, 'a name defined twice'],
      ['opts := "--no-build; dotnet build X.slnx"', '{{queue}} -- dotnet test A', true, 'an unused variable'],
      ['opts := "--no-build"', '{{queue}} -- dotnet test {{ if f == "" { opts } else { f } }}', true, 'a plain literal in an expression'],
      ['opts := "a;b"', '{{queue}} -- dotnet test {{ if f == "" { opts } else { f } }}', false, 'a literal with ; in an expression'],
      ['opts := "a&b"', '{{queue}} -- dotnet test "{{ if f == "" { opts } else { f } }}"', false, 'a literal with & in an expression'],
      ['f := "x"', '{{queue}} -- dotnet test {{f}}', true, 'a parameter hides a variable of the same name'],
    ]) {
      assert.strictEqual(judged(withVariable(definition, line, extra ?? ''), 'test-x'), expected, `C: ${label}: ${definition} / ${line}`);
    }
    // The environment and duplicate variables are out of sight of the hook
    for (const [text, label] of [
      ['set allow-duplicate-variables\nqueue := "echo"\ntest-x:\n  {{queue}} -- a\n', 'set allow-duplicate-variables with queue redefined'],
      ['set allow-duplicate-variables\ntest-x:\n  {{queue}} -- a\n', 'set allow-duplicate-variables'],
      ['test-x:\n  {{queue}} -- a {{env("X")}}\n', 'env()'],
      ['test-x:\n  {{queue}} -- a {{ env_var("X") }}\n', 'env_var()'],
      ['test-x:\n  {{queue}} -- a {{env_var_or_default("X", "y")}}\n', 'env_var_or_default()'],
      ['x := env("X")\ntest-x:\n  {{queue}} -- a\n', 'env() in a variable that no line uses'],
      ['test-x:\n  {{queue}} -- a\n\nother:\n  echo {{env("X")}}\n', 'env() in another recipe'],
    ]) {
      assert.strictEqual(judged(text, 'test-x'), false, `C: ${label}`);
    }
    assert.strictEqual(judged('test-x:\n  echo {{queue}} -- a\n', 'test-x'), false, 'a line that starts with echo');
    assert.strictEqual(
      queuesEveryLine(
        'import "other.just"\nqueue := "node scripts/human/job-queue.js run"\ntest-x:\n  {{queue}} -- a\n',
        'test-x',
        'scripts/human/job-queue.js',
      ),
      false,
      'queuesEveryLine does not read an import',
    );

    // A recipe that queues itself, run through `run`: it would take no turn of its own inside that job
    const queueRun = 'node scripts/human/job-queue.js run';
    for (const command of [
      `${queueRun} -- "just test-x"`,
      `${queueRun} --gpu -- "just test-x"`,
      `${queueRun} -- just test-x`,
      `${queueRun} --gpu-exclusive -- 'just test-filter "Name~A|Name~B"'`,
      `FOO=1 ${queueRun} -- "just test-x"`,
      `${queueRun} -- "just test-x" # note`,
      // the recipe in a run is wrong whatever its arguments (moved from the allowed list: a b)
      `${queueRun} -- "just test-single a b"`,
      // the inner text is what the shell hands to job-queue.js: the escapes of the outer quotes undone
      `${queueRun} --gpu -- "just test-filter \\"Name~A\\""`,
      `${queueRun} -- 'just test-filter "Name~A"'`,
      `${queueRun} -- "just test-x --no-build"`,
      `${queueRun} -- "bash -c \\"just test-x\\""`,
      `${queueRun} -- "just test-x \\"a;b\\""`,
      `${queueRun} -- "just test-x a\\;dotnet\\ build"`,
    ]) {
      assert.notDeepStrictEqual(check(command), [], `S4(b): run -- <self-queueing recipe> is denied: ${command}`);
    }
    assert.match(
      checkDetailed(`${queueRun} --gpu -- "just test-x"`, 'bash')[0].message,
      /^just test-x queues itself: run it as it is, not through scripts\/human\/job-queue\.js run, /,
      'S4(b): the denial says to run the recipe as it is',
    );
    for (const command of [
      `${queueRun} -- "just test-mixed"`,
      `${queueRun} -- "cd x && just test-x"`,
      `${queueRun} -- "just -f justfile test-x"`,
      `${queueRun} -- "dotnet test A"`,
      `${queueRun} --help`,
    ]) {
      assert.deepStrictEqual(check(command), [], `S4(b): run -- <anything else> stays allowed: ${command}`);
    }

    // The share check of a plugin sees the line the recipe runs with the arguments, as `run` receives it
    // A reader of the shape the engine passes to a rule (the plugin must not import the engine's own)
    const reader = {
      dialect: 'bash',
      words: (text) => text.match(/"[^"]*"|\S+/g) ?? [],
      argumentText: (word) => word.replace(/^"|"$/g, ''),
    };
    const asked = [];
    const calls = [];
    const judge = (command, { refusal = null, dry, available = true, ignored = false, leading = null, changed = false, fn } = {}) => {
      const engine = {
        cwd: () => tmpDir,
        directoryChanged: () => changed,
        leadingCdDirectory: () => leading,
        earlierSegments: () => [],
        entry: 'scripts/human/job-queue.js',
        asWritten: () => {},
        argumentsIgnored: () => ignored,
        hasSharedGpuCheck: () => available,
        sharedGpuRefusal: (words) => {
          asked.push(words);
          return refusal;
        },
      };
      const [rule] = justPlugin.rules(
        DefaultOptions,
        engine,
        fn ??
          ((...args) => {
            calls.push(args);
            return dry;
          }),
      );
      return rule.reason(reader, { list: reader.words(command), prefixes: [] });
    };
    const printed = (line) => ({ status: 0, stderr: `${line}\n`, stdout: '' });
    const gpuLine = 'node scripts/human/job-queue.js run --gpu -- dotnet test A --filter "X y" --no-build';
    assert.strictEqual(judge('just test-cont --no-build', { dry: printed(gpuLine) }), null, 'a line the check accepts is allowed');
    assert.deepStrictEqual(asked, [['dotnet', 'test', 'A', '--filter', 'X y', '--no-build']], 'the check gets the words as run receives them');
    assert.deepStrictEqual(calls[0].slice(1), ['test-cont', ['--no-build']], 'the dry run gets the recipe and the plain arguments');
    asked.length = 0;
    const refused = judge('just test-cont --no-build', { dry: printed(gpuLine), refusal: '[gpu-share] outside the language' });
    assert.match(
      refused.message,
      /^just test-cont queues itself, but its own `run --gpu` would refuse these arguments:\n\[gpu-share\] outside the language\n/,
      'the denial carries the refusal text',
    );
    assert.match(
      refused.message,
      /Pass arguments the shared GPU form accepts\. Queue the test command yourself with the accepted form above, or with a name group, as the shared GPU form .*run --gpu -- "<command>"\.$/,
      'F: it points at the shared form first',
    );
    assert.ok(!/command language|--gpu-exclusive/.test(refused.message), 'F: no --gpu-exclusive when the refusal has an accepted form');
    assert.match(
      judge('just test-cont --no-build', { dry: printed(gpuLine), refusal: '[gpu-share] x\nNo accepted form: dropping -p:X' }).message,
      /The refusal names no accepted form: queue the command the recipe runs yourself with a name group, or with --gpu-exclusive .*run --gpu-exclusive -- "<command>"\.$/,
      'F: --gpu-exclusive only when the refusal names no accepted form',
    );
    // F: a dry run that fails or times out has a text of its own, not "would refuse"
    const failing = judge('just test-cont --no-build', { dry: { status: 1, stderr: 'error: Recipe `x` failed\nmore\n', stdout: '' } }).message;
    assert.match(
      failing,
      /^`just --dry-run test-cont --no-build` failed \(error: Recipe `x` failed\), so the hook cannot see the command it runs: check the arguments, or queue the command yourself\.$/,
      'F: a failing dry run',
    );
    assert.match(
      judge('just test-cont --no-build', { dry: { status: null, error: Object.assign(new Error('x'), { code: 'ETIMEDOUT' }), stderr: '', stdout: '' } }).message,
      /failed \(timed out\), so the hook cannot see/,
      'F: a dry run that times out',
    );
    asked.length = 0;
    calls.length = 0;
    // F: no queue line of the recipe can be a shared --gpu run: no dry run, whatever the arguments (a failing one too)
    for (const [command, label] of [
      ['just test-x --no-build', '--gpu-exclusive line'],
      ['just bench-compare main', 'line without a GPU option'],
    ]) {
      assert.strictEqual(
        judge(command, { dry: { status: 1, stderr: 'error: no\n', stdout: '' }, refusal: 'refused' }),
        null,
        `F: a ${label} is allowed without a dry run`,
      );
    }
    assert.deepStrictEqual(calls, [], 'F: no dry run for a recipe with no bare --gpu line');
    assert.deepStrictEqual(asked, [], 'F: the share check is not asked');
    // a printed line that asks for no shared turn asks nothing of the share check
    for (const line of [
      'node scripts/human/job-queue.js run --gpu-exclusive -- dotnet test A --no-build',
      'node scripts/human/job-queue.js run -- dotnet test A --no-build',
    ]) {
      assert.strictEqual(judge('just test-cont --no-build', { dry: printed(line), refusal: 'refused' }), null, `not a shared line: ${line}`);
    }
    assert.deepStrictEqual(asked, [], 'no check for a line without a bare --gpu');
    calls.length = 0;
    assert.strictEqual(judge('just test-cont', { dry: printed(gpuLine), refusal: 'refused' }), null, 'no argument: nothing to refuse');
    assert.deepStrictEqual(calls, [], 'no argument: no dry run');
    assert.strictEqual(judge('just test-cont --no-build', { dry: printed(gpuLine), refusal: 'refused', available: false }), null, 'no check, no refusal');
    assert.deepStrictEqual(calls, [], 'no check: no dry run');
    assert.strictEqual(
      judge('just test-cont a"b"', { dry: printed(gpuLine), ignored: true }) === null,
      true,
      'inside a run the arguments play no part',
    );
    assert.deepStrictEqual(calls, [], 'inside a run: no dry run');
    // E: the hook judges one command up to three times; the dry run (and a failure of it) is spawned once
    for (const dry of [printed(gpuLine), { status: 1, stderr: 'error: no\n', stdout: '' }]) {
      const spawns = [];
      const once = (...args) => {
        spawns.push(args);
        return dry;
      };
      for (let i = 0; i < 3; i++) {
        judge('just test-cont --no-build', { fn: once, refusal: null });
      }
      assert.strictEqual(spawns.length, 1, 'E: one dry run for three judgements');
      judge('just test-cont -c Release', { fn: once });
      assert.strictEqual(spawns.length, 2, 'E: other arguments are another dry run');
    }
    // E2: the memo is of one justfile text: the same recipe and arguments after an edit run the dry run again
    {
      const spawns = [];
      const once = (...args) => {
        spawns.push(args);
        return printed(gpuLine);
      };
      judge('just test-cont --no-build', { fn: once, refusal: null });
      judge('just test-cont --no-build', { fn: once, refusal: null });
      assert.strictEqual(spawns.length, 1, 'E2: same justfile, one dry run');
      const file = path.join(tmpDir, 'justfile');
      const original = fs.readFileSync(file, 'utf8');
      try {
        fs.writeFileSync(file, `${original}\n# edited\n`);
        judge('just test-cont --no-build', { fn: once, refusal: null });
        assert.strictEqual(spawns.length, 2, 'E2: an edited justfile is another dry run');
      } finally {
        fs.writeFileSync(file, original);
      }
    }
    // T11: a parameter named queue in a header that also has dependencies shadows the queue variable
    {
      const head = 'queue := "node scripts/human/job-queue.js run"\n\nhelper:\n  {{queue}} --gpu-exclusive -- dotnet build A\n\n';
      const entry = 'scripts/human/job-queue.js';
      assert.strictEqual(queuesEveryLine(`${head}test: helper\n  {{queue}} --gpu-exclusive -- dotnet test A\n`, 'test', entry, []), true, 'T11: control, dependency only');
      assert.strictEqual(queuesEveryLine(`${head}test queue: helper\n  {{queue}} --gpu-exclusive -- dotnet test A\n`, 'test', entry, []), false, 'T11: queue parameter with a dependency');
      assert.strictEqual(queuesEveryLine(`${head}test: helper2\n  {{queue}} --gpu-exclusive -- dotnet test A\n\nhelper2 queue:\n  {{queue}} -- dotnet build B\n`, 'test', entry, []), false, 'T11: queue parameter of the dependency');
    }
    // T-C, T-D, T-E: what a recipe line receives from an expression, a default or a tilde word
    {
      const head = 'queue := "node scripts/human/job-queue.js run"\n\n';
      const entry = 'scripts/human/job-queue.js';
      const self = (text, recipe = 'test', args = []) => queuesEveryLine(head + text, recipe, entry, args);
      assert.strictEqual(self('test f="ok":\n  {{queue}} -- dotnet test A {{ if f == "ok" { "" } else { "; dotnet build X" } }}\n', 'test', ['x']), false, 'T-C: a string with ; in an expression');
      assert.strictEqual(self('test f="ok":\n  {{queue}} -- dotnet test A {{ if f == "ok" { "" } else { "a | b" } }}\n'), false, 'T-C: a string with |');
      assert.strictEqual(self('test f="ok":\n  {{queue}} -- dotnet test A "{{ if f == "ok" { "" } else { "a\\"; b" } }}"\n'), false, 'T-C: a backslash in a string');
      assert.strictEqual(self('test f="ok":\n  {{queue}} -- dotnet test A {{ if f == "ok" { "" } else { "--no-build" } }}\n'), true, 'T-C: plain strings');
      assert.strictEqual(self('test f="":\n  {{queue}} -- dotnet test A --filter "X{{ if f == "" { "" } else { "&(" + f + ")" } }}"\n'), true, 'T-C: & inside double quotes');
      assert.strictEqual(self('test args="; dotnet build X":\n  {{queue}} -- dotnet test A {{args}}\n'), false, 'T-D: a default with ;');
      assert.strictEqual(self('test args=("a" + "b"):\n  {{queue}} -- dotnet test A {{args}}\n'), false, 'T-D: a default that is an expression');
      assert.strictEqual(self('test args="~/x":\n  {{queue}} -- dotnet test A {{args}}\n'), false, 'T-D: a default with a leading tilde');
      assert.strictEqual(self('test args="Name~A":\n  {{queue}} -- dotnet test A {{args}}\n'), true, 'T-D: a plain default');
      assert.strictEqual(self('help a="; dotnet build X":\n  {{queue}} -- node h.js {{a}}\n\ntest: help\n  {{queue}} -- dotnet test A\n'), false, 'T-D: the default of a dependency');
      for (const [word, fits] of [['~/x', false], ['a=~/x', false], ['a:~/x', false], ['~', false], ['HEAD~3', true], ['"~/x"', true], ["'~/x'", true]]) {
        assert.strictEqual(wordFitsParameter(word, false), fits, `T-E: ${word}`);
      }
    }
    // T12: a quoted --gpu is the same option for the queue's shell
    {
      const body = (options) => `queue := "node scripts/human/job-queue.js run"\n\ntest *args:\n  {{queue}} ${options} -- dotnet test A {{args}}\n`;
      for (const options of ['--gpu', '"--gpu"', "'--gpu'", '--g"pu"']) {
        assert.strictEqual(queueLinesMayShareGpu(body(options), 'test'), true, `T12: may share: ${options}`);
      }
      for (const options of ['--gpu-exclusive', '"--gpu-exclusive"', '--weight 2']) {
        assert.strictEqual(queueLinesMayShareGpu(body(options), 'test'), false, `T12: cannot share: ${options}`);
      }
      assert.deepStrictEqual(optionWords('"--gpu" --weight  \'2\''), ['--gpu', '--weight', '2'], 'T12: option words');
      // and the printed line of a dry run: the quoted option still asks for the share check
      const quoted = 'node scripts/human/job-queue.js run "--gpu" -- dotnet test A --filter X --no-build';
      asked.length = 0;
      judge('just test-cont --no-build', { dry: printed(quoted), refusal: null });
      assert.strictEqual(asked.length, 1, 'T12: a quoted --gpu in the printed line is checked');
    }
    // B: after a single leading `cd <dir> &&` the justfile is the one found from that directory
    const upper = path.dirname(tmpDir);
    const here = path.basename(tmpDir);
    const reasonIn = (command, dir, extra = {}) => {
      const engine = {
        cwd: () => dir,
        directoryChanged: () => true,
        leadingCdDirectory: () => extra.leading ?? null,
        earlierSegments: () => [],
        entry: 'scripts/human/job-queue.js',
        asWritten: () => {},
        hasSharedGpuCheck: () => false,
      };
      const [rule] = justPlugin.rules(DefaultOptions, engine);
      return rule.reason(reader, { list: reader.words(command), prefixes: [] });
    };
    assert.strictEqual(reasonIn('just test-x', upper, { leading: here }), null, 'B: cd into the fixture folder: self-queueing');
    assert.notStrictEqual(reasonIn('just test-x', upper, { leading: 'nowhere-xyz' }), null, 'B: a folder that does not exist');
    assert.notStrictEqual(reasonIn('just test-x', upper, { leading: null }), null, 'B: any other directory change');
    assert.notStrictEqual(reasonIn('just test-x', tmpDir, { leading: null }), null, 'B: directory changed, no leading cd');

    // just rewrite behavior
    const ctx = { root: tmpDir, changedDirectory: false, entry: 'scripts/human/job-queue.js' };
    assert.strictEqual(DryRunTimeoutMs, 5000, 'dry-run timeout is 5s');
    const spawned = [];
    runJustDryRun('jf', 'mutate', ['gpumath'], (program, args, options) => spawned.push({ program, args, options }));
    assert.deepStrictEqual(spawned[0].args, ['--dry-run', '--justfile', 'jf', 'mutate', 'gpumath'], 'dry-run argv');
    assert.strictEqual(spawned[0].options.timeout, DryRunTimeoutMs, 'the dry run is spawned with the 5 s limit');
    assert.deepStrictEqual(
      recipeQueue('mutate', tmpDir, 'scripts/human/job-queue.js', ['$P'], () => assert.fail('no dry run for $P')),
      { undecided: 'just mutate chooses its queue options from its arguments' },
      'an argument the shell expands is not dry-run',
    );
    const expanding = ['$P', '"$P"', '${P}', '`x`', 'src/*.cs', 'a?', '[ab]', '{a,b}', '~', '~/x', 'X=~/x', 'a:~/x'];
    const literal = ["'$P'", 'HEAD~3', '"Name~A"', 'Name~A', '"src/*.cs"', "'{a,b}'", 'gpumath', 'Category!=Stress'];
    for (const word of expanding) {
      assert.strictEqual(expandsInShell(word), true, `the shell expands ${word}`);
    }
    for (const word of literal) {
      assert.strictEqual(expandsInShell(word), false, `the shell leaves ${word} as it is`);
    }
    assert.deepStrictEqual(
      recipeQueue('mutate', tmpDir, 'scripts/human/job-queue.js', ['gpumath', 'HEAD~3'], () => ({
        status: 0,
        stderr: 'node scripts/human/job-queue.js run --gpu-exclusive -- node scripts/human/mutate.js\n',
        stdout: '',
      })),
      { gpu: true, gpuExclusive: true, options: [] },
      'a ~ inside a word is dry-run',
    );
    assert.deepStrictEqual(
      justPlugin.rewrite('just test', ['just', 'test'], { tool: 'just', verb: 'test' }, ctx),
      { gpu: true, gpuExclusive: false, options: [] },
      'just test rewrite --gpu',
    );
    assert.deepStrictEqual(
      justPlugin.rewrite(
        'just test-category Runtime',
        ['just', 'test-category', 'Runtime'],
        { tool: 'just', verb: 'test-category' },
        ctx,
      ),
      { gpu: true, gpuExclusive: true, options: [] },
      'just test-category rewrite --gpu-exclusive',
    );
    assert.deepStrictEqual(
      justPlugin.rewrite(
        'just test-differential-cpu',
        ['just', 'test-differential-cpu'],
        { tool: 'just', verb: 'test-differential-cpu' },
        ctx,
      ),
      { gpu: false, gpuExclusive: false, options: [] },
      'just test-differential-cpu rewrite no --gpu',
    );
    assert.deepStrictEqual(
      justPlugin.rewrite(
        'just fuzz-diff cpu 5',
        ['just', 'fuzz-diff', 'cpu', '5'],
        { tool: 'just', verb: 'fuzz-diff' },
        ctx,
      ),
      { gpu: false, gpuExclusive: false, options: ['--weight', '2'] },
      'just fuzz-diff --weight 2',
    );
    assert.deepStrictEqual(
      justPlugin.rewrite(
        'just test-memory X',
        ['just', 'test-memory', 'X'],
        { tool: 'just', verb: 'test-memory' },
        ctx,
      ),
      { undecided: 'just test-memory does not queue itself' },
      'just test-memory undecided',
    );
    // A recipe that queues itself in every line, called with arguments that are not plain enough: a denial with a
    // message of its own (the generic text, which asks for `run`, is left out), never a wrapping in `run` (its build
    // would run inside the GPU turn)
    const unquoted =
      /^just test-single queues itself, but these arguments contain characters the hook does not pass into its shell line \(allowed: letters, digits, `_\.,:=~\/\+-`, forward slashes in paths; inside quotes also `!` and `\*`\)\. Pass plain arguments, or queue the command the recipe runs yourself: `just --dry-run test-single <args>` prints the `run` line, which can be run as it is\.$/;
    assert.match(checkDetailed('just test-single "A;B"', 'bash')[0].message, unquoted, 'S2: the message of refused arguments');
    assert.match(checkDetailed('just test-single @x', 'pwsh')[0].message, unquoted, 'S2: @ is not plain');
    assert.match(
      checkDetailed('just test-single a b', 'bash')[0].message,
      /^just test-single queues itself, but takes at most 1 argument: just would run the extra words as recipes/,
      'S2: more arguments than parameters',
    );
    assert.deepStrictEqual(check('just test-single abc'), [], 'S2: plain arguments are not denied');
    assert.strictEqual(
      checkDetailed('just -f justfile test-single "A;B"', 'bash')[0].message,
      undefined,
      'S2: a call with an option before the recipe has no message (judged as before)',
    );
    assert.strictEqual(
      checkDetailed('just test-mixed "A;B"', 'bash')[0].message,
      undefined,
      'S2: a recipe with a plain line has no message and is wrapped as before',
    );
    assert.strictEqual(
      justPlugin.rewrite('x', ['just', 'test-single', '"A;B"'], { tool: 'just', verb: 'test-single', text: 'x', message: 'm' }, ctx),
      null,
      'a reason with a message is never wrapped in run',
    );
    assert.deepStrictEqual(
      justPlugin.rewrite('just mutate compiler', ['just', 'mutate', 'compiler'], { tool: 'just', verb: 'mutate' }, ctx),
      { gpu: false, gpuExclusive: false, options: [] },
      'just mutate compiler resolved via dry-run',
    );
    assert.deepStrictEqual(
      justPlugin.rewrite(
        'just mutate compiler-cuda',
        ['just', 'mutate', 'compiler-cuda'],
        { tool: 'just', verb: 'mutate' },
        ctx,
      ),
      { gpu: true, gpuExclusive: false, options: [] },
      'just mutate compiler-cuda resolved via dry-run',
    );
    assert.deepStrictEqual(
      justPlugin.rewrite(
        'just mutate exclusive',
        ['just', 'mutate', 'exclusive'],
        { tool: 'just', verb: 'mutate' },
        ctx,
      ),
      { gpu: true, gpuExclusive: true, options: [] },
      'just mutate exclusive resolved via dry-run',
    );
    // Dry-run fallback failure modes stay undecided
    const undecidedMutate = { undecided: 'just mutate chooses its queue options from its arguments' };
    assert.deepStrictEqual(
      recipeQueue('mutate', tmpDir, 'scripts/human/job-queue.js', ['compiler'], () => ({
        status: null,
        error: Object.assign(new Error('spawnSync just ETIMEDOUT'), { code: 'ETIMEDOUT' }),
        stderr: '',
        stdout: '',
      })),
      undecidedMutate,
      'dry-run timeout stays undecided',
    );
    assert.deepStrictEqual(
      recipeQueue('mutate', tmpDir, 'scripts/human/job-queue.js', ['compiler'], () => ({
        status: 1,
        stderr: 'error: failed',
        stdout: '',
      })),
      undecidedMutate,
      'dry-run non-zero exit stays undecided',
    );
    assert.deepStrictEqual(
      recipeQueue('mutate', tmpDir, 'scripts/human/job-queue.js', ['compiler'], () => ({
        status: 0,
        stderr: 'echo no queue line here\n',
        stdout: '',
      })),
      undecidedMutate,
      'dry-run with no queue line stays undecided',
    );
    assert.deepStrictEqual(
      recipeQueue('mutate', tmpDir, 'scripts/human/job-queue.js', ['compiler'], () => ({
        status: 0,
        stderr: 'node scripts/human/job-queue.js run --gpu --unknown -- node scripts/human/mutate.js\n',
        stdout: '',
      })),
      undecidedMutate,
      'dry-run with options outside OptionsPattern stays undecided',
    );
    assert.strictEqual(
      justPlugin.rewrite(
        'just test',
        ['just', 'test'],
        { tool: 'just', verb: 'test' },
        { ...ctx, changedDirectory: true },
      ),
      null,
      'just after cd returns null',
    );
    assert.strictEqual(
      justPlugin.rewrite('just.exe test', ['"C:\\just.exe"', 'test'], { tool: 'just', verb: 'test' }, ctx),
      null,
      'quoted just path returns null',
    );
  });
}

module.exports = { checks };
