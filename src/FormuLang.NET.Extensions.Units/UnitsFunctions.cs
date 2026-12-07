using FormuLang.NET.Abstractions.Functions;
using FormuLang.NET.Abstractions.Primitives;
using FormuLang.NET.Abstractions.Processing;
using FormuLang.NET.Abstractions.Structures;
using FormuLang.NET.Core.Functions;
using FormuLang.NET.Core.Primitives;
using FormuLang.NET.Core.Processing;
using static FormuLang.NET.Extensions.Units.Quantities;

namespace FormuLang.NET.Extensions.Units
{
    /// <summary>
    /// The functions of the Units standard (docs/standards/units/README.md#built-in-functions).
    /// </summary>
    public static class UnitsFunctions
    {
        public const string QtyName = "QTY";
        public const string ConvertName = "CONVERT";
        public const string IsQtyName = "ISQTY";
        public const string CompatibleName = "COMPATIBLE";
        public const string EquivName = "EQUIV";

        /// <summary>Every function of the Units standard; new instances for every call.</summary>
        public static IReadOnlyList<Function> Create() => [Qty(), Convert(), IsQty(), Compatible(), Equiv()];

        private static Function Fn(string name, params FunctionOverload[] overloads) => new(name, overloads) { SideEffectFree = true };

        private static FunctionOverload Overload(ArgumentTemplate[] templates, FunctionImplementation implementation)
            => new(templates.Cast<IArgumentTemplate>(), implementation);

        private static ArgumentTemplate TextArg(string name) => ArgumentTemplate.Of(name, Types.Text);

        /// <summary><c>QTY(value, unit)</c>: docs/standards/units/functions/QTY.md</summary>
        private static Function Qty() => Fn(QtyName,
            Overload([ArgumentTemplate.Of("value", Types.Number, nullable: true), TextArg("unit")], (args, context) =>
            {
                double? value = IsNull(args[0]) ? null : (double)args[0].Raw!;
                UnitSystem system = SystemOf(context);

                // 1. The unit is checked before a null value
                if (!TryParseUnit((string)args[1].Raw!, system, out UnitExpression unit, out IValue error, value))
                    return error;

                // 2. - 5.
                return value is double number ? Result(QtyName, number, unit, system) : Null();
            }));

        /// <summary><c>CONVERT(quantity, unit)</c>, <c>CONVERT(number, from, to)</c>: docs/standards/units/functions/CONVERT.md</summary>
        private static Function Convert()
        {
            static IValue DifferentDimensions()
                => OperationError("CONVERT: the units have different dimensions, so the value cannot be converted.");

            return Fn(ConvertName,
                Overload([ArgumentTemplate.Of("quantity", Quantities.Type, nullable: true), TextArg("unit")], (args, context) =>
                {
                    UnitSystem system = SystemOf(context);
                    if (!TryParseUnit((string)args[1].Raw!, system, out UnitExpression unit, out IValue error))
                        return error;
                    if (IsNull(args[0]))
                        return Null();
                    if (!TryRead(args[0], system, out Quantity q, out error))
                        return error;
                    if (!unit.Dimension.SameAs(q.Unit.Dimension))
                        return DifferentDimensions();

                    double value = Conversion.Convert(q.Value, q.Unit, unit);
                    return double.IsFinite(value) ? Quantities.Create(value, unit.Canonical) : NotFinite(ConvertName);
                }),
                Overload([ArgumentTemplate.Of("number", Types.Number, nullable: true), TextArg("from"), TextArg("to")], (args, context) =>
                {
                    UnitSystem system = SystemOf(context);
                    if (!TryParseUnit((string)args[1].Raw!, system, out UnitExpression from, out IValue error))
                        return error;
                    if (!TryParseUnit((string)args[2].Raw!, system, out UnitExpression to, out error))
                        return error;
                    if (IsNull(args[0]))
                        return Null();
                    if (!from.Dimension.SameAs(to.Dimension))
                        return DifferentDimensions();

                    double value = Conversion.Convert((double)args[0].Raw!, from, to);
                    return double.IsFinite(value) ? Number(value) : NotFinite(ConvertName);
                }));
        }

        /// <summary><c>ISQTY(value)</c>: docs/standards/units/functions/ISQTY.md. An Error argument is returned.</summary>
        private static Function IsQty() => Fn(IsQtyName,
            Overload([ArgumentTemplate.Any("value")], (args, _) =>
                args[0].Type.Base == Types.ErrorName ? args[0] : Boolean(IsQuantity(args[0]))));

        /// <summary>The dimension of a quantity, a Number (none) or a unit expression, or the Error of an argument.</summary>
        private static bool TryDimensionOf(IValue value, IContext context, out Dimension dimension, out IValue error)
        {
            UnitSystem system = SystemOf(context);
            dimension = Dimension.None;
            error = null!;

            if (value.Type.Base == Types.NumberName)
                return true;

            if (value.Type.Base == Types.TextName)
            {
                if (!TryParseUnit((string)value.Raw!, system, out UnitExpression unit, out error))
                    return false;
                dimension = unit.Dimension;
                return true;
            }

            if (!TryRead(value, system, out Quantity q, out error))
                return false;
            dimension = q.Unit.Dimension;
            return true;
        }

        /// <summary><c>COMPATIBLE(a, b)</c>: docs/standards/units/functions/COMPATIBLE.md</summary>
        private static Function Compatible()
        {
            static ArgumentTemplate Argument(string name)
                => ArgumentTemplate.OneOf(name, [Quantities.Type, Types.Number, Types.Text], nullable: true);

            return Fn(CompatibleName, Overload([Argument("a"), Argument("b")], (args, context) =>
            {
                // 1. Every Text is parsed first, with its errors
                var dimensions = new Dimension?[args.Count];
                for (int i = 0; i < args.Count; i++)
                {
                    if (IsNull(args[i]))
                        continue;
                    if (!TryDimensionOf(args[i], context, out Dimension dimension, out IValue error))
                        return error;
                    dimensions[i] = dimension;
                }

                // 2. - 4.
                return Boolean(dimensions[0] is Dimension a && dimensions[1] is Dimension b && a.SameAs(b));
            }));
        }

        /// <summary><c>EQUIV(a, b, tolerance?)</c>: docs/standards/units/functions/EQUIV.md</summary>
        private static Function Equiv()
        {
            static ArgumentTemplate Operand(string name, bool nullable, bool optional = false)
                => ArgumentTemplate.OneOf(name, [Quantities.Type, Types.Number], nullable: nullable, optional: optional);

            return Fn(EquivName, Overload([Operand("a", true), Operand("b", true), Operand("tolerance", false, true)], (args, context) =>
            {
                // 1.
                if (IsNull(args[0]) || IsNull(args[1]))
                    return Boolean(false);

                UnitSystem system = SystemOf(context);

                // A value in the unit of a: the quantity (with its unit) or the Number (without a unit)
                bool Read(IValue value, out double number, out UnitExpression? unit, out IValue error)
                {
                    error = null!;
                    unit = null;
                    number = 0;

                    if (value.Type.Base == Types.NumberName)
                    {
                        number = (double)value.Raw!;
                        return true;
                    }

                    if (!TryRead(value, system, out Quantity q, out error))
                        return false;

                    (number, unit) = (q.Value, q.Unit);
                    return true;
                }

                if (!Read(args[0], out double a, out UnitExpression? aUnit, out IValue error))
                    return error;
                if (!Read(args[1], out double b, out UnitExpression? bUnit, out error))
                    return error;

                // 2.
                if (!(aUnit?.Dimension ?? Dimension.None).SameAs(bUnit?.Dimension ?? Dimension.None))
                    return Boolean(false);

                // 3. The tolerance in the unit of a
                double t = 0;
                if (args.Count > 2)
                {
                    if (!Read(args[2], out double tolerance, out UnitExpression? toleranceUnit, out error))
                        return error;

                    if (toleranceUnit == null)
                    {
                        t = tolerance;
                    }
                    else
                    {
                        if (aUnit == null || !toleranceUnit.Dimension.SameAs(aUnit.Dimension))
                            return OperationError("EQUIV: the tolerance has a dimension other than the dimension of a.");

                        t = Conversion.Convert(tolerance, toleranceUnit, aUnit, true);
                    }

                    if (t < 0)
                        return OperationError("EQUIV: the tolerance is negative.");
                }

                // 4. and 5.
                double bValue = aUnit == null || bUnit == null ? b : Conversion.Convert(b, bUnit, aUnit);
                return Boolean(Math.Abs(a - bValue) <= t);
            }));
        }
    }

    /// <summary>
    /// <c>QUANTITY_EQUALITY</c> (docs/standards/units/README.md#warnings, conformance I41): an operand of <c>==</c>,
    /// <c>!=</c> or <c>&lt;&gt;</c> is a unit literal. One warning for every such operator of the sequence, also in the
    /// bodies of lambdas.
    /// </summary>
    public static class QuantityEqualityCheck
    {
        public const string Code = "QUANTITY_EQUALITY";

        private static bool IsUnitLiteral(IExpressionNode node) => node is CallNode { Literal: not null };

        public static void Check(IExpressionNode root, Action<string, string> report, IEnvironment environment)
        {
            void Visit(IExpressionNode node)
            {
                if (node is CallNode call)
                {
                    string? op = call.Name switch { "EQU" => "==", "NEQ" => "!=", _ => null };

                    if (op != null && call.Children.Count == 2 && call.Children.Any(IsUnitLiteral))
                    {
                        report(Code, $"\"{op}\" compares quantities with their units, so 100cm {op} 1m is " +
                            $"{(op == "==" ? "false" : "true")}. Use EQUIV(a, b) to compare quantities in different units.");
                    }
                }

                if (node is LambdaNode lambda)
                    Visit(lambda.Body.Root);

                foreach (IExpressionNode child in node.Children)
                    Visit(child);
            }

            Visit(root);
        }
    }
}
