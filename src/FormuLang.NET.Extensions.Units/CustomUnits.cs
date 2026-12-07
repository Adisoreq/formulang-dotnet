using System.Runtime.CompilerServices;
using FormuLang.NET.Abstractions.Primitives;
using FormuLang.NET.Abstractions.Structures;
using FormuLang.NET.Core.Primitives;

namespace FormuLang.NET.Extensions.Units
{
    /// <summary>
    /// The custom units of the host application: the environment constant <c>CUSTOM_UNITS</c>
    /// (docs/standards/units/README.md#custom-units) and its environment checks.
    /// </summary>
    public sealed class CustomUnits
    {
        /// <summary>The unit system of the catalog and of the custom units that meet the rules.</summary>
        public UnitSystem System { get; }

        /// <summary>The problems of the elements that do not meet the rules (left out of <see cref="System"/>).</summary>
        public IReadOnlyList<string> Problems { get; }

        private CustomUnits(UnitSystem system, IReadOnlyList<string> problems)
        {
            System = system;
            Problems = problems;
        }

        // CUSTOM_UNITS is a constant: its array never changes, so it is read once
        private static readonly ConditionalWeakTable<IValue[], CustomUnits> Cache = new();

        /// <summary>The Array of the environment constant <c>CUSTOM_UNITS</c>, or <c>null</c> if it is missing or not an Array.</summary>
        private static IValue[]? CustomUnitsArray(IEnvironment environment)
        {
            if (!environment.HasKey(UnitsStandard.CustomUnitsConstant))
                return null;

            IContainer container = environment.GetProperty(UnitsStandard.CustomUnitsConstant);
            if (container.ContainerType != ContainerType.Constant || !container.CanAccessValue)
                return null;

            IValue value = container.GetValue();
            return value.Type.Base == Types.ArrayName ? value.Raw as IValue[] : null;
        }

        /// <summary>
        /// The units of the environment: the catalog and the custom units that meet the rules (an element that does not
        /// is left out; the environment checks report it before an execution).
        /// </summary>
        public static UnitSystem SystemOf(IEnvironment environment)
            => CustomUnitsArray(environment) is IValue[] array ? Read(array).System : UnitSystem.BuiltIn;

        /// <summary>The custom units of the Array and the problems of its elements.</summary>
        public static CustomUnits Read(IValue[] array) => Cache.GetValue(array, Build);

        /// <summary>
        /// The environment check of Units (docs/standards/units/README.md#environment-checks): <c>CUSTOM_UNITS</c> is an
        /// Array of Objects that meet the rules of custom units (conformance I45).
        /// </summary>
        public static IReadOnlyList<string> Check(IEnvironment environment)
        {
            if (CustomUnitsArray(environment) is not IValue[] array)
                return [$"Environment constant \"{UnitsStandard.CustomUnitsConstant}\" is missing or is not of type Array."];

            return Read(array).Problems;
        }

        private static bool IsLetters(string text) => text.Length > 0 && text.All(c => c is >= 'A' and <= 'Z' or >= 'a' and <= 'z');

        private static CustomUnits Build(IValue[] array)
        {
            var custom = new Dictionary<string, UnitDefinition>(StringComparer.Ordinal);
            var problems = new List<string>();

            for (int i = 0; i < array.Length; i++)
            {
                string? problem = BuildOne(array[i], custom);
                if (problem != null)
                    problems.Add($"Element {i} of the environment constant \"{UnitsStandard.CustomUnitsConstant}\" {problem}");
            }

            return new CustomUnits(custom.Count == 0 ? UnitSystem.BuiltIn : new UnitSystem(custom), problems);
        }

        /// <summary>Adds the unit of the element, or gives its first problem.</summary>
        private static string? BuildOne(IValue element, Dictionary<string, UnitDefinition> custom)
        {
            if (element.Type.Base != Types.ObjectName)
                return "is not an Object.";

            var obj = (IObject)element.Raw!;
            IValue? Read(string key) => obj.HasKey(key) ? obj.GetProperty(key).GetValue() : null;

            IValue? symbolValue = Read("symbol");
            if (symbolValue?.Type.Base != Types.TextName || !IsLetters((string)symbolValue.Raw!))
                return "has no \"symbol\" of letters only.";

            string symbol = (string)symbolValue.Raw!;
            string described = $"(\"{symbol}\")";

            if (UnitSystem.BuiltIn.Resolve(symbol) != null)
                return $"{described}: the symbol is a unit of the catalog of units-1.0.";
            if (custom.ContainsKey(symbol))
                return $"{described}: the symbol is repeated.";

            IValue? name = Read("name");
            if (name != null && name.Type.Base != Types.TextName)
                return $"{described}: \"name\" is not a Text.";

            IValue? prefixes = Read("prefixes");
            if (prefixes != null && prefixes.Type.Base != Types.BooleanName)
                return $"{described}: \"prefixes\" is not a Boolean.";

            IValue? factorValue = Read("factor");
            if (factorValue != null && factorValue.Type.Base != Types.NumberName)
                return $"{described}: \"factor\" is not a Number.";

            double factor = factorValue == null ? 1 : (double)factorValue.Raw!;
            if (!double.IsFinite(factor) || factor <= 0)
                return $"{described}: \"factor\" is not a finite number greater than 0.";

            IValue? unitValue = Read("unit");
            bool accepts = prefixes?.Raw is true;
            UnitDefinition definition;

            if (unitValue == null || unitValue.Type.Base == Types.NullName)
            {
                if (factor != 1)
                    return $"{described}: \"factor\" must be 1 for a new base dimension (without \"unit\").";

                definition = new UnitDefinition(symbol, Dimension.Of(($"custom:{symbol}", 1)), 1, 0, 0, accepts, false);
            }
            else
            {
                if (unitValue.Type.Base != Types.TextName)
                    return $"{described}: \"unit\" is neither a Text nor null.";

                // Built-in units and the custom units listed before this one
                var system = new UnitSystem(new Dictionary<string, UnitDefinition>(custom, StringComparer.Ordinal));
                if (!system.TryParse((string)unitValue.Raw!, out UnitExpression expression, out UnitProblem problem))
                    return $"{described}: \"unit\" is not valid: {problem.Message}";

                if (expression.Factors.Any(f => f.Unit.Offset != 0))
                    return $"{described}: \"unit\" contains a temperature with an offset (C or F).";

                definition = new UnitDefinition(symbol, expression.Dimension, factor * expression.Coefficient, expression.Exponent, 0, accepts, false);
            }

            custom[symbol] = definition;
            return null;
        }
    }
}
