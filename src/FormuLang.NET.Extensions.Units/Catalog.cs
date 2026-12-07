namespace FormuLang.NET.Extensions.Units
{
    /// <summary>
    /// The exponents of the base dimensions (docs/standards/units/README.md#dimensions), without the exponents 0. A custom
    /// base dimension is keyed by <c>custom:&lt;symbol&gt;</c>, so it never equals a built-in one.
    /// </summary>
    public sealed class Dimension
    {
        private readonly Dictionary<string, double> _exponents;

        /// <summary>The dimension of a Number: no base dimension.</summary>
        public static Dimension None { get; } = new(new Dictionary<string, double>());

        private Dimension(Dictionary<string, double> exponents)
        {
            _exponents = exponents;
        }

        /// <summary>A dimension from the exponents of its base dimensions; the exponents 0 are left out.</summary>
        public static Dimension Of(IEnumerable<KeyValuePair<string, double>> exponents)
            => new(exponents.Where(e => e.Value != 0).ToDictionary(e => e.Key, e => e.Value, StringComparer.Ordinal));

        internal static Dimension Of(params (string Base, double Exponent)[] exponents)
            => Of(exponents.Select(e => KeyValuePair.Create(e.Base, e.Exponent)));

        public IReadOnlyDictionary<string, double> Exponents => _exponents;

        /// <summary>Whether the dimension has no base dimension.</summary>
        public bool IsNone => _exponents.Count == 0;

        /// <summary>Whether two dimensions are equal.</summary>
        public bool SameAs(Dimension other)
        {
            if (_exponents.Count != other._exponents.Count)
                return false;

            foreach (var (key, exponent) in _exponents)
            {
                if (!other._exponents.TryGetValue(key, out double e) || e != exponent)
                    return false;
            }

            return true;
        }

        /// <summary>The product of this dimension raised to <paramref name="power"/> with <paramref name="into"/> (changed in place).</summary>
        internal void AddTo(Dictionary<string, double> into, double power)
        {
            foreach (var (key, exponent) in _exponents)
            {
                double sum = into.GetValueOrDefault(key) + exponent * power;
                if (sum == 0)
                    into.Remove(key);
                else
                    into[key] = sum;
            }
        }

        internal static Dimension FromBuilder(Dictionary<string, double> exponents) => new(exponents);
    }

    /// <summary>
    /// A unit with exactly one symbol (<c>m</c>, <c>km</c>, <c>kWh</c>), resolved from the catalog or from the custom units.
    /// </summary>
    /// <param name="Coefficient">The size of the unit in the coherent units of its dimension, without the decimal exponent.</param>
    /// <param name="Exponent">The decimal exponent: the size of the unit is <c>Coefficient * 10^Exponent</c>.</param>
    /// <param name="Offset"><c>0</c> for every unit except the temperatures <c>C</c> and <c>F</c>.</param>
    /// <param name="Prefixes">Whether the unit accepts the SI prefixes.</param>
    /// <param name="BinaryPrefixes">Whether the unit also accepts the binary prefixes (only the units of the <c>data</c> dimension).</param>
    public sealed record UnitDefinition(string Symbol, Dimension Dimension, double Coefficient, double Exponent, double Offset,
        bool Prefixes, bool BinaryPrefixes);

    /// <summary>
    /// The built-in units of Units 1.0 (docs/standards/units/catalog.md): the units, the SI and the binary prefixes.
    /// </summary>
    public static class Catalog
    {
        private static readonly Dimension Length = Dimension.Of(("length", 1));
        private static readonly Dimension Area = Dimension.Of(("length", 2));
        private static readonly Dimension Volume = Dimension.Of(("length", 3));
        private static readonly Dimension Mass = Dimension.Of(("mass", 1));
        private static readonly Dimension Time = Dimension.Of(("time", 1));
        private static readonly Dimension Speed = Dimension.Of(("length", 1), ("time", -1));
        private static readonly Dimension Frequency = Dimension.Of(("time", -1));
        private static readonly Dimension Temperature = Dimension.Of(("temperature", 1));
        private static readonly Dimension Force = Dimension.Of(("mass", 1), ("length", 1), ("time", -2));
        private static readonly Dimension Pressure = Dimension.Of(("mass", 1), ("length", -1), ("time", -2));
        private static readonly Dimension Energy = Dimension.Of(("mass", 1), ("length", 2), ("time", -2));
        private static readonly Dimension Power = Dimension.Of(("mass", 1), ("length", 2), ("time", -3));
        private static readonly Dimension Current = Dimension.Of(("current", 1));
        private static readonly Dimension Voltage = Dimension.Of(("mass", 1), ("length", 2), ("time", -3), ("current", -1));
        private static readonly Dimension Resistance = Dimension.Of(("mass", 1), ("length", 2), ("time", -3), ("current", -2));
        private static readonly Dimension Amount = Dimension.Of(("amount", 1));
        private static readonly Dimension Luminosity = Dimension.Of(("luminosity", 1));
        private static readonly Dimension Data = Dimension.Of(("data", 1));

        // prefixes: 0 no, 1 SI, 2 SI and binary
        private static readonly (string Symbol, Dimension Dimension, double Coefficient, double Exponent, double Offset, int Prefixes)[] Rows =
        [
            // Length
            ("m", Length, 1, 0, 0, 1),
            ("in", Length, 0.0254, 0, 0, 0),
            ("ft", Length, 0.3048, 0, 0, 0),
            ("yd", Length, 0.9144, 0, 0, 0),
            ("mi", Length, 1609.344, 0, 0, 0),
            ("nmi", Length, 1852, 0, 0, 0),
            // Area and volume
            ("ha", Area, 1, 4, 0, 0),
            ("L", Volume, 1, -3, 0, 1),
            ("l", Volume, 1, -3, 0, 1),
            ("gal", Volume, 3.785411784, -3, 0, 0),
            // Mass
            ("g", Mass, 1, -3, 0, 1),
            ("t", Mass, 1, 3, 0, 0),
            ("lb", Mass, 0.45359237, 0, 0, 0),
            ("oz", Mass, 0.028349523125, 0, 0, 0),
            // Time
            ("s", Time, 1, 0, 0, 1),
            ("min", Time, 60, 0, 0, 0),
            ("h", Time, 3600, 0, 0, 0),
            ("d", Time, 86400, 0, 0, 0),
            ("wk", Time, 604800, 0, 0, 0),
            // Speed and frequency
            ("mph", Speed, 0.44704, 0, 0, 0),
            ("kn", Speed, 0.5144444444444445, 0, 0, 0),
            ("Hz", Frequency, 1, 0, 0, 1),
            // Temperature
            ("K", Temperature, 1, 0, 0, 1),
            ("C", Temperature, 1, 0, 273.15, 0),
            ("F", Temperature, 0.5555555555555556, 0, 459.67, 0),
            // Mechanics
            ("N", Force, 1, 0, 0, 1),
            ("lbf", Force, 4.4482216152605, 0, 0, 0),
            ("Pa", Pressure, 1, 0, 0, 1),
            ("bar", Pressure, 1, 5, 0, 1),
            ("atm", Pressure, 101325, 0, 0, 0),
            ("psi", Pressure, 6894.757293168361, 0, 0, 0),
            ("J", Energy, 1, 0, 0, 1),
            ("Wh", Energy, 3600, 0, 0, 1),
            ("cal", Energy, 4.184, 0, 0, 1),
            ("W", Power, 1, 0, 0, 1),
            // Electricity, amount and light
            ("A", Current, 1, 0, 0, 1),
            ("V", Voltage, 1, 0, 0, 1),
            ("Ohm", Resistance, 1, 0, 0, 1),
            ("mol", Amount, 1, 0, 0, 1),
            ("cd", Luminosity, 1, 0, 0, 1),
            // Data
            ("bit", Data, 1, 0, 0, 2),
            ("B", Data, 8, 0, 0, 2),
        ];

        /// <summary>The units of the catalog of <c>units-1.0</c>, by symbol.</summary>
        public static IReadOnlyDictionary<string, UnitDefinition> Units { get; } = Rows.ToDictionary(
            r => r.Symbol,
            r => new UnitDefinition(r.Symbol, r.Dimension, r.Coefficient, r.Exponent, r.Offset, r.Prefixes > 0, r.Prefixes == 2),
            StringComparer.Ordinal);

        /// <summary>The SI prefixes and their decimal exponents.</summary>
        public static IReadOnlyDictionary<string, double> SiPrefixes { get; } = new Dictionary<string, double>(StringComparer.Ordinal)
        {
            ["P"] = 15, ["T"] = 12, ["G"] = 9, ["M"] = 6, ["k"] = 3, ["h"] = 2, ["da"] = 1,
            ["d"] = -1, ["c"] = -2, ["m"] = -3, ["u"] = -6, ["n"] = -9, ["p"] = -12,
        };

        /// <summary>The binary prefixes and their factors (powers of two).</summary>
        public static IReadOnlyDictionary<string, double> BinaryPrefixes { get; } = new Dictionary<string, double>(StringComparer.Ordinal)
        {
            ["Ki"] = 1024, ["Mi"] = 1048576, ["Gi"] = 1073741824, ["Ti"] = 1099511627776,
        };

        /// <summary>
        /// The prefixes in the order of the symbol resolution: the prefixes with 2 letters first, then in the order of
        /// the tables of the catalog (a stable sort).
        /// </summary>
        public static IReadOnlyList<string> PrefixOrder { get; } =
            new[] { "P", "T", "G", "M", "k", "h", "da", "d", "c", "m", "u", "n", "p", "Ki", "Mi", "Gi", "Ti" }
                .OrderByDescending(p => p.Length).ToArray();
    }
}
