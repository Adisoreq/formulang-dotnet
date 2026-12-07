# FormuLang.NET.Extensions.Algebra

**Algebra** standard (`algebra-1.0`) of [FormuLang.NET](https://github.com/Adisoreq/formulang-dotnet): vectors and matrices in [**FormuLang**](https://github.com/Adisoreq/FormuLang) formulas. A vector is a plain Array of Numbers and a matrix is an Array of its rows, so a formula needs no new type.

## Usage

```csharp
using FormuLang.NET.Core.Processing;
using FormuLang.NET.Extensions.Algebra;
using Environment = FormuLang.NET.Core.Structures.Environment;

var environment = Environment.Create();
environment.RegisterAlgebra();   // element-wise + - * /, ZEROS, DOT, MATMUL, DET, INVERSE, SOLVE, ..., algebra-1.0

var executor = Executor.Create();
Console.WriteLine(executor.Execute("[1, 2] * [3, 4]", environment).Value);                 // [3, 8]
Console.WriteLine(executor.Execute("SOLVE([[2, 1], [1, 3]], [3, 5])", environment).Value); // [0.8, 1.4]
```

The overloads of `ADD`, `SUB`, `MUL`, `DIV` and `NEG` are added after the Core overloads, in this environment only, so a formula that gives a value without Algebra gives the same value with it.

## Features

- Element-wise arithmetic of Arrays with `+`, `-`, `*`, `/` and the unary `-` (`[[1, 2], [3, 4]] * 2`), also of nested Arrays and with `null`.
- `ZEROS`, `IDENTITY`, `SHAPE`, `ISVEC`, `ISMAT`, `COLUMN`, `DOT`, `CROSS`, `NORM`, `NORMALIZE`, `MATMUL`, `TRANSPOSE`, `TRACE`, `DET`, `INVERSE`, `SOLVE`.
- The Gaussian elimination of the standard step by step (`Elimination.Eliminate`, `Elimination.BackSubstitute`), with the same floating-point operations as every other implementation: `DET([[2, -3, 1], [2, 0, -1], [1, 4, 5]])` is `48.99999999999999`.

[Algebra standard](https://github.com/Adisoreq/FormuLang/blob/main/docs/standards/algebra/README.md) · [Conformance](https://github.com/Adisoreq/formulang-dotnet/blob/main/docs/conformance.md) · [Changelog](https://github.com/Adisoreq/formulang-dotnet/blob/main/CHANGELOG.md)
