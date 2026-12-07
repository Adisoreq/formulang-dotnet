# FormuLang.NET.Core

.NET implementation of the [**FormuLang**](https://github.com/Adisoreq/FormuLang) formula language, **Core** standard `core-1.3`.

A host application embeds the interpreter and lets its users write text formulas:

```php
$principal := 1000
$rate := 0.05
FORMAT("After 10 years: {:.2}", [$principal * (1 + $rate) ^ 10])
```

The library runs the execution pipeline of the standard (validation → metadata reading → clean-up → tokenization → parsing → evaluation) and returns a single result value. Every stage can be replaced with your own implementation of its interface from [FormuLang.NET.Abstractions](https://www.nuget.org/packages/FormuLang.NET.Abstractions).

## Usage

```csharp
using FormuLang.NET.Core.Processing;
using Environment = FormuLang.NET.Core.Structures.Environment;

var environment = Environment.Create();   // Core functions, constants and variables
var executor = Executor.Create();

ExecutionResult result = executor.Execute("SUM(MAP([1, 2, 3], (x) => x ^ 2))", environment);

Console.WriteLine(result.Successful ? result.ToString() : result.Error.ToString());   // 14
```

## Features

- Every function, procedure, error and operator of `core-1.3`, including delegate calls (`$f(x)`), the memory of the Iteration and Time Contexts (`STORE`, `RECALL`, `CLEAR`, `HISTORY`), the short circuit of `AND` / `OR`, the missing values (`null > 1` is `false`, `null + 1` is `null`) and the array and object functions that return a copy (`APPEND`, `INSERT`, `PUT`, `REMOVE`, `VALUES`, `ENTRIES`, `FROM_ENTRIES`, `GET` with a fallback): arithmetic, logic, text (Unicode code points), arrays, lambdas, objects, trigonometry, `FORMAT` and the time functions (`DATE`, `FORMAT_TIME`, `YEAR` ... `MILLISECOND`).
- Line comments `#` and scoped comments `<# ... #>`.
- Context types: **Default Context** (`Context`), **Iteration Context** (`IterationContext`, `Executor.ExecuteIterations`) and **Time Context** (`TimeContext`, `Executor.CreateFrameRunner` for animations and simulations).
- `NOW` read once per execution from a `TimeProvider` (or pinned with `Environment.SetNow`), `@time_offset` for local time.
- Validation that reports every problem at once, with line and column.
- Metadata blocks `<@ { ... } @>`, warnings of the preparation (`UNUSED_VALUE`, `CONTINUED_LINE`, `METADATA_TYPE`, `METADATA_CONTEXT`), prepared formulas for hot executions (`Executor.Prepare`, `Evaluate`) and resumed iterations (`ResumeIterations`, `IterationContext.SaveState`).
- Parameter specifications read from the metadata and their normalization (`FormuLang.NET.Core.Model`).
- Hooks for extension standards: overloads added to the Core functions (`Environment.ExtendFunction`, `OverloadGuard`, `ArgumentTemplate.OneOf`), syntax (`EnableSyntax`, the unit literals of Units), environment checks and warnings. Used by [FormuLang.NET.Extensions.Algebra](https://www.nuget.org/packages/FormuLang.NET.Extensions.Algebra) and [FormuLang.NET.Extensions.Units](https://www.nuget.org/packages/FormuLang.NET.Extensions.Units).

## Links

- [Documentation](https://github.com/Adisoreq/formulang-dotnet/blob/main/docs/README.md) · [Getting started](https://github.com/Adisoreq/formulang-dotnet/blob/main/docs/getting-started.md) · [Conformance](https://github.com/Adisoreq/formulang-dotnet/blob/main/docs/conformance.md) · [Changelog](https://github.com/Adisoreq/formulang-dotnet/blob/main/CHANGELOG.md)
- [FormuLang standard](https://github.com/Adisoreq/FormuLang)
- [Web preview](https://adisoreq.github.io/formulang-dotnet/)
