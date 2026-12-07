using FormuLang.NET.Abstractions.Functions;
using FormuLang.NET.Abstractions.Primitives;
using FormuLang.NET.Abstractions.Structures;
using FormuLang.NET.Core.Functions;
using FormuLang.NET.Core.Primitives;
using static FormuLang.NET.Extensions.Units.Quantities;

namespace FormuLang.NET.Extensions.Units
{
    /// <summary>
    /// The overloads that Units adds to the Core functions (docs/standards/units/README.md#arithmetic, #comparisons,
    /// #aggregates), checked after the overloads these functions have.
    /// </summary>
    public static class Arithmetic
    {
        private static ArgumentTemplate QuantityArg(string name) => ArgumentTemplate.Of(name, Quantities.Type);
        private static ArgumentTemplate NumberArg(string name) => ArgumentTemplate.Of(name, Types.Number);
        private static ArgumentTemplate NullArg(string name) => ArgumentTemplate.Of(name, Types.Null);

        private static FunctionOverload Overload(ArgumentTemplate[] templates, FunctionImplementation implementation, OverloadGuard? guard = null)
            => new(templates.Cast<IArgumentTemplate>(), implementation, guard);

        private delegate IValue QuantitiesImplementation(Quantity[] quantities, IReadOnlyList<IValue> args, IContext context);

        /// <summary>Reads the quantity arguments (at the given positions) and computes the result, or returns the Error of one.</summary>
        private static FunctionImplementation WithQuantities(int[] positions, QuantitiesImplementation compute) => (args, context) =>
        {
            UnitSystem system = SystemOf(context);
            var quantities = new Quantity[positions.Length];

            for (int i = 0; i < positions.Length; i++)
            {
                if (!TryRead(args[positions[i]], system, out quantities[i], out IValue error))
                    return error;
            }

            return compute(quantities, args, context);
        };

        private static IValue DifferentDimensions(string name) => OperationError($"{name}: the quantities have different dimensions.");

        private static IValue WithNumber(string name)
            => OperationError($"{name}: a Number has no dimension, so it cannot be combined with a quantity; use QTY.");

        private static IValue OffsetUnit(string name)
            => OperationError($"{name}: a temperature in C or F cannot be multiplied, divided or raised to a power; use K.");

        // Addition and subtraction

        /// <summary><c>ADD</c> and <c>SUB</c> (docs/standards/units/README.md#addition-and-subtraction).</summary>
        public static IReadOnlyList<IFunctionOverload> AdditionOverloads(string name, int sign) =>
        [
            Overload([QuantityArg("a"), QuantityArg("b")], WithQuantities([0, 1], (q, _, context) =>
            {
                Quantity a = q[0], b = q[1];
                if (!a.Unit.Dimension.SameAs(b.Unit.Dimension))
                    return DifferentDimensions(name);

                double converted = Conversion.Convert(b.Value, b.Unit, a.Unit, true);
                return Result(name, a.Value + sign * converted, a.Unit, SystemOf(context));
            })),
            Overload([QuantityArg("a"), NullArg("b")], (_, _) => Null()),
            Overload([NullArg("a"), QuantityArg("b")], (_, _) => Null()),
            Overload([QuantityArg("a"), NumberArg("b")], (_, _) => WithNumber(name)),
            Overload([NumberArg("a"), QuantityArg("b")], (_, _) => WithNumber(name)),
        ];

        // Multiplication and division

        /// <summary>The factors of the expression with every exponent multiplied by <paramref name="power"/>.</summary>
        private static IEnumerable<Factor> Scaled(UnitExpression unit, double power)
            => unit.Factors.Select(f => f with { Exponent = f.Exponent * power });

        /// <summary><c>MUL</c> and <c>DIV</c> (docs/standards/units/README.md#multiplication-and-division).</summary>
        public static IReadOnlyList<IFunctionOverload> ProductOverloads(string name, bool divide)
        {
            IValue Zero() => OperationError($"{name}: division by 0.");

            return
            [
                // 1. Two quantities
                Overload([QuantityArg("a"), QuantityArg("b")], WithQuantities([0, 1], (q, _, context) =>
                {
                    Quantity a = q[0], b = q[1];
                    if (a.Unit.IsOffsetUnit || b.Unit.IsOffsetUnit)
                        return OffsetUnit(name);

                    UnitSystem system = SystemOf(context);

                    // Matching factors: a factor of b takes the symbol of the first factor of a of the same dimension
                    // (conformance D5: 30cm * 2m is 6000cm^2)
                    Factor[] matched = b.Unit.Factors.Select(factor =>
                    {
                        Factor? match = a.Unit.Factors.FirstOrDefault(f => f.Symbol != factor.Symbol && f.Unit.Dimension.SameAs(factor.Unit.Dimension));
                        return match == null ? factor : factor with { Symbol = match.Symbol, Unit = match.Unit };
                    }).ToArray();

                    UnitExpression target = UnitExpression.Of(matched);
                    double value = Conversion.Convert(b.Value, b.Unit, target);
                    if (divide && value == 0)
                        return Zero();

                    UnitExpression unit = UnitExpression.Of([.. a.Unit.Factors, .. Scaled(target, divide ? -1 : 1)]);
                    return Result(name, divide ? a.Value / value : a.Value * value, unit, system);
                })),
                // 2. A quantity and a Number
                Overload([QuantityArg("a"), NumberArg("b")], WithQuantities([0], (q, args, context) =>
                {
                    double b = (double)args[1].Raw!;
                    if (divide && b == 0)
                        return Zero();

                    return Result(name, divide ? q[0].Value / b : q[0].Value * b, q[0].Unit, SystemOf(context));
                })),
                // 3. A Number and a quantity
                Overload([NumberArg("a"), QuantityArg("b")], WithQuantities([1], (q, args, context) =>
                {
                    double a = (double)args[0].Raw!;
                    Quantity b = q[0];
                    if (!divide)
                        return Result(name, a * b.Value, b.Unit, SystemOf(context));
                    if (b.Unit.IsOffsetUnit)
                        return OffsetUnit(name);
                    if (b.Value == 0)
                        return Zero();

                    return Result(name, a / b.Value, UnitExpression.Of(Scaled(b.Unit, -1)), SystemOf(context));
                })),
                // 4. and 5. null
                Overload([QuantityArg("a"), NullArg("b")], (_, _) => Null()),
                Overload([NullArg("a"), QuantityArg("b")], (_, _) => Null()),
            ];
        }

        // Sign and rounding

        /// <summary><c>NEG</c> and <c>ABS</c>: the value of the function in the same unit.</summary>
        public static IReadOnlyList<IFunctionOverload> SignOverloads(Func<double, double> compute) =>
        [
            Overload([QuantityArg("num")], WithQuantities([0], (q, _, _) => Create(compute(q[0].Value), q[0].Unit.Canonical))),
        ];

        /// <summary>Calls a Core function with Numbers and gives its Number, or its Error.</summary>
        private static bool CoreNumber(IFunction core, IValue[] args, IContext context, out double number, out IValue value)
        {
            value = core.Invoke(args, context);
            number = value.Type.Base == Types.NumberName ? (double)value.Raw! : 0;
            return value.Type.Base == Types.NumberName;
        }

        /// <summary><c>ROUND(number &lt;Units.Quantity&gt;, precision? &lt;Number&gt;)</c>: rounded in its own unit.</summary>
        public static IReadOnlyList<IFunctionOverload> RoundOverloads(IFunction core) =>
        [
            Overload([QuantityArg("number"), ArgumentTemplate.Of("precision", Types.Number, optional: true)], WithQuantities([0], (q, args, context) =>
            {
                IValue[] coreArgs = [Value.Number(q[0].Value), .. args.Skip(1)];
                if (!CoreNumber(core, coreArgs, context, out double rounded, out IValue error))
                    return error;

                return Result(core.Name, rounded, q[0].Unit, SystemOf(context));
            })),
        ];

        // Powers and roots

        /// <summary>
        /// The unit of a power of the quantity (docs/standards/units/README.md#powers-and-roots, steps 1 and 2), or its
        /// <c>OPERATION_ERROR</c>. The unit is checked before the value is computed.
        /// </summary>
        private static bool TryPoweredUnit(string name, Quantity q, double exponent, out UnitExpression unit, out IValue error)
        {
            unit = null!;
            error = null!;

            if (q.Unit.IsOffsetUnit)
            {
                error = OffsetUnit(name);
                return false;
            }

            Factor[] factors = Scaled(q.Unit, exponent).ToArray();
            if (factors.Any(f => !double.IsFinite(f.Exponent) || Math.Floor(f.Exponent) != f.Exponent))
            {
                error = OperationError($"{name}: the exponents of the unit \"{q.Unit.Canonical}\" would not be whole numbers.");
                return false;
            }

            unit = UnitExpression.Of(factors);
            return true;
        }

        /// <summary><c>POW(base &lt;Units.Quantity&gt;, exp &lt;Number&gt;)</c>.</summary>
        /// <param name="core">The Core <c>POW</c>.</param>
        public static IReadOnlyList<IFunctionOverload> PowerOverloads(IFunction core) =>
        [
            Overload([QuantityArg("base"), NumberArg("exp")], WithQuantities([0], (q, args, context) =>
            {
                if (!TryPoweredUnit(core.Name, q[0], (double)args[1].Raw!, out UnitExpression unit, out IValue error))
                    return error;

                if (!CoreNumber(core, [Value.Number(q[0].Value), args[1]], context, out double value, out IValue coreError))
                    return coreError;

                return Result(core.Name, value, unit, SystemOf(context));
            })),
        ];

        /// <summary><c>SQRT(num &lt;Units.Quantity&gt;)</c>: like <c>POW(num, 0.5)</c>.</summary>
        /// <param name="core">The Core <c>SQRT</c>.</param>
        public static IReadOnlyList<IFunctionOverload> RootOverloads(IFunction core) =>
        [
            Overload([QuantityArg("num")], WithQuantities([0], (q, _, context) =>
            {
                if (!TryPoweredUnit(core.Name, q[0], 0.5, out UnitExpression unit, out IValue error))
                    return error;

                if (!CoreNumber(core, [Value.Number(q[0].Value)], context, out double value, out IValue coreError))
                    return coreError;

                return Result(core.Name, value, unit, SystemOf(context));
            })),
        ];

        // Comparisons

        /// <summary><c>LES</c>, <c>LEQ</c>, <c>GRE</c>, <c>GEQ</c> (docs/standards/units/README.md#comparisons).</summary>
        public static IReadOnlyList<IFunctionOverload> ComparisonOverloads(string name, Func<double, double, bool> compare) =>
        [
            Overload([QuantityArg("a"), QuantityArg("b")], WithQuantities([0, 1], (q, _, _) =>
            {
                Quantity a = q[0], b = q[1];
                if (!a.Unit.Dimension.SameAs(b.Unit.Dimension))
                    return DifferentDimensions(name);

                return Boolean(compare(a.Value, Conversion.Convert(b.Value, b.Unit, a.Unit)));
            })),
            Overload([QuantityArg("a"), NullArg("b")], (_, _) => Boolean(false)),
            Overload([NullArg("a"), QuantityArg("b")], (_, _) => Boolean(false)),
            Overload([QuantityArg("a"), NumberArg("b")], (_, _) => WithNumber(name)),
            Overload([NumberArg("a"), QuantityArg("b")], (_, _) => WithNumber(name)),
        ];

        // Aggregates

        /// <summary>A non-empty Array of quantities and <c>null</c>, with at least one quantity (rule 1 of the aggregates).</summary>
        private static bool QuantityArray(IReadOnlyList<IValue> args, IContext context)
        {
            bool found = false;

            foreach (IValue element in (IValue[])args[0].Raw!)
            {
                if (IsQuantity(element))
                    found = true;
                else if (element.Type.Base != Types.NullName)
                    return false;
            }

            return found;
        }

        private static IValue Aggregate(string name, IReadOnlyList<IValue> elements, IContext context)
        {
            // 2.
            if (elements.Any(IsNull))
                return Null();

            UnitSystem system = SystemOf(context);
            var quantities = new Quantity[elements.Count];

            for (int i = 0; i < elements.Count; i++)
            {
                if (!TryRead(elements[i], system, out quantities[i], out IValue error))
                    return error;
            }

            // 3. and 4.
            UnitExpression unit = quantities[0].Unit;
            if (quantities.Any(q => !q.Unit.Dimension.SameAs(unit.Dimension)))
                return DifferentDimensions(name);

            double[] values = quantities.Select(q => Conversion.Convert(q.Value, q.Unit, unit)).ToArray();

            // 5.
            if (name is "MIN" or "MAX")
            {
                int best = 0;
                for (int i = 1; i < values.Length; i++)
                {
                    if (name == "MIN" ? values[i] < values[best] : values[i] > values[best])
                        best = i;
                }

                return elements[best];
            }

            double sum = 0;
            foreach (double value in values)
                sum += value;

            if (!double.IsFinite(sum))
                return NotFinite(name);

            return Result(name, name == "SUM" ? sum : sum / values.Length, unit, system);
        }

        /// <summary><c>MIN</c>, <c>MAX</c> (2 or more quantities, or an Array), <c>SUM</c> and <c>AVG</c> (an Array).</summary>
        public static IReadOnlyList<IFunctionOverload> AggregateOverloads(string name)
        {
            FunctionOverload array = Overload([ArgumentTemplate.Of("quantities", Types.Array)],
                (args, context) => Aggregate(name, (IValue[])args[0].Raw!, context), QuantityArray);

            if (name is "SUM" or "AVG")
                return [array];

            return
            [
                Overload([QuantityArg("a"), QuantityArg("b"), ArgumentTemplate.Of("quantities", Quantities.Type, optional: true, multiple: true)],
                    (args, context) => Aggregate(name, args, context)),
                array,
            ];
        }
    }
}
