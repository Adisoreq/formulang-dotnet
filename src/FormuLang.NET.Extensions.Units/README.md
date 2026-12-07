# FormuLang.NET.Extensions.Units

**Units** standard (`units-1.0`) of [FormuLang.NET](https://github.com/Adisoreq/formulang-dotnet): numbers with units of measure in [**FormuLang**](https://github.com/Adisoreq/FormuLang) formulas. A quantity (`Units.Quantity`) carries its unit through the arithmetic, so `120km / 1.5h` is `80km/h`.

## Usage

```csharp
using FormuLang.NET.Core.Primitives;
using FormuLang.NET.Core.Processing;
using FormuLang.NET.Extensions.Units;
using Environment = FormuLang.NET.Core.Structures.Environment;

var environment = Environment.Create();
environment.RegisterUnits();   // Units.Quantity, 250cm, QTY, CONVERT, EQUIV, CUSTOM_UNITS, ..., units-1.0

var executor = Executor.Create();
Console.WriteLine(executor.Execute("$time = 1h + 30min\n120km / $time", environment).Value);   // { value: 80, unit: "km/h" }
Console.WriteLine(executor.Execute("ROUND(CONVERT(20C, \"F\"), 2)", environment).Value);       // { value: 68, unit: "F" }

// Units of the host application: an Array of Objects in the environment constant CUSTOM_UNITS,
// e.g. { symbol: "EUR" } and { symbol: "PLN", unit: "EUR", factor: 0.23 }
environment.SetConstant(UnitsStandard.CustomUnitsConstant, Value.Array(customUnits, ""));
```

The overloads of the Core functions are added after their Core overloads, in this environment only, so a formula that gives a value without Units gives the same value with it. A unit literal (`250cm`) is read only in an environment with Units; without it, it is a `SYNTAX_ERROR` whose message names `units-1.0`.

## Features

- Unit literals (`250cm`, `100km/h`, `9.81m/s^2`) and `QTY(value, unit)`; a `/` with spaces around it divides (`10m / $s`).
- The catalog of the standard with the SI and binary prefixes (`Catalog`), unit expressions in the canonical form (`UnitSystem`, `UnitExpression`) and the conversion of the standard (`Conversion.Convert`), temperatures included.
- Dimensions carried through `+`, `-`, `*`, `/`, `^`, `ABS`, `ROUND`, `SQRT`, the comparisons, `MIN`, `MAX`, `SUM` and `AVG`; a result without a dimension is a Number.
- `QTY`, `CONVERT`, `ISQTY`, `COMPATIBLE`, `EQUIV`, the custom units of the host application (`CUSTOM_UNITS`, checked before an execution) and the warning `QUANTITY_EQUALITY`.

[Units standard](https://github.com/Adisoreq/FormuLang/blob/main/docs/standards/units/README.md) · [Conformance](https://github.com/Adisoreq/formulang-dotnet/blob/main/docs/conformance.md) · [Changelog](https://github.com/Adisoreq/formulang-dotnet/blob/main/CHANGELOG.md)
