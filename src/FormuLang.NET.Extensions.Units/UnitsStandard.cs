using FormuLang.NET.Abstractions.Functions;
using FormuLang.NET.Abstractions.Processing;
using FormuLang.NET.Abstractions.Structures;
using FormuLang.NET.Core;
using FormuLang.NET.Core.Primitives;
using FormuLang.NET.Core.Standards;
using FormuLang.NET.Core.Structures;

namespace FormuLang.NET.Extensions.Units
{
    /// <summary>
    /// The Units standard, <c>units-1.0</c> (docs/standards/units/README.md): numbers with units of measure. Register it
    /// with <see cref="UnitsEnvironmentExtensions.RegisterUnits"/>.
    /// </summary>
    public sealed class UnitsStandard : IStandard
    {
        public const string Identifier = "units-1.0";

        /// <summary>
        /// Required Core standard, in the <c>REQUIRE</c> format.
        /// </summary>
        public const string RequiredCore = "core-1.3+";

        /// <summary>The extended type of a quantity (docs/standards/units/types/Quantity.md).</summary>
        public const string QuantityType = "Units.Quantity";

        /// <summary>The environment constant of the custom units of the host application.</summary>
        public const string CustomUnitsConstant = "CUSTOM_UNITS";

        public string ID => "units";

        public IStandardVersion Version { get; } = new StandardVersion { Major = 1, Minor = 0 };

        public string Name => "Units";

        public IEnumerable<string> ExtendedTypes => [QuantityType];

        public IAbstractTree<string> ExtendedTypeTree { get; }

        public IEnumerable<IFunction> NamedFunctions { get; } = UnitsFunctions.Create();

        public UnitsStandard()
        {
            var tree = new AbstractTree<string>(Types.ObjectName, Types.ObjectName);
            tree.AddNode(QuantityType, QuantityType, Types.ObjectName);
            ExtendedTypeTree = tree;
        }

        /// <summary>
        /// Checks that the environment supports the required Core standard (<c>core-1.3+</c>).
        /// </summary>
        public static bool IsCoreSupported(IEnvironment environment)
            => environment.Standards.Any(s => CoreProcedures.Satisfies(s, "core", ["1", "3+"]));
    }

    public static class UnitsEnvironmentExtensions
    {
        /// <summary>
        /// Adds the Units standard to an environment: <c>units-1.0</c> in <c>STANDARDS</c>, the type <c>Units.Quantity</c>,
        /// the functions of the standard, the constant <c>CUSTOM_UNITS</c> (<c>[]</c>) with its environment check, the
        /// overloads of the Core functions for quantities (checked after the overloads these functions have, in this
        /// environment only), the warning <c>QUANTITY_EQUALITY</c> and the unit literals (<c>250cm</c>).
        /// </summary>
        /// <exception cref="InvalidOperationException">
        /// The environment does not support <c>core-1.3+</c>, or a function of the standard is already defined (e.g. the
        /// standard is already registered; conformance I46).
        /// </exception>
        public static UnitsStandard RegisterUnits(this Core.Structures.Environment environment)
        {
            if (!UnitsStandard.IsCoreSupported(environment))
                throw new InvalidOperationException($"The Units standard requires {UnitsStandard.RequiredCore}.");

            var standard = new UnitsStandard();
            environment.RegisterStandard(standard);
            environment.InitConstant(UnitsStandard.CustomUnitsConstant, Value.Array([], UnitsStandard.CustomUnitsConstant));

            IFunction Core(string name) => environment.GetFunction(name)!;

            (string Name, Func<IReadOnlyList<IFunctionOverload>> Overloads)[] extend =
            [
                ("ADD", () => Arithmetic.AdditionOverloads("ADD", 1)),
                ("SUB", () => Arithmetic.AdditionOverloads("SUB", -1)),
                ("MUL", () => Arithmetic.ProductOverloads("MUL", false)),
                ("DIV", () => Arithmetic.ProductOverloads("DIV", true)),
                ("NEG", () => Arithmetic.SignOverloads(value => -value)),
                ("ABS", () => Arithmetic.SignOverloads(Math.Abs)),
                ("ROUND", () => Arithmetic.RoundOverloads(Core("ROUND"))),
                ("POW", () => Arithmetic.PowerOverloads(Core("POW"))),
                ("SQRT", () => Arithmetic.RootOverloads(Core("SQRT"))),
                ("LES", () => Arithmetic.ComparisonOverloads("LES", (a, b) => a < b)),
                ("LEQ", () => Arithmetic.ComparisonOverloads("LEQ", (a, b) => a <= b)),
                ("GRE", () => Arithmetic.ComparisonOverloads("GRE", (a, b) => a > b)),
                ("GEQ", () => Arithmetic.ComparisonOverloads("GEQ", (a, b) => a >= b)),
                ("MIN", () => Arithmetic.AggregateOverloads("MIN")),
                ("MAX", () => Arithmetic.AggregateOverloads("MAX")),
                ("SUM", () => Arithmetic.AggregateOverloads("SUM")),
                ("AVG", () => Arithmetic.AggregateOverloads("AVG")),
            ];

            foreach (var (name, overloads) in extend)
                environment.ExtendFunction(name, overloads());

            environment.RegisterEnvironmentCheck((env, report) =>
            {
                foreach (string problem in CustomUnits.Check(env))
                    report(Errors.EnvironmentError(problem));
            });
            environment.RegisterWarningCheck(QuantityEqualityCheck.Check);
            environment.EnableSyntax(SyntaxFeature.UnitLiterals);

            return standard;
        }
    }
}
