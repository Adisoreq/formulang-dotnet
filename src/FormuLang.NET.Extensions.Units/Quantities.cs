using System.Globalization;
using FormuLang.NET.Abstractions.Primitives;
using FormuLang.NET.Abstractions.Structures;
using FormuLang.NET.Core;
using FormuLang.NET.Core.Primitives;
using FormuLang.NET.Core.Utils;

namespace FormuLang.NET.Extensions.Units
{
    /// <summary>
    /// The conversion of a value between two unit expressions with the same dimension, step by step as specified by
    /// docs/standards/units/README.md#conversion.
    /// </summary>
    public static class Conversion
    {
        /// <summary><c>10^n</c>: the floating-point number nearest to the power of ten (exact for <c>n &lt;= 22</c>).</summary>
        public static double PowerOfTen(double n)
            => double.Parse("1e" + JsNumber.ToString(n), NumberStyles.Float, CultureInfo.InvariantCulture);

        /// <summary>
        /// Converts <paramref name="value"/> from the unit expression <paramref name="from"/> to <paramref name="to"/>
        /// (with the same dimension). A <b>difference conversion</b> (<paramref name="difference"/>) ignores the offsets
        /// of the temperatures. The result may be infinite; the caller checks it.
        /// </summary>
        public static double Convert(double value, UnitExpression from, UnitExpression to, bool difference = false)
        {
            // 1.
            double s = value + (difference ? 0 : from.Offset);
            // 2.
            s = s * from.Coefficient / to.Coefficient;
            // 3.
            double d = from.Exponent - to.Exponent;
            if (d > 0)
                s *= PowerOfTen(d);
            else if (d < 0)
                s /= PowerOfTen(-d);
            // 4.
            return s - (difference ? 0 : to.Offset);
        }
    }

    /// <summary>A quantity read from its value: the number and the parsed unit.</summary>
    public readonly record struct Quantity(double Value, UnitExpression Unit);

    /// <summary>
    /// Quantities (docs/standards/units/README.md#quantities): values of the extended type <c>Units.Quantity</c>.
    /// </summary>
    public static class Quantities
    {
        /// <summary>The type of the arguments of a quantity: <c>Object</c> with the extended type <c>Units.Quantity</c>.</summary>
        public static IType Type { get; } = Types.Of(Types.ObjectName, UnitsStandard.QuantityType);

        /// <summary>Whether the value is a quantity.</summary>
        public static bool IsQuantity(IValue value)
            => value.Type.Base == Types.ObjectName && value.Type.Extended == UnitsStandard.QuantityType;

        /// <summary>The value of a quantity <c>{ value, unit }</c>, the unit in the canonical form.</summary>
        public static IValue Create(double value, string unit)
        {
            var obj = new Core.Primitives.Object(2);
            obj.InitVariable("value", Number(value));
            obj.InitVariable("unit", Value.Text(unit, StringConverter.TextToLiteral(unit)));
            return Value.Object(obj, UnitsStandard.QuantityType, "");
        }

        /// <summary>The units of the environment of the execution.</summary>
        public static UnitSystem SystemOf(IContext context) => CustomUnits.SystemOf(context.Environment);

        /// <summary>
        /// Reads a quantity, or gives the Error of a quantity whose unit is not valid (a quantity of the host application
        /// with a unit it does not define, conformance I44).
        /// </summary>
        public static bool TryRead(IValue value, UnitSystem system, out Quantity quantity, out IValue error)
        {
            quantity = default;
            error = null!;

            var obj = (IObject)value.Raw!;
            IValue? number = obj.HasKey("value") ? obj.GetProperty("value").GetValue() : null;
            IValue? unit = obj.HasKey("unit") ? obj.GetProperty("unit").GetValue() : null;

            if (number?.Type.Base != Types.NumberName || unit?.Type.Base != Types.TextName)
            {
                error = OperationError($"The {UnitsStandard.QuantityType} has no Number \"value\" and Text \"unit\".");
                return false;
            }

            if (!TryParseUnit((string)unit.Raw!, system, out UnitExpression expression, out error))
                return false;

            quantity = new Quantity((double)number.Raw!, expression);
            return true;
        }

        /// <summary>
        /// The parsed unit expression of a text, or its Error: an <c>OPERATION_ERROR</c> of a text that is not a valid unit
        /// expression, an <c>UNKNOWN_SYMBOL_ERROR</c> of a symbol that is not defined.
        /// </summary>
        /// <param name="value">The number of a unit literal or of <c>QTY</c>, for the message of a symbol after <c>/</c> (<c>10m / x</c>, conformance I39).</param>
        public static bool TryParseUnit(string text, UnitSystem system, out UnitExpression unit, out IValue error, double? value = null)
        {
            error = null!;

            if (system.TryParse(text, out unit, out UnitProblem problem))
                return true;

            if (problem.Kind != UnitProblemKind.Unknown)
            {
                error = OperationError(problem.Message);
                return false;
            }

            string message = problem.Message;
            if (problem.BeforeSlash != null)
            {
                string number = value is double v ? StringConverter.NumberToString(v) : "";
                message += $" To divide by {problem.Symbol}, write \"{number}{problem.BeforeSlash} / {problem.Symbol}\".";
            }

            error = Value.Error(Errors.UnknownSymbolError(message), "");
            return false;
        }

        /// <summary>
        /// The result of a computation in a unit expression: a quantity, or the Number converted to <c>""</c> if the
        /// expression has no dimension (docs/standards/units/README.md#dimensionless-results); an <c>OPERATION_ERROR</c>
        /// if it is not finite.
        /// </summary>
        public static IValue Result(string name, double value, UnitExpression unit, UnitSystem system)
        {
            if (unit.Dimensionless)
            {
                double number = Conversion.Convert(value, unit, system.Expression(""));
                return double.IsFinite(number) ? Number(number) : NotFinite(name);
            }

            return double.IsFinite(value) ? Create(value, unit.Canonical) : NotFinite(name);
        }

        internal static IValue OperationError(string message) => Value.Error(Errors.OperationError(message), "");

        internal static IValue NotFinite(string name) => OperationError($"{name}: the result is not a finite number.");

        /// <summary>A Number; <c>-0</c> is <c>0</c>, as in the Core functions.</summary>
        internal static IValue Number(double value) => Value.Number(value == 0 ? 0 : value);

        internal static IValue Boolean(bool value) => Value.Boolean(value, value ? "true" : "false");

        internal static IValue Null() => Value.Null("null");

        internal static bool IsNull(IValue value) => value.Type.Base == Types.NullName;
    }
}
