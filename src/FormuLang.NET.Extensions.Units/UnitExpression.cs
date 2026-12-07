using System.Collections.Concurrent;
using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.RegularExpressions;

namespace FormuLang.NET.Extensions.Units
{
    /// <summary>One factor of a unit expression: a symbol with a whole exponent other than 0.</summary>
    public sealed record Factor(string Symbol, double Exponent, UnitDefinition Unit);

    /// <summary>
    /// A parsed unit expression (docs/standards/units/README.md#unit-expressions), with its factors in the order of the
    /// canonical form.
    /// </summary>
    public sealed class UnitExpression
    {
        public IReadOnlyList<Factor> Factors { get; }

        /// <summary>The dimension: the sum of the dimensions of the factors multiplied by their exponents.</summary>
        public Dimension Dimension { get; }

        /// <summary>See docs/standards/units/README.md#conversion.</summary>
        public double Coefficient { get; }

        /// <summary>The decimal exponent, see docs/standards/units/README.md#conversion.</summary>
        public double Exponent { get; }

        /// <summary>The canonical form (docs/standards/units/README.md#canonical-form).</summary>
        public string Canonical { get; }

        /// <param name="factors">The factors in the order of the canonical form, with different symbols.</param>
        public UnitExpression(IReadOnlyList<Factor> factors)
        {
            Factors = factors;

            var dimension = new Dictionary<string, double>(StringComparer.Ordinal);
            double coefficient = 1;
            double exponent = 0;

            foreach (Factor factor in factors)
            {
                factor.Unit.Dimension.AddTo(dimension, factor.Exponent);
                exponent += factor.Unit.Exponent * factor.Exponent;
                double c = factor.Unit.Coefficient;

                // Once for every unit of the exponent (not Math.Pow); a coefficient 1 changes nothing
                for (double i = 0; c != 1 && i < Math.Abs(factor.Exponent); i++)
                {
                    coefficient = factor.Exponent > 0 ? coefficient * c : coefficient / c;
                    if (coefficient == 0 || !double.IsFinite(coefficient))
                        break;
                }
            }

            Dimension = Dimension.FromBuilder(dimension);
            Coefficient = coefficient;
            Exponent = exponent;
            Canonical = CanonicalForm(factors);
        }

        /// <summary>The offset of an expression that is a single offset unit (<c>C</c>, <c>F</c>), 0 otherwise.</summary>
        public double Offset => Factors.Count == 1 && Factors[0].Exponent == 1 ? Factors[0].Unit.Offset : 0;

        /// <summary>Whether the expression is an offset unit (<c>C</c>, <c>F</c>).</summary>
        public bool IsOffsetUnit => Offset != 0;

        /// <summary>Whether the expression has no dimension (e.g. <c>""</c> or <c>"m/cm"</c>).</summary>
        public bool Dimensionless => Dimension.IsNone;

        /// <summary>
        /// The expression of the factors (in their order, each with its exponent), merged and ordered as in the canonical
        /// form (docs/standards/units/README.md#canonical-form, steps 2 - 4).
        /// </summary>
        public static UnitExpression Of(IEnumerable<Factor> factors)
        {
            var merged = new List<Factor>();

            foreach (Factor factor in factors)
            {
                int same = merged.FindIndex(m => m.Symbol == factor.Symbol);
                if (same >= 0)
                    merged[same] = merged[same] with { Exponent = merged[same].Exponent + factor.Exponent };
                else
                    merged.Add(factor);
            }

            var kept = merged.Where(f => f.Exponent != 0).ToList();
            return new UnitExpression([.. kept.Where(f => f.Exponent > 0), .. kept.Where(f => f.Exponent < 0)]);
        }

        private static string CanonicalForm(IReadOnlyList<Factor> factors)
        {
            if (factors.Count == 0)
                return "";

            static string Write(Factor f)
                => Math.Abs(f.Exponent) == 1 ? f.Symbol : $"{f.Symbol}^{JsNumber.ToString(Math.Abs(f.Exponent))}";

            string[] positive = factors.Where(f => f.Exponent > 0).Select(Write).ToArray();
            string negative = string.Concat(factors.Where(f => f.Exponent < 0).Select(f => "/" + Write(f)));
            return (positive.Length == 0 ? "1" : string.Join("*", positive)) + negative;
        }

        public override string ToString() => Canonical;
    }

    /// <summary>Why a unit expression is not valid.</summary>
    public enum UnitProblemKind
    {
        /// <summary>The text does not match the pattern of a unit expression: an <c>OPERATION_ERROR</c>.</summary>
        Syntax,

        /// <summary>A symbol cannot be resolved: an <c>UNKNOWN_SYMBOL_ERROR</c>.</summary>
        Unknown,

        /// <summary>An offset unit is combined with other factors or has an exponent: an <c>OPERATION_ERROR</c>.</summary>
        Offset,
    }

    /// <summary>A unit expression that is not valid.</summary>
    /// <param name="Symbol">The unknown symbol.</param>
    /// <param name="BeforeSlash">The text before the <c>/</c> that precedes the unknown symbol (<c>m</c> of <c>m/x</c>), if a <c>/</c> precedes it.</param>
    public sealed record UnitProblem(UnitProblemKind Kind, string Message, string? Symbol = null, string? BeforeSlash = null);

    /// <summary>
    /// The units known in an environment: the catalog of <c>units-1.0</c> and the custom units of the host application,
    /// with the symbol resolution (docs/standards/units/README.md#symbol-resolution).
    /// </summary>
    public sealed class UnitSystem
    {
        private static readonly Regex FactorPattern = new(@"\G([A-Za-z]+)(?:\^(-?[0-9]+))?", RegexOptions.CultureInvariant);

        // The greatest safe integer of a double (Number.MAX_SAFE_INTEGER)
        private const double MaxSafeInteger = 9007199254740991;

        private readonly ConcurrentDictionary<string, object> _parsed = new(StringComparer.Ordinal);

        /// <summary>The custom units by symbol.</summary>
        public IReadOnlyDictionary<string, UnitDefinition> Custom { get; }

        public UnitSystem(IReadOnlyDictionary<string, UnitDefinition>? custom = null)
        {
            Custom = custom ?? new Dictionary<string, UnitDefinition>();
        }

        /// <summary>The system of the catalog only, without custom units.</summary>
        public static UnitSystem BuiltIn { get; } = new();

        private UnitDefinition? Find(string symbol)
            => Catalog.Units.TryGetValue(symbol, out UnitDefinition? unit) ? unit : Custom.GetValueOrDefault(symbol);

        /// <summary>The unit of a symbol: exactly, then with a prefix; <c>null</c> if it is not defined.</summary>
        public UnitDefinition? Resolve(string symbol)
        {
            if (Find(symbol) is UnitDefinition exact)
                return exact;

            foreach (string prefix in Catalog.PrefixOrder)
            {
                if (!symbol.StartsWith(prefix, StringComparison.Ordinal) || symbol.Length == prefix.Length)
                    continue;

                UnitDefinition? unit = Find(symbol[prefix.Length..]);
                if (unit == null || !unit.Prefixes)
                    continue;

                if (Catalog.SiPrefixes.TryGetValue(prefix, out double si))
                    return unit with { Symbol = symbol, Exponent = unit.Exponent + si };

                if (unit.BinaryPrefixes)
                    return unit with { Symbol = symbol, Coefficient = unit.Coefficient * Catalog.BinaryPrefixes[prefix] };
            }

            return null;
        }

        /// <summary>The parsed unit expression of a text, or the problem of a text that is not a valid unit expression.</summary>
        public object Parse(string text) => _parsed.GetOrAdd(text, ParseText);

        /// <summary>Parses a text; <c>false</c> with the problem if it is not a valid unit expression.</summary>
        public bool TryParse(string text, out UnitExpression expression, out UnitProblem problem)
        {
            object result = Parse(text);
            expression = (result as UnitExpression)!;
            problem = (result as UnitProblem)!;
            return result is UnitExpression;
        }

        /// <summary>The expression of a text that is known to be valid (e.g. <c>""</c>).</summary>
        internal UnitExpression Expression(string text) => (UnitExpression)Parse(text);

        // White space of a JavaScript regular expression (\s)
        private static bool IsJsWhiteSpace(char c)
            => (c >= (char)0x09 && c <= (char)0x0D) || c == ' '
                || (int)c is 0x00A0 or 0x1680 or 0x2028 or 0x2029 or 0x202F or 0x205F or 0x3000 or 0xFEFF
                || (c >= (char)0x2000 && c <= (char)0x200A);

        private object ParseText(string text)
        {
            var builder = new StringBuilder(text.Length);
            foreach (char c in text)
            {
                if (!IsJsWhiteSpace(c))
                    builder.Append(c);
            }

            string source = builder.ToString();
            if (source.Length == 0)
                return new UnitExpression([]);

            UnitProblem Syntax() => new(UnitProblemKind.Syntax, $"\"{text}\" is not a valid unit expression.");

            var raw = new List<(string Symbol, double Exponent, int At)>();
            int i = 0;
            if (source[0] == '1' && (source.Length == 1 || source[1] == '*' || source[1] == '/'))
                i = 1;

            double sign = 1;
            bool expectFactor = i == 0;

            while (i < source.Length || expectFactor)
            {
                if (!expectFactor)
                {
                    char op = source[i];
                    if (op != '*' && op != '/')
                        return Syntax();
                    sign = op == '/' ? -1 : 1;
                    i++;
                }

                Match match = FactorPattern.Match(source, i);
                if (!match.Success)
                    return Syntax();

                double exponent = match.Groups[2].Success ? double.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture) : 1;
                if (exponent == 0 || Math.Abs(exponent) > MaxSafeInteger)
                    return Syntax();

                raw.Add((match.Groups[1].Value, sign * exponent, i));
                i += match.Length;
                expectFactor = false;
            }

            var factors = new List<Factor>(raw.Count);

            foreach (var (symbol, exponent, at) in raw)
            {
                UnitDefinition? unit = Resolve(symbol);
                if (unit == null)
                {
                    bool slash = at > 0 && source[at - 1] == '/';
                    return new UnitProblem(UnitProblemKind.Unknown, $"Unit \"{symbol}\" is not defined.", symbol,
                        slash ? source[..(at - 1)] : null);
                }

                factors.Add(new Factor(symbol, exponent, unit));
            }

            Factor? offset = factors.FirstOrDefault(f => f.Unit.Offset != 0);
            if (offset != null && (factors.Count != 1 || offset.Exponent != 1))
            {
                return new UnitProblem(UnitProblemKind.Offset,
                    $"\"{text}\" combines the temperature \"{offset.Symbol}\" with other units or an exponent; " +
                    "only a temperature alone may be in C or F (use \"K\" in combinations).");
            }

            return UnitExpression.Of(factors);
        }
    }

    /// <summary>Numbers written as JavaScript writes them (<c>`${n}`</c>), for the exponents of the canonical form.</summary>
    internal static class JsNumber
    {
        public static string ToString(double value)
        {
            if (value == 0)
                return "0";

            // An integer below 1e21 has all its digits
            if (Math.Abs(value) < 1e21 && Math.Floor(value) == value)
                return new BigInteger(value).ToString(CultureInfo.InvariantCulture);

            string r = value.ToString("R", CultureInfo.InvariantCulture);
            int e = r.IndexOf('E');
            if (e < 0)
                return r;

            int exponent = int.Parse(r[(e + 1)..], NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
            return $"{r[..e]}e{(exponent < 0 ? "-" : "+")}{Math.Abs(exponent)}";
        }
    }
}
