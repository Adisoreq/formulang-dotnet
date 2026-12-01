using FormuLang.NET.Abstractions.Functions;
using FormuLang.NET.Abstractions.Primitives;
using FormuLang.NET.Core.Utils;

namespace FormuLang.NET.Core.Primitives
{
    public class Value : Primitive, IValue
    {
        public object? Raw { get; private set; }

        public Value(object? value, IType type, string expression)
            : base(PrimitiveType.Value, type, expression)
        {
            this.Raw = value;
        }

        private Value(double number)
            : base(PrimitiveType.Value, Types.Number, null)
        {
            this.Raw = number;
        }

        /// <summary>
        /// The serialized number, for a value created by <see cref="Number(double)"/>.
        /// </summary>
        protected override string FormatExpression() => Raw is double number ? StringConverter.NumberToString(number) : string.Empty;

        public override bool CanAccessValue => true;

        public override IError CanUpdateValue => Errors.Success();

        public override IValue GetValue() => this;

        /// <summary>
        /// A value can be overridden by a value of the same type, or by any value if it is Undefined.
        /// </summary>
        public IError CheckOverridability(IValue value)
        {
            bool result = Types.AreEqual(this.Type, value.Type) || this.Type.IsUndefined();
            return result ? Errors.Success() : Errors.TypeError($"Cannot override value of type {this.Type} with value of type {value.Type}.");
        }

        public override IError SetValue(IValue value)
        {
            IError result = CheckOverridability(value);

            if (result.IsSuccess())
            {
                Raw = value.Raw;
                Type = value.Type;
                Expression = value.Expression;
            }

            return result;
        }

        public T? As<T>()
        {
            return Raw is T value ? value : default;
        }

        public bool? AsBoolean() => Raw is bool v ? v : null;
        public double? AsNumber() => Raw is double v ? v : null;
        public string? AsText() => As<string>();
        public IError? AsError() => As<IError>();
        public IValue[]? AsArray() => As<IValue[]>();
        public IObject? AsObject() => As<IObject>();
        public IFunction? AsDelegate() => As<IFunction>();

        public bool TryAs<T>(out T? value)
        {
            if (Raw is T v)
            {
                value = v;
                return true;
            }

            value = default;
            return false;
        }

        public bool TryAsBoolean(out bool value) => TryAs(out value);
        public bool TryAsNumber(out double value) => TryAs(out value);
        public bool TryAsText(out string? value) => TryAs(out value);
        public bool TryAsError(out IError? value) => TryAs(out value);
        public bool TryAsArray(out IValue[]? value) => TryAs(out value);
        public bool TryAsObject(out IObject? value) => TryAs(out value);
        public bool TryAsDelegate(out IFunction? value) => TryAs(out value);

        public static Value Null(string expression = "")
            => expression switch
            {
                "" => SharedNull,
                "null" => SharedNullLiteral,
                _ => new Value(null, Types.Null, expression),
            };

        /// <summary>
        /// State of a variable that is declared but has no value. It is never a value of an expression.
        /// </summary>
        public static Value Undefined(string expression = "")
            => new Value(null, Types.Undefined, expression);

        public static Value Boolean(bool boolean, string expression)
            => boolean
                ? expression == "true" ? SharedTrue : new Value(true, Types.Boolean, expression)
                : expression == "false" ? SharedFalse : new Value(false, Types.Boolean, expression);

        public static Value Number(double number, string expression)
            => new Value(number, Types.Number, expression);

        /// <summary>
        /// A Number whose expression is the serialized number. It is formatted when it is first read: most numbers
        /// computed by a formula are never shown, and formatting every one of them was a large part of the execution time.
        /// </summary>
        public static Value Number(double number) => new(number);

        public static Value Text(string text, string expression)
            => new Value(text, Types.Text, expression);

        public static Value Error(IError error, string expression)
            => expression.Length == 0 && error is Primitives.Error success && success == SuccessError
                ? SharedSuccess
                : new Value(error, Types.Error, expression);

        private static readonly Error SuccessError = Errors.Success();

        public static Value Array(IEnumerable<IValue> array, string expression)
        {
            IValue[] elements = array.ToArray();
            return elements.Length >= LongArray.MinimumLength ? new LongArray(elements, expression) : new Value(elements, Types.Array, expression);
        }

        /// <summary>
        /// The <c>SUCCESS</c> Error returned by procedures, with an empty expression.
        /// </summary>
        public static Value Success() => SharedSuccess;

        // Shared values
        //
        // A value never changes while a formula is executed: a container replaces its value instead of changing it. The
        // most common values (null, true, false, SUCCESS) are therefore single instances, which a value made for every
        // call made a large part of the execution time. They cannot be changed with SetValue, so a change by the host
        // application cannot change them everywhere.

        private static readonly Value SharedNull = new Shared(null, Types.Null, "");
        private static readonly Value SharedNullLiteral = new Shared(null, Types.Null, "null");
        private static readonly Value SharedTrue = new Shared(true, Types.Boolean, "true");
        private static readonly Value SharedFalse = new Shared(false, Types.Boolean, "false");
        private static readonly Value SharedSuccess = new Shared(SuccessError, Types.Error, "");

        private sealed class Shared(object? value, IType type, string expression) : Value(value, type, expression)
        {
            public override IError CanUpdateValue => Errors.OperationError("A shared value (null, true, false or SUCCESS) cannot be changed.");

            public override IError SetValue(IValue value) => CanUpdateValue;
        }

        /// <summary>
        /// Whether every element of the Array has the base type, or is <c>null</c> when <paramref name="nullable"/>
        /// (an argument template with an element type).
        /// </summary>
        internal virtual bool ElementsMatch(string elementBase, bool nullable)
            => Raw is IValue[] elements && ArgumentUtils.ElementsMatch(elements, elementBase, nullable);

        /// <summary>
        /// An Array of many elements made by <see cref="Array"/>, e.g. a series of candles passed to a function in every
        /// iteration. Its elements never change (the array is a copy), so their types are checked once for every element
        /// type.
        /// </summary>
        private sealed class LongArray(IValue[] elements, string expression) : Value(elements, Types.Array, expression)
        {
            public const int MinimumLength = 64;

            private sealed record Check(string ElementBase, bool Nullable, bool Result, Check? Next);

            private Check? _checks;

            internal override bool ElementsMatch(string elementBase, bool nullable)
            {
                Check? checks = _checks;

                for (Check? check = checks; check != null; check = check.Next)
                {
                    if (check.ElementBase == elementBase && check.Nullable == nullable)
                        return check.Result;
                }

                bool result = base.ElementsMatch(elementBase, nullable);
                _checks = new Check(elementBase, nullable, result, checks);
                return result;
            }

            public override IError SetValue(IValue value)
            {
                _checks = null;
                return base.SetValue(value);
            }
        }

        public static Value Object(IObject obj, string expression)
            => new Value(obj, Types.Object, expression);

        /// <summary>
        /// Object value with an extended type, e.g. <c>Stock.Candle</c>.
        /// </summary>
        public static Value Object(IObject obj, string extendedType, string expression)
            => new Value(obj, Types.Of(Types.ObjectName, extendedType), expression);

        public static Value Delegate(IFunction function, string expression)
            => new Value(function, Types.Delegate, expression);

        public override string ToString()
        {
            return StringConverter.ValueToString(this);
        }
    }
}
