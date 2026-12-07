using FormuLang.NET.Abstractions.Functions;
using FormuLang.NET.Abstractions.Structures;
using FormuLang.NET.Core.Primitives;
using FormuLang.NET.Core.Standards;
using FormuLang.NET.Core.Structures;

namespace FormuLang.NET.Extensions.Algebra
{
    /// <summary>
    /// The Algebra standard, <c>algebra-1.0</c> (docs/standards/algebra/README.md): vectors and matrices as plain Arrays.
    /// It adds no types. Register it with <see cref="AlgebraEnvironmentExtensions.RegisterAlgebra"/>.
    /// </summary>
    public sealed class AlgebraStandard : IStandard
    {
        public const string Identifier = "algebra-1.0";

        /// <summary>
        /// Required Core standard, in the <c>REQUIRE</c> format.
        /// </summary>
        public const string RequiredCore = "core-1.3+";

        /// <summary>The Core functions that Algebra adds element-wise overloads to (docs/standards/algebra/README.md).</summary>
        public static IReadOnlyList<string> ElementwiseFunctions { get; } = ["ADD", "SUB", "MUL", "DIV"];

        /// <summary>The Core function of the unary <c>-</c>, with an Algebra overload for an Array.</summary>
        public const string NegationFunction = "NEG";

        public string ID => "algebra";

        public IStandardVersion Version { get; } = new StandardVersion { Major = 1, Minor = 0 };

        public string Name => "Algebra";

        public IEnumerable<string> ExtendedTypes => [];

        public IAbstractTree<string> ExtendedTypeTree { get; } = new AbstractTree<string>(Types.ObjectName, Types.ObjectName);

        public IEnumerable<IFunction> NamedFunctions { get; } = AlgebraFunctions.Create();

        /// <summary>
        /// Checks that the environment supports the required Core standard (<c>core-1.3+</c>).
        /// </summary>
        public static bool IsCoreSupported(IEnvironment environment)
            => environment.Standards.Any(s => CoreProcedures.Satisfies(s, "core", ["1", "3+"]));
    }

    public static class AlgebraEnvironmentExtensions
    {
        /// <summary>
        /// Adds the Algebra standard to an environment: <c>algebra-1.0</c> in <c>STANDARDS</c>, the functions of the
        /// standard, and the element-wise overloads of <c>ADD</c>, <c>SUB</c>, <c>MUL</c>, <c>DIV</c> and <c>NEG</c>,
        /// checked after the overloads these functions have (in this environment only).
        /// </summary>
        /// <exception cref="InvalidOperationException">
        /// The environment does not support <c>core-1.3+</c>, or a function of the standard is already defined (e.g. the
        /// standard is already registered, or the host application has a function <c>TRACE</c>; conformance I46).
        /// </exception>
        public static AlgebraStandard RegisterAlgebra(this Core.Structures.Environment environment)
        {
            if (!AlgebraStandard.IsCoreSupported(environment))
                throw new InvalidOperationException($"The Algebra standard requires {AlgebraStandard.RequiredCore}.");

            var standard = new AlgebraStandard();
            environment.RegisterStandard(standard);

            foreach (string name in AlgebraStandard.ElementwiseFunctions)
                environment.ExtendFunction(name, Elementwise.Overloads(environment.GetFunction(name)!));

            environment.ExtendFunction(AlgebraStandard.NegationFunction,
                Elementwise.NegationOverloads(environment.GetFunction(AlgebraStandard.NegationFunction)!));

            return standard;
        }
    }
}
