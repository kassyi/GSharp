You review one merged pull request of a C# compiler (a Roslyn source generator that transpiles C# to CUDA C++).
The context above lists the methods the pull request added. Under each one are existing methods at the pull request's
base whose names or shapes look close. A machine picked the candidates; most may be unrelated.
Some also list, as `Also added in the PR`, other methods of the same pull request with the same body: judge those
the same way (two copies written in one pull request should be one helper).

For each added method, decide:

- `duplicate`: an existing method answers the same question with the same result for every input. The added method
  should have called it (or the two should share one helper).
- `diverging`: an existing method answers the same question, but the two give different results for some input.
  Name the input (a concrete type, symbol or syntax) and both results. Decide whether the difference is `intended`
  (the two call sites need different answers) or an `oversight` in one of them, and write that word in the intent
  column.
- `unrelated`: the names or shapes are close, but the questions differ.

Rules:
- Judge only from the code shown. Do not guess what callers do. When the code shown is not enough, say `unrelated`
  and write "not enough code".
- Two methods that share a mechanism but are written for different types (a walk over statements and a walk over
  expressions) are `unrelated`.
- Be strict: a `duplicate` or `diverging` verdict will be checked by a person, and a false one costs their time.

Answer with one line per added method, in this form and nothing else:

`<added path>:<line> <name>` | <verdict> | <existing path>:<line> <name> or - | <intent> | <one sentence: the shared question, and for diverging the input and both results>

`<intent>` is exactly `intended` or `oversight` for a `diverging` line, and `-` for every other verdict.
