'use strict';

// Hook rule, test-project lookup, and full real-config integration checks for the Henicos repository plugin.
//
// Usage: invoked by `node scripts/agent/check-queued-command.js --self-test`.

const fs = require('node:fs');
const os = require('node:os');
const path = require('node:path');
const henicosPlugin = require('./hook-rules.js');

const Root = path.resolve(__dirname, '..', '..', '..');
const Queue = 'node scripts/human/job-queue.js run ';

function queueOptions(rewritten) {
  return rewritten.slice(Queue.length, rewritten.indexOf(' -- ')).split(' ');
}

function checkTestProjectGuards(assert) {
  const { testGpu } = henicosPlugin.api;
  const base = {
    list: () => [{ name: 'G' }],
    readErrorMessage: (_root, error) => `could not read tests: ${error.message}`,
    missingMessage: 'it names no test project of tests/',
    usesGpu: () => ({ gpu: true }),
  };
  const failList = () => {
    throw new Error('boom');
  };
  assert.deepStrictEqual(
    testGpu('dotnet test G', Root, { ...base, list: failList }),
    { undecided: 'could not read tests: boom' },
  );
  assert.deepStrictEqual(testGpu('dotnet test', Root, base), { undecided: 'it names no test project of tests/' });
  assert.deepStrictEqual(testGpu('dotnet test G', Root, { ...base, usesGpu: () => null }), {
    undecided: 'GPU use is unknown',
  });
  assert.deepStrictEqual(testGpu('dotnet test G', Root, { ...base, usesGpu: () => ({}) }), {
    undecided: 'GPU use is unknown',
  });
  assert.deepStrictEqual(
    testGpu('dotnet test G', Root, { ...base, usesGpu: () => ({ undecided: 'ambiguous', gpu: true }) }),
    { undecided: 'ambiguous' },
  );
}

function checkRealConfigIntegration(assert, createEngine) {
  const engine = createEngine({ tolerant: false });
  const { hookAnswer, denialText } = engine;
  // The commands run in the repository root, whatever the folder of the self-test is
  const check = (command, kind) => engine.check(command, kind, { cwd: Root });
  const checkDetailed = (command, kind) => engine.checkDetailed(command, kind, { cwd: Root });
  const { defaultMessages, queuedText } = require('../../../scripts/agent/check-queued-command/queue-rewrite.js');

  // The wording of this plugin, not the engine's neutral default, is what the agents read
  assert.strictEqual(denialText(['dotnet build']), henicosPlugin.messages.denialText(['dotnet build']));
  assert.ok(denialText(['dotnet build']).includes('(uses the GPU; replaces gpu-lock.js)'), 'repository wording');
  assert.ok(
    denialText(['dotnet build']).includes('--gpu-exclusive') &&
      denialText(['dotnet build']).includes('outside the share language'),
    'repository denialText mentions --gpu-exclusive',
  );
  const neutralDefaults = defaultMessages('scripts/human/job-queue.js');
  assert.ok(
    neutralDefaults.denialText(['dotnet build']).includes('--gpu-exclusive') &&
      neutralDefaults.undecidedNote(['reason']).includes('--gpu-exclusive'),
    'defaultMessages mention --gpu-exclusive',
  );

  const denied = [
    'node scripts/human/gpu-lock.js -- "dotnet test X"',
    'node scripts/agent/gpu-lock.js -- "dotnet test X"',
    'node scripts/human/test-stability.js --count 3',
    'node scripts/human/test-stability.js -- --dry-run',
    'node scripts/human/fuzz-differential.js --help',
    'node --max-old-space-size=4096 scripts/human/test-stability.js',
    './scripts/human/test-sanitized.js',
    'node scripts/human/test-memory.js',
    'node scripts/human/test-sanitized.js',
    'node scripts/human/mutate.js',
    'node scripts/human/coverage-diff.js',
    'cuda-memcheck dotnet test',
    'nsys profile dotnet test',
    'ncu dotnet test',
  ];
  for (const command of denied) {
    assert.notDeepStrictEqual(check(command), [], `henicos real config should deny: ${command}`);
  }

  const allowed = [
    'node scripts/human/job-queue.js run -- "dotnet test X"',
    'cd tmp/w && node scripts/human/job-queue.js run -- "dotnet build && dotnet test"',
    'node scripts/agent/build-queue.js run -- dotnet test X',
    'node scripts/human/gpu-lock.js --help',
    'node scripts/human/gpu-lock.js --self-test',
    'node --check scripts/human/gpu-lock.js',
    'node scripts/human/gpu-lock.js --lock-path tmp/lock -- "dotnet test X"',
    'node scripts/agent/gpu-lock.js --help',
    'node scripts/human/long-checks.js --dry-run',
    'node scripts/human/long-checks.js',
    'just long-checks',
    "git commit -m \"$(cat <<'EOF'\nfix: run dotnet test (and just test) first\nEOF\n)\"",
    'node scripts/human/test-memory.js --help',
    'node scripts/human/test-sanitized.js --help',
    'node scripts/human/mutate.js --dry-run',
    'node scripts/human/coverage-diff.js --help',
    'cuda-memcheck --help',
    'nsys --version',
    'ncu --help',
    '"$S/long-checks.js"',
    '"$X/node" scripts/human/long-checks.js',
    'compute-sanitizer dotnet-stryker',
    'valgrind dnx dotnet-stryker',
  ];
  for (const command of allowed) {
    assert.deepStrictEqual(check(command), [], `henicos real config should allow: ${command}`);
  }

  // checkGeneratedForms: test-stability across all 50 non-compute-sanitizer templates + compute-sanitizer across all 7
  const testStability = 'node --max-old-space-size=4096 scripts/human/test-stability.js';
  const templates = {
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
  for (const t of templates.runsBash) {
    assert.notDeepStrictEqual(check(t.split('{B}').join(testStability), 'bash'), []);
  }
  for (const t of templates.runsPwsh) {
    assert.notDeepStrictEqual(check(t.split('{B}').join(testStability), 'pwsh'), []);
  }
  for (const t of templates.namesBash) {
    assert.deepStrictEqual(check(t.split('{B}').join(testStability), 'bash'), []);
  }
  for (const t of templates.namesPwsh) {
    assert.deepStrictEqual(check(t.split('{B}').join(testStability), 'pwsh'), []);
  }
  for (const build of [
    'dotnet build',
    'dotnet test tests/X.csproj --filter "A|B"',
    'dotnet -d build -p:Foo="a b"',
    'msbuild Henicos.slnx',
    'just -f justfile test-category Runtime',
    testStability,
  ]) {
    assert.notDeepStrictEqual(
      check(`compute-sanitizer --tool memcheck ${build}`),
      [],
      `compute-sanitizer denies: ${build}`,
    );
  }
  // `just test` queues itself in every line, so a wrapper around it passes like the bare call
  assert.deepStrictEqual(
    check('compute-sanitizer --tool memcheck just test'),
    [],
    'compute-sanitizer around a self-queueing recipe passes',
  );

  // checkDetailedReasons for henicos nodeScripts
  assert.deepStrictEqual(checkDetailed('node scripts/human/test-sanitized.js', 'bash'), [
    { tool: 'node-script', verb: 'test-sanitized.js', text: 'test-sanitized.js' },
  ]);
  assert.deepStrictEqual(checkDetailed('./scripts/human/test-sanitized.js', 'bash'), [
    { tool: 'node-script', verb: 'test-sanitized.js', text: 'test-sanitized.js' },
  ]);

  const answer = (tool, command, extra = {}) =>
    hookAnswer({ tool_name: tool, tool_input: { command, ...extra }, cwd: Root });

  // All 17 rewritten cases from self-test-rewrite.js; a --gpu test part outside the share language (a project path
  // without tests/, a chain, a bare filter) is queued with --gpu-exclusive, since run --gpu would refuse it
  const rewritten = [
    ['Bash', 'dotnet test tests/Compiler/Kassyi.GSharp.Tests.Cpu --no-build', false, []],
    ['Bash', 'dotnet test tests/Compiler/Kassyi.GSharp.Tests.Cuda/Kassyi.GSharp.Tests.Cuda.csproj', true, []],
    ['Bash', 'dotnet build Henicos.slnx -nodeReuse:false', false, []],
    ['Bash', 'dotnet build X && dotnet test tests/Compiler/Kassyi.GSharp.Tests.Cpu --no-build', false, []],
    ['Bash', 'dotnet build Kassyi.GSharp.Tests.Cuda && dotnet test Kassyi.GSharp.Tests.Cuda', false, ['--gpu-exclusive']],
    ['Bash', 'cd x && dotnet build A && dotnet test Kassyi.GSharp.Tests.Cuda --no-build', false, ['--gpu-exclusive']],
    ['Bash', 'dotnet test Kassyi.GSharp.Tests.Cuda --no-build && dotnet build A', false, ['--gpu-exclusive']],
    ['Bash', 'cd x && dotnet test ../Kassyi.GSharp.Tests.Cpu && dotnet test Kassyi.GSharp.Tests.Cuda', false, ['--gpu-exclusive']],
    ['Bash', `dotnet test Kassyi.GSharp.Tests.Cpu --filter "A|B" -p:X='it'"'"'s' > tmp/log.txt 2>&1`, false, []],
    ['Bash', 'DiffEngine_Disabled=true dotnet test Kassyi.GSharp.Tests.Cpu', false, []],
    ['Bash', 'dotnet test Kassyi.GSharp.Tests.Cpu --filter FullyQualifiedName~Kassyi.GSharp.Tests.Cuda.X', false, []],
    ['PowerShell', `dotnet test Kassyi.GSharp.Tests.Cpu --filter "Name~it's" -p:Y='a b'`, false, []],
    ['PowerShell', 'dotnet build X && dotnet test Kassyi.GSharp.Tests.Cuda', false, ['--gpu-exclusive']],
    ['Bash', 'dotnet test tests/Compiler/Kassyi.GSharp.Tests.Cuda --filter FullyQualifiedName~Foo', false, ['--gpu-exclusive']],
    ['Bash', 'dotnet test tests/Compiler/Kassyi.GSharp.Tests.Cuda --no-build --filter "FullyQualifiedName~Foo"', true, []],
    // A name group with the three category negations shares the GPU: --gpu, not --gpu-exclusive
    [
      'Bash',
      'dotnet test tests/Stdlib/Kassyi.GSharp.Stdlib.GpuMath.Tests --no-build --filter "(FullyQualifiedName~MegaKernel|FullyQualifiedName~ModPow)&Category!=Stress&Category!=Benchmark&Category!=GpuTrap"',
      true,
      [],
    ],
    [
      'Bash',
      'dotnet test tests/Compiler/Kassyi.GSharp.Tests.Cuda --no-build --filter "(Name~A|Name~B)&Category!=Stress&Category!=Benchmark&Category!=GpuTrap"',
      true,
      [],
    ],
  ];
  // A recipe of the real justfile whose every command line queues itself is not denied, whatever its queue options
  // (a --gpu run, a --gpu-exclusive one, an option chosen by `{{ if ... }}`, an argument the shell expands): it runs as
  // written, so the queue splits its build before the GPU turn. These rows expected a rewrite before.
  const selfQueueing = [
    ['Bash', 'just test-memory'],
    ['Bash', 'just test'],
    ['Bash', 'just test-differential-cpu'],
    ['Bash', 'just fuzz-diff cpu 5'],
    ['PowerShell', 'just test-differential-cuda'],
    ['Bash', 'just test-coverage'],
    ['PowerShell', 'just test-coverage'],
    ['Bash', 'just test-stability'],
    ['Bash', 'just test-checked'],
    ['Bash', 'just bench'],
    ['Bash', 'just test-category Runtime'],
    ['Bash', 'just mutate gpumath'],
    ['Bash', 'just mutate gpumath main'],
    ['Bash', 'just mutate'],
    ['Bash', 'just mutate gpumath > tmp/o.log 2>&1'],
    ['PowerShell', 'just mutate'],
    ['Bash', 'just mutate gpumath HEAD~3'],
    ['PowerShell', 'just mutate gpumath HEAD~3'],
    ['Bash', 'just test-memory Kassyi.GSharp.Tests.Cuda --filter "Name~A"'],
    ['Bash', 'just mutate compiler'],
    ['Bash', 'just mutate compiler-cuda'],
    ['Bash', 'just test-memory Kassyi.GSharp.Tests.Cuda'],
    ['Bash', 'just test-memory Kassyi.GSharp.Tests.Cpu'],
  ];
  for (const [tool, command] of selfQueueing) {
    assert.strictEqual(answer(tool, command), null, `a self-queueing recipe runs as written: ${command}`);
  }
  // Arguments that pass the allowlist (plain tokens, whole quoted strings; spaces and | & ( ) ! * only inside the
  // double quotes of a recipe line that places the parameter there, as test-checked does with its filter)
  for (const command of [
    'just test-checked "FullyQualifiedName~A|Name~B"',
    'just test-checked "(Name~A|Name~B)&Category!=Stress"',
    "just test-checked 'Name~A' --no-build",
    'just test-category Runtime --no-build',
    'just coverage-diff main',
    // documented calls: `!` and `*` inside quotes are plain in every placement
    'just test-memory Kassyi.GSharp.Tests.Cpu -c Release --filter "Category!=GpuExecution"',
    'just mutate compiler "" -m "**/Layout/**/*.cs"',
    // F: no queue line of the recipe is a bare --gpu run, so the line it runs is not looked at (the dry run of the
    // first fails, it needs two arguments, and just reports that itself)
    'just bench-compare main',
    'just bench-compare main HEAD --no-build',
  ]) {
    assert.strictEqual(answer('Bash', command), null, `plain enough arguments run as written: ${command}`);
  }
  // Arguments the recipe line would hand to the shell as more than the words they are, or too many arguments (just
  // would run the rest as recipes of their own): the call is denied with the way out, never wrapped in `run`, where
  // the build of the recipe would run inside the GPU turn
  const argumentNote = /queues itself, but these arguments contain characters the hook does not pass into its shell line/;
  const genericText = /must run through the job queue|run -- "<command>"/;
  for (const command of [
    'just coverage-diff main gsharp-demangle',
    'just test "A|B"',
    'just test-checked "a;b"',
    'just test-checked "$HOME"',
    'just test-checked "a b" "c d"',
    "just test-category 'a;b'",
    "just mutate gpumath '$P'",
    'just mutate $P',
    'just test-memory $PROJ',
    'just mutate gpumath "a b"',
    `just mutate gpumath 'x" ; dotnet build X ; "'`,
    'just test-category a\\;dotnet\\ build',
    'just test-checked "a\\"; dotnet build X; \\""',
    'just test-checked \u201Ca;b\u201D',
  ]) {
    const denial = answer('Bash', command);
    assert.ok(denial !== null && denial.hookSpecificOutput.updatedInput === undefined, `not queued: ${command}`);
    assert.strictEqual(denial.hookSpecificOutput.permissionDecision, 'deny', `denied: ${command}`);
  }
  for (const command of [
    'just test "A|B"',
    'just test-checked "a;b"',
    "just mutate gpumath '$P'",
    'just mutate $P',
    'just test-memory $PROJ',
    'just mutate gpumath "a b"',
    'just doctest docs/spec/en/x.md "a;b"',
  ]) {
    const reason = answer('Bash', command).hookSpecificOutput.permissionDecisionReason;
    assert.ok(argumentNote.test(reason), `the denial says how to go on: ${command}`);
    // its own message only: the generic text asks for `run`, which is wrong for a recipe that queues itself
    assert.ok(!genericText.test(reason), `no generic queue text in: ${command}`);
    assert.ok(reason.includes(`just --dry-run ${command.split(' ')[1]} <args>`), `names the way to the command: ${command}`);
  }
  assert.ok(
    /takes at most 1 argument/.test(answer('Bash', 'just coverage-diff main gsharp-demangle').hookSpecificOutput.permissionDecisionReason),
    'too many arguments: the denial says how many the recipe takes',
  );
  // PowerShell and the Antigravity path: a backslash path is not plain, the denial says to use forward slashes
  for (const command of ['just doctest docs\\spec\\en\\x.md', 'just test-checked "a\\b"']) {
    const reason = hookAnswer({ tool_name: 'PowerShell', tool_input: { command }, cwd: Root }).hookSpecificOutput
      .permissionDecisionReason;
    assert.ok(argumentNote.test(reason) && reason.includes('forward slashes in paths'), `N1: refused with the hint: ${command}`);
    assert.ok(!genericText.test(reason), `N1: no generic text: ${command}`);
  }
  assert.strictEqual(answer('Bash', 'just doctest docs/spec/en/x.md'), null, 'a forward-slash path is plain');
  // B: a single leading `cd <plain word> &&` to an existing folder: just finds the justfile from there, so the recipe
  // that queues itself runs as written (the generic text asked for a run that nested it again)
  for (const command of ['cd scripts && just test', 'cd . && just test', 'cd tests && just test-checked "Name~A|Name~B"']) {
    assert.strictEqual(answer('Bash', command), null, `a recipe after a leading cd runs as written: ${command}`);
  }
  for (const command of [
    'cd scripts && just test --filter X',
    'cd nowhere-xyz && just test',
    'cd scripts && cd .. && just test',
    'cd scripts; just test',
  ]) {
    const denial = answer('Bash', command);
    assert.ok(denial !== null && denial.hookSpecificOutput.permissionDecision === 'deny', `still denied: ${command}`);
  }
  for (const command of [
    'node scripts/human/job-queue.js run --gpu -- "cd . && just test"',
    'node scripts/human/job-queue.js run -- "cd scripts && just test-checked"',
    'cd scripts && node scripts/human/job-queue.js run -- "just test"',
  ]) {
    const denial = answer('Bash', command);
    assert.ok(denial !== null && denial.hookSpecificOutput.updatedInput === undefined, `run -- cd && just <self-queueing> is denied: ${command}`);
    assert.ok(/queues itself: run it as it is, not through/.test(denial.hookSpecificOutput.permissionDecisionReason), command);
  }
  // Splatting and the stop-parsing token: PowerShell and the Antigravity path (which reads every command as PowerShell)
  for (const command of [
    "$x = ';', 'dotnet', 'build'; just test @x",
    "$env:E='; dotnet build'; just test --% %E%",
    "$env:E='; dotnet build'; just test-checked --% %E%",
    'just test @x',
  ]) {
    const claude = hookAnswer({ tool_name: 'PowerShell', tool_input: { command }, cwd: Root });
    assert.ok(claude !== null && claude.hookSpecificOutput.permissionDecision === 'deny', `PowerShell denies: ${command}`);
    assert.strictEqual(claude.hookSpecificOutput.updatedInput, undefined, `PowerShell does not queue: ${command}`);
    const antigravity = hookAnswer({ toolCall: { name: 'run_command', args: { CommandLine: command, Cwd: Root } } });
    assert.ok(antigravity !== null && antigravity.decision === 'deny', `Antigravity denies: ${command}`);
  }
  // The recipe's own `run --gpu` refuses a line that the arguments make outside the share language (a second
  // --filter, a --logger, a -p: property): the command is denied with the refusal, never allowed and never wrapped
  const refusedLine = /queues itself, but its own `run --gpu` would refuse these arguments:\n\[gpu-share\]/;
  for (const command of [
    'just test --filter FullyQualifiedName~A',
    'just test --logger trx',
    'just test -p:X=Y',
    'just test --results-directory d',
    'just test-differential-cuda --filter X',
    'just test --filter "Name~A" --no-build',
  ]) {
    const denial = answer('Bash', command);
    assert.ok(denial !== null, `the recipe's own run --gpu would refuse: ${command}`);
    assert.strictEqual(denial.hookSpecificOutput.updatedInput, undefined, `not wrapped: ${command}`);
    const reason = denial.hookSpecificOutput.permissionDecisionReason;
    assert.ok(refusedLine.test(reason), `the denial carries the refusal: ${command}`);
    assert.ok(reason.includes('--gpu-exclusive') && !genericText.test(reason), `own message only: ${command}`);
    assert.ok(reason.includes('Shared form with a name group: node scripts/human/job-queue.js run --gpu -- "dotnet test <project> --filter'), `the shared form is shown: ${command}`);
  }
  for (const command of [
    'just test',
    'just test --no-build',
    'just test -c Release',
    'just test -v n',
    'just test tests/X/X.csproj',
    'just test-differential-cuda --no-build',
    'just mutate gpumath main',
  ]) {
    assert.strictEqual(answer('Bash', command), null, `the line the recipe runs is accepted by run --gpu: ${command}`);
  }
  assert.deepStrictEqual(
    check('just mutate gpumath "a b"', 'pwsh').length > 0 && check('just test-checked "a`";x"', 'pwsh').length > 0,
    true,
    'pwsh: arguments that are not plain are not allowed',
  );
  // `run -- "just <recipe>"` for a recipe that queues itself: the recipe takes no turn of its own inside the job
  for (const command of [
    'node scripts/human/job-queue.js run --gpu -- "just test-category Runtime"',
    'node scripts/human/job-queue.js run -- "just test"',
    'node scripts/human/job-queue.js run --gpu-exclusive -- just test-checked',
    'node scripts/human/job-queue.js run -- just mutate gpumath',
    // the inner text is what the shell hands to job-queue.js; the recipe in a run is wrong whatever its arguments
    'node scripts/human/job-queue.js run --gpu -- "just test --filter \\"Name~A\\""',
    "node scripts/human/job-queue.js run --gpu -- 'just test --filter \"Name~A\"'",
    'node scripts/human/job-queue.js run --gpu -- "just test --no-build"',
    'node scripts/human/job-queue.js run -- "just test-checked \\"a;b\\""',
  ]) {
    assert.notDeepStrictEqual(check(command), [], `run -- just <self-queueing recipe> is denied: ${command}`);
    const denial = answer('Bash', command).hookSpecificOutput;
    assert.strictEqual(denial.updatedInput, undefined, `not rewritten: ${command}`);
    assert.ok(/queues itself: run it as it is, not through/.test(denial.permissionDecisionReason), command);
    assert.ok(!/must run through the job queue/.test(denial.permissionDecisionReason), `own wording: ${command}`);
  }
  for (const command of [
    'node scripts/human/job-queue.js run -- "just -f justfile test"',
    'node scripts/human/job-queue.js run -- "cd x && just test"',
    'node scripts/human/job-queue.js run --gpu -- "dotnet test X"',
    'node scripts/human/job-queue.js run -- "just env-info"',
  ]) {
    assert.deepStrictEqual(check(command), [], `run -- <not a self-queueing call> stays allowed: ${command}`);
  }

  // The same recipes called with an option before the recipe name are still queued from outside
  const recipeWithOption = [
    // --gpu, but `-f` is outside the share language that run --gpu accepts, so --gpu-exclusive
    ['Bash', 'just -f justfile test', false, ['--gpu-exclusive']],
    ['Bash', 'just -f justfile test-category Runtime', false, ['--gpu-exclusive']],
    ['PowerShell', 'just -f justfile test-category Runtime', false, ['--gpu-exclusive']],
    ['Bash', 'just -f justfile mutate gpumath', false, ['--gpu-exclusive']],
    ['Bash', 'just -f justfile mutate gpumath main', false, ['--gpu-exclusive']],
    ['Bash', 'just -f justfile mutate compiler', false, []],
    ['Bash', 'just -f justfile test-memory Kassyi.GSharp.Tests.Cpu', false, []],
    ['Bash', 'just -f justfile test-memory Kassyi.GSharp.Tests.Cuda', false, ['--gpu-exclusive']],
    ['Bash', 'just -f justfile fuzz-diff cpu 5', false, ['--weight', '2']],
  ];
  // A self-queueing recipe joined with a command that the hook would queue is not wrapped (inside `run` it would take
  // no GPU turn of its own, so its build would run in the turn): the command is denied, with the way out
  for (const command of [
    'dotnet build Henicos.slnx && just test',
    'just test && dotnet build Henicos.slnx',
    'just test-checked && dotnet test Kassyi.GSharp.Tests.Cpu --no-build',
    'git status && dotnet build Henicos.slnx && just test-memory X',
  ]) {
    const denial = answer('Bash', command).hookSpecificOutput;
    assert.strictEqual(denial.updatedInput, undefined, `a chain with a self-queueing recipe is not queued: ${command}`);
    assert.strictEqual(denial.permissionDecision, 'deny', `denied: ${command}`);
    assert.ok(/queues itself: run it as a command of its own/.test(denial.permissionDecisionReason), command);
  }
  for (const command of ['git status && just test', 'just test && just test-checked', 'just test | tee tmp/o.log']) {
    assert.strictEqual(answer('Bash', command), null, `a chain of allowed commands runs as written: ${command}`);
  }

  // T2: a queue run inside a queue run of a recipe that queues itself is as wrong as one run; an ordinary command is not
  const nestedRun = 'node scripts/human/job-queue.js run -- "node scripts/human/job-queue.js run -- \'just test\'"';
  const nestedDenial = answer('Bash', nestedRun);
  assert.ok(nestedDenial !== null && /queues itself: run it as it is/.test(nestedDenial.hookSpecificOutput.permissionDecisionReason), 'T2: nested run denied');
  assert.deepStrictEqual(
    checkDetailed('node scripts/human/job-queue.js run -- "node scripts/human/job-queue.js run -- \'dotnet test X\'"', 'bash'),
    [],
    'T2: an ordinary command in a nested run stays allowed',
  );
  // T3: two denials with the same text keep the one that has a message
  const sameText = answer('Bash', 'just -f justfile test; just test --filter X').hookSpecificOutput.permissionDecisionReason;
  assert.ok(/would refuse these arguments/.test(sameText), 'T3: the refusal is not lost behind the generic denial of the same text');
  // T4: a cd inside a substitution does not move the shell that runs the recipe
  assert.strictEqual(answer('Bash', 'echo "$(cd .)" && just test'), null, 'T4: cd in a substitution');
  assert.strictEqual(answer('Bash', 'echo "$(cd scripts)"; just test'), null, 'T4: another separator');
  assert.notStrictEqual(answer('Bash', 'cd . && cd .. && just test'), null, 'T4: a cd outside a substitution still counts');
  // T5, T6: the mixed-command guidance does not depend on a rewrite plan (Antigravity never plans one)
  for (const command of ['just test; dotnet build Henicos.slnx', 'cd scripts && just test && dotnet build Henicos.slnx', 'just test && dotnet build Henicos.slnx']) {
    const reason = answer('Bash', command).hookSpecificOutput.permissionDecisionReason;
    assert.ok(/queues itself: run it as a command of its own/.test(reason), `T5: Bash: ${command}`);
    const antigravity = hookAnswer({ toolCall: { name: 'run_command', args: { CommandLine: command, Cwd: Root } } });
    assert.ok(antigravity !== null && /queues itself: run it as a command of its own/.test(antigravity.reason ?? antigravity.permissionDecisionReason ?? JSON.stringify(antigravity)), `T5: Antigravity: ${command}`);
  }
  assert.ok(!/queues itself: run it as a command of its own/.test(answer('Bash', 'dotnet build Henicos.slnx').hookSpecificOutput.permissionDecisionReason), 'T5: no mixed note without a recipe that queues itself');
  // T-B: an attached value of env -C moves the directory of just too; T-E: a tilde the shell expands
  for (const command of ['env -C./scripts just test', 'env -C ./scripts just test', 'env -iC./scripts just test']) {
    assert.notStrictEqual(answer('Bash', command), null, `T-B: denied: ${command}`);
  }
  assert.strictEqual(answer('Bash', 'env -u CI just test'), null, 'T-B: other env options keep working');
  assert.notStrictEqual(answer('Bash', 'just test-differential-cpu ~/x'), null, 'T-E: ~/x is expanded by the shell');
  assert.strictEqual(answer('Bash', 'just test-differential-cpu HEAD~3'), null, 'T-E: HEAD~3 is a plain word');
  assert.strictEqual(answer('Bash', 'just test-differential-cpu "~/x"'), null, 'T-E: a quoted ~/x is literal');
  // T7, T10: the share refusal of one quoted command line is judged as that line; the example fits the shell
  {
    const plugin = JSON.parse(fs.readFileSync(path.join(Root, 'job-queue.config.json'), 'utf8')).plugins.find((p) => p.name === './scripts/human/job-queue-henicos');
    const line = 'dotnet test tests/Compiler/Kassyi.GSharp.Tests.Cuda --filter "(Name~A)&Category!=Stress&Category!=Benchmark&Category!=GpuTrap"';
    assert.strictEqual(henicosPlugin.sharedGpuRefusal([line], 'bash', plugin.options), null, 'T10: one word is the command text');
    assert.strictEqual(henicosPlugin.sharedGpuRefusal(line.match(/"[^"]*"|\S+/g).map((w) => w.replace(/"/g, '')), 'bash', plugin.options), null, 'T10: several words are argv');
    const refused = henicosPlugin.sharedGpuRefusal(['dotnet test x --filter Y'], 'pwsh', plugin.options);
    assert.ok(refused !== null && /run --gpu -- 'dotnet test <project> --filter "\(Name~A\)&Category!=Stress[^']*"'/.test(refused), 'T7: PowerShell example in single quotes');
    const bash = henicosPlugin.sharedGpuRefusal(['dotnet test x --filter Y'], 'bash', plugin.options);
    assert.ok(bash !== null && /run --gpu -- "dotnet test <project> --filter \\"\(Name~A\)/.test(bash), 'T7: Bash example keeps the escaped quotes');
    // T13: the --gpu examples of the queue README are accepted by the share language
    const readme = fs.readFileSync(path.join(Root, 'scripts', 'human', 'job-queue', 'README.md'), 'utf8');
    const examples = [...readme.matchAll(/^node scripts\/human\/job-queue\.js run --gpu -- "(.*)"\s*$/gm)].map((m) => m[1].replace(/\\"/g, '"'));
    assert.ok(examples.length >= 1, 'T13: the README has a --gpu example');
    for (const example of examples) {
      assert.strictEqual(henicosPlugin.sharedGpuRefusal([example], 'bash', plugin.options), null, `T13: README example is accepted: ${example}`);
    }
  }

  // The hook reads the justfile that `just` runs from the cwd of the payload
  const cwdPlain = fs.mkdtempSync(path.join(os.tmpdir(), 'cqc-henicos-cwd-'));
  try {
    fs.writeFileSync(
      path.join(cwdPlain, 'justfile'),
      'queue := "node scripts/human/job-queue.js run"\n\ntest *args:\n  dotnet test {{args}}\n',
    );
    const elsewhere = hookAnswer({ tool_name: 'Bash', tool_input: { command: 'just test' }, cwd: cwdPlain });
    assert.strictEqual(elsewhere.hookSpecificOutput.permissionDecision, 'deny', 'a plain recipe in the cwd justfile');
    assert.strictEqual(
      hookAnswer({ tool_name: 'Bash', tool_input: { command: 'just test' }, cwd: Root }),
      null,
      'the repository justfile queues its test recipe itself',
    );
  } finally {
    fs.rmSync(cwdPlain, { recursive: true, force: true });
  }

  for (const [tool, command, gpu, options] of recipeWithOption) {
    const kind = tool === 'PowerShell' ? 'pwsh' : 'bash';
    const output = answer(tool, command).hookSpecificOutput;
    assert.ok(output.updatedInput !== undefined, `should queue in ${kind}: ${command}`);
    const queued = output.updatedInput.command;
    assert.deepStrictEqual(check(queued, kind), [], `the queued form passes the hook: ${queued}`);
    assert.strictEqual(queuedText(queued, kind), command, `quoting round-trips in ${kind}: ${queued}`);
    assert.deepStrictEqual(queueOptions(queued), [...(gpu ? ['--gpu'] : []), ...options, '--shell', kind], command);
  }

  for (const [tool, command, gpu, options] of rewritten) {
    const kind = tool === 'PowerShell' ? 'pwsh' : 'bash';
    const output = answer(tool, command).hookSpecificOutput;
    assert.ok(output.updatedInput !== undefined, `should queue in ${kind}: ${command}`);
    const queued = output.updatedInput.command;
    assert.ok(queued.startsWith(Queue), `starts with the queue: ${queued}`);
    assert.deepStrictEqual(check(queued, kind), [], `the queued form passes the hook: ${queued}`);
    assert.strictEqual(queuedText(queued, kind), command, `quoting round-trips in ${kind}: ${queued}`);
    const expected = [...(gpu ? ['--gpu'] : []), ...options, '--shell', kind];
    assert.deepStrictEqual(queueOptions(queued), expected, `queue options of: ${command}`);
  }

  const fields = { timeout: 600000, run_in_background: true, description: 'Run', dangerouslyDisableSandbox: false };
  const fieldOut = answer('Bash', 'dotnet test Kassyi.GSharp.Tests.Cpu', fields).hookSpecificOutput;
  assert.deepStrictEqual(Object.keys(fieldOut).sort(), ['additionalContext', 'hookEventName', 'updatedInput']);
  assert.deepStrictEqual(fieldOut.updatedInput, { command: fieldOut.updatedInput.command, ...fields });
  assert.ok(fieldOut.additionalContext.includes(fieldOut.updatedInput.command));

  const intent = answer('Bash', 'dotnet test Kassyi.GSharp.Tests.Cpu # intent: run the CPU tests').hookSpecificOutput;
  assert.ok(intent.updatedInput.command.endsWith("Kassyi.GSharp.Tests.Cpu' # intent: run the CPU tests"));
  assert.strictEqual(queuedText(intent.updatedInput.command, 'bash'), 'dotnet test Kassyi.GSharp.Tests.Cpu');

  // All 3 splitBuilds cases
  const cuda = 'tests/Compiler/Kassyi.GSharp.Tests.Cuda';
  const splitCases = [
    [
      'Bash',
      `dotnet build ${cuda} -c Release && dotnet test ${cuda} -c Release --no-build --filter "Name~A|Name~B"`,
      `dotnet build ${cuda} -c Release`,
      `dotnet test ${cuda} -c Release --no-build --filter "Name~A|Name~B"`,
      '--gpu',
    ],
    [
      'Bash',
      `DiffEngine_Disabled=true dotnet build A && dotnet build ${cuda} && ` +
        `dotnet test ${cuda} --no-build && dotnet test Kassyi.GSharp.Tests.Cpu --no-build -p:X='it'"'"'s'`,
      `DiffEngine_Disabled=true dotnet build A && dotnet build ${cuda}`,
      `dotnet test ${cuda} --no-build && dotnet test Kassyi.GSharp.Tests.Cpu --no-build -p:X='it'"'"'s'`,
      '--gpu-exclusive', // a chain is outside the share language
    ],
    [
      'PowerShell',
      `dotnet build ${cuda} && dotnet test ${cuda} --no-build --filter "Name~it's"`,
      `dotnet build ${cuda}`,
      `dotnet test ${cuda} --no-build --filter "Name~it's"`,
      '--gpu-exclusive', // a quote inside FILTER is outside the share language
    ],
  ];
  for (const [tool, command, builds, tests, gpuFlag] of splitCases) {
    const kind = tool === 'PowerShell' ? 'pwsh' : 'bash';
    const intentComment = ' # intent: run the GPU tests';
    const output = answer(tool, command + intentComment).hookSpecificOutput;
    assert.ok(output.updatedInput !== undefined, `split should queue in ${kind}: ${command}`);
    const queued = output.updatedInput.command;
    assert.deepStrictEqual(check(queued, kind), [], `split queued form passes hook: ${queued}`);
    const at = queued.indexOf(` && ${Queue}`);
    assert.ok(queued.startsWith(Queue) && at > 0, `two queued runs joined by &&: ${queued}`);
    const first = queued.slice(0, at);
    const second = queued.slice(at + ' && '.length);
    assert.deepStrictEqual(queueOptions(first), ['--shell', kind]);
    assert.deepStrictEqual(queueOptions(second), [gpuFlag, '--shell', kind]);
    assert.strictEqual(queuedText(first, kind), builds);
    assert.ok(second.endsWith(intentComment));
    assert.strictEqual(queuedText(second, kind), tests);
    assert.ok(/held only for the tests/.test(output.additionalContext));
  }

  // All 28 plain denials
  const plain = [
    ['Bash', 'dotnet test Kassyi.GSharp.Tests.Cpu | tail -5'],
    ['Bash', 'dotnet test Kassyi.GSharp.Tests.Cpu; echo done'],
    ['Bash', 'dotnet test Kassyi.GSharp.Tests.Cpu || echo failed'],
    ['Bash', 'dotnet build X &'],
    ['Bash', 'dotnet build X\ndotnet test Kassyi.GSharp.Tests.Cpu'],
    ['Bash', 'dotnet build \\\n  X'],
    ['Bash', "cat <<'EOF' > a.txt\nx\nEOF\ndotnet build X"],
    ['Bash', 'dotnet test $(echo Kassyi.GSharp.Tests.Cpu)'],
    ['Bash', 'dotnet test `echo Kassyi.GSharp.Tests.Cpu`'],
    ['Bash', 'dotnet test Kassyi.GSharp.Tests.Cpu < input.txt'],
    ['Bash', 'cmd /c "dotnet test Kassyi.GSharp.Tests.Cpu"'],
    ['Bash', 'pwsh -c "dotnet test Kassyi.GSharp.Tests.Cpu"'],
    ['Bash', 'bash -c "dotnet test Kassyi.GSharp.Tests.Cpu"'],
    ['Bash', 'wsl -- dotnet test Kassyi.GSharp.Tests.Cpu'],
    ['Bash', '(dotnet build X)'],
    ['Bash', 'timeout 600 dotnet build X'],
    ['Bash', '"C:\\Program Files\\dotnet\\dotnet.exe" build X'],
    ['Bash', 'node scripts/human/gpu-lock.js -- "dotnet test X"'],
    ['Bash', 'node scripts/human/test-stability.js --count 3'],
    ['Bash', 'dotnet watch test Kassyi.GSharp.Tests.Cpu'],
    ['Bash', 'dotnet stryker'],
    ['Bash', 'cd tmp/worktree/x && just test'],
    ['Bash', 'X=/foo dotnet build X'],
    ['Bash', 'node scripts/human/job-queue.js run -- "dotnet build X" && dotnet test Kassyi.GSharp.Tests.Cpu'],
    ['PowerShell', '$o = dotnet test Kassyi.GSharp.Tests.Cpu'],
    ['PowerShell', '& dotnet test Kassyi.GSharp.Tests.Cpu'],
    ['PowerShell', 'dotnet test Kassyi.GSharp.Tests.Cpu --% -p:X=1'],
    ['PowerShell', "$b = @'\nx\n'@\ndotnet build X"],
  ];
  for (const [tool, command] of plain) {
    const denial = answer(tool, command).hookSpecificOutput;
    assert.strictEqual(denial.updatedInput, undefined, `should not queue: ${command}`);
    assert.strictEqual(denial.permissionDecision, 'deny', `should deny: ${command}`);
    assert.ok(!/--gpu when it does/.test(denial.permissionDecisionReason), `plain denial: ${command}`);
  }

  const elsewhere = hookAnswer({
    tool_name: 'Bash',
    tool_input: { command: 'dotnet build X' },
    cwd: os.tmpdir(),
  }).hookSpecificOutput;
  assert.strictEqual(elsewhere.permissionDecision, 'deny', 'no queue script in cwd');

  const prevCwd = process.cwd();
  let antigravity;
  try {
    process.chdir(Root);
    antigravity = hookAnswer({ toolCall: { name: 'run_command', args: { CommandLine: 'dotnet build X' } } });
  } finally {
    process.chdir(prevCwd);
  }
  assert.strictEqual(antigravity.decision, 'deny', 'Antigravity stays denied');

  const undecided = [
    'dotnet test',
    'dotnet test Henicos.slnx',
    'dotnet test tests/Compiler/Kassyi.GSharp.Tests.Integration', // a test project without GSharpTargetDialect
    'dotnet test Kassyi.GSharp.Tests.Cpu && dotnet test Kassyi.ZeroAlloc.Linq.Tests',
    'dotnet msbuild Henicos.slnx -t:VSTest',
    // The shell expands $P after the hook, so a dry run would read another argument
    'just -f justfile mutate $P',
    'just -f justfile test-memory $PROJ',
    'just -f justfile test-memory',
  ];
  for (const command of undecided) {
    const denial = answer('Bash', command).hookSpecificOutput;
    assert.strictEqual(denial.updatedInput, undefined, `should not queue: ${command}`);
    assert.ok(/--gpu when it does/.test(denial.permissionDecisionReason), `should mention --gpu: ${command}`);
    assert.ok(/--gpu-exclusive/.test(denial.permissionDecisionReason), `should mention --gpu-exclusive: ${command}`);
  }
}

function checkWithoutHenicosFallsBackToUndecided(assert, createEngine) {
  const tmpDir = fs.mkdtempSync(path.join(os.tmpdir(), 'cqc-no-henicos-'));
  try {
    fs.mkdirSync(path.join(tmpDir, 'scripts', 'human'), { recursive: true });
    fs.writeFileSync(path.join(tmpDir, 'scripts', 'human', 'job-queue.js'), '// stub\n');
    const configPath = path.join(tmpDir, 'job-queue.config.json');
    fs.writeFileSync(
      configPath,
      JSON.stringify({
        version: 1,
        entry: 'scripts/human/job-queue.js',
        plugins: [{ name: 'dotnet' }, { name: 'agents' }],
      }),
    );
    const engine = createEngine({ configPath: fs.realpathSync.native(configPath), tolerant: false });
    for (const proj of ['Kassyi.GSharp.Tests.Cpu', 'Kassyi.GSharp.Tests.Cuda']) {
      const out = engine.hookAnswer({
        tool_name: 'Bash',
        tool_input: { command: `dotnet test ${proj}` },
        cwd: fs.realpathSync.native(tmpDir),
      }).hookSpecificOutput;
      assert.strictEqual(out.permissionDecision, 'deny', `without henicos, ${proj} is denied`);
      assert.ok(/--gpu when it does/.test(out.permissionDecisionReason), `without henicos, ${proj} undecided`);
    }
  } finally {
    fs.rmSync(tmpDir, { recursive: true, force: true });
  }
}

function checkCustomTestsDirIsolation(assert, createEngine) {
  const tmpDir = fs.realpathSync.native(fs.mkdtempSync(path.join(os.tmpdir(), 'cqc-testsdir-')));
  try {
    fs.mkdirSync(path.join(tmpDir, 'scripts', 'human'), { recursive: true });
    fs.writeFileSync(path.join(tmpDir, 'scripts', 'human', 'job-queue.js'), '// stub\n');
    const henicosCopy = path.join(tmpDir, 'scripts', 'human', 'job-queue-henicos');
    fs.mkdirSync(henicosCopy, { recursive: true });
    fs.copyFileSync(path.join(__dirname, 'hook-rules.js'), path.join(henicosCopy, 'hook-rules.js'));
    fs.copyFileSync(path.join(__dirname, 'target-dialect.js'), path.join(henicosCopy, 'target-dialect.js'));
    const customProj = path.join(tmpDir, 'custom-tests', 'Cat', 'MyGpu.Tests');
    fs.mkdirSync(customProj, { recursive: true });
    fs.writeFileSync(
      path.join(customProj, 'MyGpu.Tests.csproj'),
      '<Project><PropertyGroup><GSharpTargetDialect>Cuda</GSharpTargetDialect></PropertyGroup></Project>',
    );
    const configPath = path.join(tmpDir, 'job-queue.config.json');
    fs.writeFileSync(
      configPath,
      JSON.stringify({
        version: 1,
        entry: 'scripts/human/job-queue.js',
        plugins: [
          { name: './scripts/human/job-queue-henicos', options: { testsDir: 'custom-tests' } },
          { name: 'dotnet' },
          { name: 'agents' },
        ],
      }),
    );
    const customEngine = createEngine({ configPath: fs.realpathSync.native(configPath), tolerant: false });
    const defaultEngine = createEngine({ tolerant: false });
    const out = customEngine.hookAnswer({
      tool_name: 'Bash',
      tool_input: { command: 'dotnet test MyGpu.Tests' },
      cwd: tmpDir,
    }).hookSpecificOutput;
    assert.ok(
      out.updatedInput && out.updatedInput.command.includes('--gpu --shell bash'),
      'custom testsDir option queues GPU test',
    );
    const defaultOut = defaultEngine.hookAnswer({
      tool_name: 'Bash',
      tool_input: { command: 'dotnet test Kassyi.GSharp.Tests.Cpu' },
      cwd: Root,
    }).hookSpecificOutput;
    assert.ok(
      defaultOut.updatedInput && !defaultOut.updatedInput.command.includes('--gpu'),
      'default engine testsDir unaffected by custom engine instance',
    );
  } finally {
    fs.rmSync(tmpDir, { recursive: true, force: true });
  }
}

function checks(assert, { createEngine }) {
  assert.throws(() => henicosPlugin.rules(123), /options must be an object/);
  assert.throws(() => henicosPlugin.rules({ testsDir: '' }), /testsDir must be a string/);
  checkTestProjectGuards(assert);
  checkRealConfigIntegration(assert, createEngine);
  checkWithoutHenicosFallsBackToUndecided(assert, createEngine);
  checkCustomTestsDirIsolation(assert, createEngine);
}

module.exports = { checks };
