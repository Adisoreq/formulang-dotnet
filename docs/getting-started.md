# Getting started

> [!NOTE]
> FormuLang.NET `1.4` implements the standards `core-1.3` and `stock-1.3` (and so `core-1.0` - `core-1.2` and `stock-1.0` - `stock-1.2`, with which they are backward compatible), the extension standards `algebra-1.0` and `units-1.0`, and the formula models of the standard. Within `1.x` the public API changes only in a backward-compatible way.

## Requirements

- [.NET SDK 8.0](https://dotnet.microsoft.com/download) or newer.

## Installation

```bash
dotnet add package FormuLang.NET.Core
```

For the Stock standard (candles, indicators, patterns, strategies):

```bash
dotnet add package FormuLang.NET.Extensions.Stock
```

For the Algebra standard (vectors and matrices) and the Units standard (units of measure):

```bash
dotnet add package FormuLang.NET.Extensions.Algebra
```

```bash
dotnet add package FormuLang.NET.Extensions.Units
```

## Building from source

```bash
git clone https://github.com/Adisoreq/formulang-dotnet.git
```

```bash
dotnet build FormuLang.NET.sln
```

## CalculatorCLI

[CalculatorCLI](../samples/CalculatorCLI) executes a formula in a Core environment with the Stock, Algebra and Units standards (`CANDLE`, `DOT`, `SOLVE`, `250cm`, `CONVERT`, ...) and prints the result, or the error that stopped the execution. Text literals may contain Unicode characters.

```bash
dotnet run --project samples/CalculatorCLI -- "2 + 2 * 2"
```

```bash
dotnet run --project samples/CalculatorCLI -- -f samples/CalculatorCLI/examples/statistics.fl
```

More examples: [time.fl](../samples/CalculatorCLI/examples/time.fl) (time functions), [text.fl](../samples/CalculatorCLI/examples/text.fl) (Unicode texts and `FORMAT`), [candles.fl](../samples/CalculatorCLI/examples/candles.fl) (candles and scoped comments), [vectors.fl](../samples/CalculatorCLI/examples/vectors.fl) (Algebra), [units.fl](../samples/CalculatorCLI/examples/units.fl) (Units).

Without arguments it starts an interactive mode: type a formula (it may have several lines) and press Enter on an empty line to execute it. A formula can also be piped through the standard input. The exit code is `0` on success and `1` when the execution was aborted by an error.

## WebPreview

[WebPreview](../samples/WebPreview) is a Blazor WebAssembly editor that executes formulas of the Core, Stock, Algebra and Units standards in the browser, in every context type: frames played as time passes for the Time Context, and a candlestick chart for the Stock contexts.

```bash
dotnet run --project samples/WebPreview
```

## Executing a formula

`Executor` runs the whole [execution](https://github.com/Adisoreq/FormuLang/blob/main/docs/semantics/execution.md): validation, clean-up, tokenization, parsing, evaluation and finalization.

```csharp
using FormuLang.NET.Core.Processing;
using Environment = FormuLang.NET.Core.Structures.Environment;

var environment = Environment.Create();
var executor = Executor.Create();

ExecutionResult result = executor.Execute("$r := 2.5\nPI * $r ^ 2", environment);

if (result.Successful)
    Console.WriteLine(result.Value);            // 19.634954084936208
else
    Console.WriteLine(result.Error);            // e.g. [UNDEFINED_ERROR (12)] Variable "r" has no value.
```

| Property | Description |
| :------- | :---------- |
| `Value` | Result of the last sequence, or the **Error** that aborted the execution. |
| `Error` | The **Error** that aborted the execution, or `SUCCESS`. |
| `Successful` | `true` if the execution was not aborted. |
| `ValidationErrors` | Every problem found by validation; validation reports all of them at once. |
| `Context` | The context the formula was executed in. |

### Errors are values

A formula never throws. Every problem is an **Error** value with a code from the [Core error list](https://github.com/Adisoreq/FormuLang/blob/main/docs/standards/core/errors/README.md). The execution is aborted when an **Error** reaches the root of a sequence, unless the formula sets `@suppress_errors = true`.

## Environment and context

The **environment** is the global configuration of the host application. `Environment.Create()` supports the Core standard: all its functions and procedures, the constants `STANDARDS`, `E`, `PI`, `PHI`, `TRUE`, `FALSE`, `NULL`, and the variables `array_indexing` and `suppress_errors`.

A **context** holds the data of an execution: the context (`$`) variables, and copies of the environment (`@`) variables, so a formula never changes the environment itself.

```csharp
using FormuLang.NET.Abstractions.Structures;
using FormuLang.NET.Core.Primitives;
using FormuLang.NET.Core.Structures;

// Data provided by the host application
var context = Context.Create(environment);
context.InitVariable("price", Value.Number(120, "120"));
context.InitConstant("TAX", Value.Number(0.23, "0.23"));

executor.Execute("ROUND($price * (1 + TAX), 2)", context).Value;   // 147.6
```

`Execute(formula, environment)` creates a new **disposable** context for every execution. To keep variables between executions, create a **persistent** context and pass it every time:

```csharp
var counter = Context.Create(environment, ContextType.Persistent);

executor.Execute("$n := 0\n$n = $n + 1", counter);
executor.Execute("$n := 0\n$n = $n + 1\n$n", counter).Value;      // 2
```

### Custom context types

The host application chooses the type of the context, because it is the host that has the data a formula works on (docs of the standard: [pre-execution](https://github.com/Adisoreq/FormuLang/blob/main/docs/semantics/pre-execution.md)). A context type that provides its own constants derives from `Context` and loads them in `LoadContextData()`, which runs once, before the first execution:

```csharp
using FormuLang.NET.Abstractions.Primitives;

class CandleContext(IEnvironment environment, double[] close) : Context(environment, ContextType.Persistent)
{
    protected override void LoadContextData()
    {
        SetConstant("CLOSE", Value.Array(close.Select(c => (IValue)Value.Number(c, "")), "CLOSE"));
        SetConstant("N", Value.Number(close.Length, "N"));
        SetConstant("I", Value.Number(0, "I"));
    }

    // Loop context: the host moves the iteration; a formula can never change a constant
    public void MoveTo(int i) => SetConstant("I", Value.Number(i, "I"));
}
```

```csharp
double[] close = [10, 12, 11, 15];
var candles = new CandleContext(environment, close);

for (int i = 0; i < close.Length; i++)
{
    candles.MoveTo(i);
    var average = executor.Execute("$sum := 0\n$sum = $sum + CLOSE[I]\n$sum / (I + 1)", candles).Value;
    Console.WriteLine(average);                                   // 10, 11, 11, 12
}
```

A formula that uses `CLOSE` in a basic Core context results in `UNKNOWN_SYMBOL_ERROR`. To check the supported standards at the start of a formula, use `REQUIRE`.

### Iteration and Time Context

The Core standard defines two context types for formulas executed many times. `Executor` parses the formula once and evaluates it for every iteration or frame:

```csharp
// Iteration Context: I, N, PREV
var powers = executor.ExecuteIterations("IF(ISNULL(PREV), 1, PREV * 2)", IterationContext.Create(environment, 5));
// 1, 2, 4, 8, 16

// Time Context: TIME_S, TIME_MS, DTIME_S, DTIME_MS, FRAME, PREV; the host decides when the next frame starts
FrameRunner runner = executor.CreateFrameRunner("MIN(IF(ISNULL(PREV), 0, PREV) + 5 * DTIME_S, 100)", TimeContext.Create(environment));
runner.NextFrame(0);      // 0
runner.NextFrame(0.5);    // 2.5 (DTIME_S = 0.5)
runner.NextFrame(1.25);   // 6.25
```

### Time

`NOW` is the current time (Unix time in milliseconds, UTC), read once in the pre-execution of every execution from `Environment.TimeProvider` (`TimeProvider.System` by default). For deterministic results, pin it:

```csharp
environment.SetNow(1795431080123);                     // 2026-11-23 10:51:20.123 UTC
executor.Execute("FORMAT_TIME(NOW, \"YYYY-MM-DD hh:mm\")", environment).Value;   // "2026-11-23 10:51"
```

The time functions use the local time given by the `@time_offset` environment variable, in minutes from UTC (default `0`).

## Custom functions

A named function has one or more overloads, each with an argument template and an implementation. Register it in the environment to make it available to formulas:

```csharp
using FormuLang.NET.Core.Functions;

var hypot = new Function("HYPOT",
[
    new FunctionOverload(
        [ArgumentTemplate.Of("a", Types.Number), ArgumentTemplate.Of("b", Types.Number)],
        (args, context) => Value.Number(Math.Sqrt(Math.Pow(args[0].As<double>(), 2) + Math.Pow(args[1].As<double>(), 2)), "")),
]);

environment.RegisterFunction(hypot);
executor.Execute("HYPOT(3, 4)", environment).Value;               // 5
```

The arguments are matched against the overloads in order. If none matches, the call returns the leftmost **Error** argument, or an `ARGUMENT_ERROR` value, and the implementation is not called.

A function that only computes its result from its arguments, and changes nothing in the context or in the host application, can be marked with `SideEffectFree = true`:

```csharp
var hypot = new Function("HYPOT", [/* overloads */]) { SideEffectFree = true };
```

`IF` receives both branches computed (the Core standard), so the branch that is not selected is computed only for its side effects. In a sequence where every function is side-effect free, the evaluator skips that branch, which gives the same result much faster, e.g. in an indicator that computes its first value differently: `IF(ISNULL(PREV), AVG(...), PREV + ...)`. All Core and Stock functions are side-effect free. A function that is not marked (the default), e.g. one that records diagnostics in the host application, is always called, and so is every function in the same sequence.

Values must not be changed by the host application, neither with `SetValue` nor through the array of an Array value (`value.Raw`): many are shared, e.g. `null`, `true`, `false`, `SUCCESS` and the elements of `CLOSE` in every iteration. The shared `null`, `true`, `false` and `SUCCESS` refuse `SetValue` with an `OPERATION_ERROR`.

An extension standard implements `IStandard` and is registered with `environment.RegisterStandard(standard)`, which adds its identifier to `STANDARDS`, its extended types and its functions. It can also add overloads to the functions it requires (`Environment.ExtendFunction`, checked after their overloads, in this environment only), syntax (`EnableSyntax`), environment checks (`RegisterEnvironmentCheck`) and warnings (`RegisterWarningCheck`), as Algebra and Units do ([Architecture](architecture.md#extension-standards)).

## The Algebra and Units extensions

```csharp
using FormuLang.NET.Extensions.Algebra;
using FormuLang.NET.Extensions.Units;

var environment = Environment.Create();
environment.RegisterAlgebra();   // element-wise + - * /, ZEROS, DOT, MATMUL, DET, INVERSE, SOLVE, ..., algebra-1.0
environment.RegisterUnits();     // Units.Quantity, 250cm, QTY, CONVERT, EQUIV, CUSTOM_UNITS, ..., units-1.0

var executor = Executor.Create();
executor.Execute("SOLVE([[2, 1], [1, 3]], [3, 5])", environment).Value;    // [0.8, 1.4]
executor.Execute("$time = 1h + 30min\n120km / $time", environment).Value;  // { value: 80, unit: "km/h" }

// Units of the host application: an Array of Objects in the environment constant CUSTOM_UNITS,
// e.g. { symbol: "EUR" } and { symbol: "PLN", unit: "EUR", factor: 0.23 }
environment.SetConstant(UnitsStandard.CustomUnitsConstant, Value.Array(customUnits, ""));
```

Both standards add overloads to the Core functions only for arguments that matched no overload before, so a formula that gives a value without them gives the same value with them. A unit literal (`250cm`) is read only in an environment with Units; without it, it is a `SYNTAX_ERROR` whose message names `units-1.0`. A custom unit that does not meet the rules is an `ENVIRONMENT_ERROR` of the validation before the execution.

## Running single stages

Every stage is an interface in `FormuLang.NET.Abstractions.Processing` with a Core implementation in `FormuLang.NET.Core.Processing`. They can be used on their own, or replaced in the executor (`WithValidator`, `WithCleaner`, `WithTokenizer`, `WithParser`, `WithEvaluator`):

```csharp
ValidationResult validation = Validator.Validate("ADD(1, 2]", environment);   // all problems at once
CleanUpResult cleaned = Cleaner.CleanUp("$x = 2 # comment");
TokenizationResult tokens = Tokenizer.Tokenize(cleaned.Result);
ParsingResult parsed = Parser.ForEnvironment(environment).Parse(tokens.Tokens);

foreach (var sequence in parsed.Sequences)
    Console.WriteLine(sequence.Root.Key);                                      // SET($x,2)
```

A `ParsingResult` can be evaluated many times, e.g. in a loop over a persistent context, without repeating the earlier stages:

```csharp
var evaluator = new Evaluator();
EvaluationResult evaluation = evaluator.Evaluate(parsed, context);
```
