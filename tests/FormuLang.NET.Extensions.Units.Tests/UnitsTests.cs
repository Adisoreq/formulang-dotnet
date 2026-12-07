using System.Globalization;
using System.Text.RegularExpressions;
using FormuLang.NET.Abstractions.Primitives;
using FormuLang.NET.Core;
using FormuLang.NET.Core.Functions;
using FormuLang.NET.Core.Primitives;
using FormuLang.NET.Core.Processing;
using FormuLang.NET.Core.Structures;
using FormuLang.NET.Core.Utils;
using FormuLang.NET.Extensions.Algebra;
using Env = FormuLang.NET.Core.Structures.Environment;
using FlObject = FormuLang.NET.Core.Primitives.Object;

namespace FormuLang.NET.Extensions.Units.Tests
{
    /// <summary>
    /// Units 1.0: the examples of the documents of the standard (docs/standards/units) that the JSON conformance tests
    /// (conformance/units/units.json) do not cover, and the tokenization of the unit literals. Ported from the tests of
    /// FormuLang-TS 1.4.0, with the same results; Numbers are compared with the tolerance of the conformance tests.
    /// </summary>
    public class UnitsTests
    {
        private static IValue ToValue(object? value) => value switch
        {
            null => Value.Null("null"),
            double d => Value.Number(d),
            int i => Value.Number(i),
            bool b => Value.Boolean(b, b ? "true" : "false"),
            string s => Value.Text(s, StringConverter.TextToLiteral(s)),
            _ => throw new ArgumentException($"Unsupported value {value}."),
        };

        private static Env UnitsEnvironment(params Dictionary<string, object?>[]? customUnits)
        {
            var environment = Env.Create();
            environment.RegisterUnits();

            if (customUnits is { Length: > 0 })
            {
                var objects = customUnits.Select(unit =>
                {
                    var obj = new FlObject();
                    foreach (var (key, value) in unit)
                        obj.InitVariable(key, ToValue(value));
                    return (IValue)Value.Object(obj, "");
                });
                environment.SetConstant("CUSTOM_UNITS", Value.Array(objects, ""));
            }

            return environment;
        }

        private static ExecutionResult Execute(string formula, Env? environment = null)
            => Executor.Create().Execute(formula, environment ?? UnitsEnvironment());

        /// <summary>A result in the notation of the documentation: <c>750cm</c>, <c>0.25 1/s</c>, a Number, or the name of an Error.</summary>
        private static string Show(IValue value)
        {
            if (value.Type.Base == Types.ErrorName)
                return ((IError)value.Raw!).Name;
            if (value.Type.Base == Types.NumberName)
                return StringConverter.NumberToString((double)value.Raw!);
            if (value.Type.Extended == UnitsStandard.QuantityType)
            {
                var obj = (IObject)value.Raw!;
                string number = StringConverter.NumberToString((double)obj.GetProperty("value").GetValue().Raw!);
                string unit = (string)obj.GetProperty("unit").GetValue().Raw!;
                return $"{number}{(unit.StartsWith("1/") ? " " : "")}{unit}";
            }
            if (value.Type.Base == Types.ArrayName)
                return $"[{string.Join(", ", ((IValue[])value.Raw!).Select(Show))}]";

            return value.ToString()!;
        }

        private static readonly Regex NumberPattern = new(@"^(-?[0-9.]+(?:e[-+]?[0-9]+)?)( ?)(.*)$", RegexOptions.CultureInvariant);

        /// <summary>Numbers are compared with the tolerance of the conformance tests.</summary>
        private static void AssertShown(string actual, string expected)
        {
            Match a = NumberPattern.Match(actual), e = NumberPattern.Match(expected);

            if (!a.Success || !e.Success || a.Groups[3].Value != e.Groups[3].Value || actual.StartsWith('['))
            {
                Assert.Equal(expected, actual);
                return;
            }

            double x = double.Parse(a.Groups[1].Value, CultureInfo.InvariantCulture);
            double y = double.Parse(e.Groups[1].Value, CultureInfo.InvariantCulture);
            Assert.True(Math.Abs(x - y) <= 1e-9 * Math.Max(Math.Abs(x), Math.Abs(y)), $"{actual} is not {expected}");
        }

        private static void AssertCase(string formula, string expected, Env? environment = null)
            => AssertShown(Show(Execute(formula, environment).Value), expected);

        // Registration

        [Fact]
        public void AddsTheStandardTheTypeTheConstantAndTheSyntax()
        {
            var environment = UnitsEnvironment();
            Assert.True(environment.Supports(UnitsStandard.Identifier));
            Assert.Contains(UnitsStandard.QuantityType, environment.ExtendedTypes);
            Assert.Equal("[]", environment.GetProperty("CUSTOM_UNITS").GetValue().ToString());
            Assert.True(environment.HasSyntax("unitLiterals"));
            Assert.Throws<InvalidOperationException>(() => environment.RegisterUnits());
        }

        [Fact]
        public void WorksTogetherWithAlgebra()
        {
            var environment = UnitsEnvironment();
            environment.RegisterAlgebra();
            Assert.Equal("OPERATION_ERROR", Show(Execute("[1m, 2m] * 2", environment).Value));
            Assert.Equal("[2m, 4m]", Show(Execute("MAP([1m, 2m], (x) => x * 2)", environment).Value));
            Assert.Equal("6m^2", Show(Execute("2m * 3m", environment).Value));
        }

        // Quantities

        [Fact]
        public void IsSerializedLikeAnObjectWithItsClass()
            => Assert.Equal("[Units.Quantity] { value: 250, unit: \"cm\" }", Execute("@include_object_class = true\nTEXT(250cm)").Value.Raw);

        // Unit literals

        [Fact]
        public void ASpaceAroundSlashDivides()
        {
            // The clean-up removes the spaces next to operators; the suffix takes "/" only without them (conformance I38)
            Assert.Equal("5m/s", Show(Execute("$s = 2s\n10m / $s").Value));
            Assert.Equal("UNKNOWN_SYMBOL_ERROR", Show(Execute("10m / s").Value));
            Assert.Equal("10m/s", Show(Execute("10m/s").Value));
        }

        [Fact]
        public void NamesTheUnitLiteralAfterSlash()
        {
            Assert.Equal("Unit \"x\" is not defined. To divide by x, write \"10m / x\".", Execute("10m/x").Error.Message);
            Assert.Equal("Unit \"xyz\" is not defined.", Execute("5xyz").Error.Message);
        }

        [Fact]
        public void IsASyntaxErrorWithoutUnits()
        {
            ExecutionResult result = Execute("$a = 1\n$b = 250cm", Env.Create());
            Assert.Equal("SYNTAX_ERROR", result.Error.Name);
            Assert.Equal("\"250cm\" at line 2 is a number with a unit, which requires the \"units-1.0\" standard. " +
                "Otherwise, put an operator between \"250\" and \"cm\".", result.Error.Message);
            Assert.DoesNotContain("units-1.0", Execute("(5 m)", Env.Create()).Error.Message);
            Assert.Equal("SYNTAX_ERROR", Execute("REQUIRE \"units-1.0+\"\n250cm", Env.Create()).Error.Name);
        }

        // Canonical form

        [Theory, MemberData(nameof(CanonicalForms))]
        public void CanonicalForm(string text, string expected)
            => Assert.Equal(expected, ((UnitExpression)UnitSystem.BuiltIn.Parse(text)).Canonical);

        // Conversion

        [Theory]
        [InlineData(5, "m", "cm", false, 500)]
        [InlineData(100, "km/h", "m/s", false, 27.777777777777775)]
        [InlineData(20, "C", "F", false, 67.99999999999994)]
        [InlineData(20, "C", "F", true, 36)]
        public void Convert(double value, string from, string to, bool difference, double expected)
        {
            static UnitExpression Unit(string text) => (UnitExpression)UnitSystem.BuiltIn.Parse(text);
            Assert.Equal(expected, Conversion.Convert(value, Unit(from), Unit(to), difference));
        }

        [Theory, MemberData(nameof(QuantityCases))]
        public void QuantityValues(string formula, string expected) => AssertCase(formula, expected);

        [Theory, MemberData(nameof(LiteralCases))]
        public void UnitLiterals(string formula, string expected) => AssertCase(formula, expected);

        [Theory, MemberData(nameof(UnitExpressionCases))]
        public void UnitExpressions(string formula, string expected) => AssertCase(formula, expected);

        [Theory, MemberData(nameof(ConversionCases))]
        public void Conversions(string formula, string expected) => AssertCase(formula, expected);

        [Theory, MemberData(nameof(ArithmeticCases))]
        public void Arithmetic(string formula, string expected) => AssertCase(formula, expected);

        [Theory, MemberData(nameof(TemperatureCases))]
        public void Temperatures(string formula, string expected) => AssertCase(formula, expected);

        [Theory, MemberData(nameof(ComparisonCases))]
        public void Comparisons(string formula, string expected) => AssertCase(formula, expected);

        [Theory, MemberData(nameof(AggregateCases))]
        public void Aggregates(string formula, string expected) => AssertCase(formula, expected);

        [Theory, MemberData(nameof(FunctionCases))]
        public void Functions(string formula, string expected) => AssertCase(formula, expected);

        [Fact]
        public void DescribesTheTemplateOfSeveralTypes()
        {
            ArgumentTemplate template = ArgumentTemplate.OneOf("a", [Units.Quantities.Type, Types.Number, Types.Text], nullable: true);
            Assert.Equal("a <Units.Quantity | Number | Text | Null>", template.ToString());
        }

        // Examples

        [Theory, MemberData(nameof(ExampleCases))]
        public void Examples(string formula, string expected) => AssertCase(formula, expected);

        [Fact]
        public void Example6WithoutConvert()
        {
            var environment = UnitsEnvironment(new Dictionary<string, object?> { ["symbol"] = "PLN", ["name"] = "zloty" });
            const string formula = "$price = 0.95PLN/kWh\n$power = 2kW\n$time = 3.5h\n";
            AssertCase($"{formula}$power * $time * $price", "6.65kW*h*PLN/kWh", environment);
            AssertCase($"{formula}CONVERT($power * $time * $price, \"PLN\")", "6.65PLN", environment);
        }

        // Custom units

        private static Dictionary<string, object?>[] Custom =>
        [
            new() { ["symbol"] = "pallet", ["name"] = "pallet" },
            new() { ["symbol"] = "box", ["unit"] = "pallet", ["factor"] = 0.025 },
            new() { ["symbol"] = "EUR", ["name"] = "euro" },
            new() { ["symbol"] = "PLN", ["unit"] = "EUR", ["factor"] = 0.23 },
            new() { ["symbol"] = "hp", ["unit"] = "W", ["factor"] = 745.6998715822702 },
        ];

        [Theory, MemberData(nameof(CustomUnitCases))]
        public void CustomUnits(string formula, string expected) => AssertCase(formula, expected, UnitsEnvironment(Custom));

        private static string[] Problems(params Dictionary<string, object?>[] units)
            => Validator.ValidateEnvironment(UnitsEnvironment(units)).Errors.Select(e => $"{e.Name}: {e.Message}").ToArray();

        [Fact]
        public void AcceptsValidCustomUnits() => Assert.Empty(Problems(Custom));

        public static TheoryData<int, string> ProblemCases => new()
        {
            { 0, "the symbol is a unit of the catalog" },
            { 1, "" },
            { 2, "the symbol is a unit of the catalog" },
            { 3, "no \"symbol\" of letters only" },
            { 4, "no \"symbol\" of letters only" },
            { 5, "repeated" },
            { 6, "\"unit\" is not valid" },
            { 7, "greater than 0" },
            { 8, "must be 1" },
            { 9, "offset" },
            { 10, "neither a Text nor null" },
            { 11, "not a Boolean" },
            { 12, "not a Text" },
        };

        private static readonly Dictionary<string, object?>[][] ProblemUnits =
        [
            [new() { ["symbol"] = "m" }],
            [new() { ["symbol"] = "kpallet" }, new() { ["symbol"] = "pallet", ["prefixes"] = true }],
            [new() { ["symbol"] = "Mibit" }],
            [new() { ["symbol"] = "x1" }],
            [new() { ["name"] = "x" }],
            [new() { ["symbol"] = "a" }, new() { ["symbol"] = "a" }],
            [new() { ["symbol"] = "box", ["unit"] = "pallet" }],
            [new() { ["symbol"] = "box", ["unit"] = "m^3", ["factor"] = -1 }],
            [new() { ["symbol"] = "box", ["factor"] = 2 }],
            [new() { ["symbol"] = "warm", ["unit"] = "C" }],
            [new() { ["symbol"] = "box", ["unit"] = 5 }],
            [new() { ["symbol"] = "box", ["prefixes"] = "yes" }],
            [new() { ["symbol"] = "box", ["name"] = 5 }],
        ];

        [Theory, MemberData(nameof(ProblemCases))]
        public void ReportsTheProblemsOfCustomUnits(int index, string problem)
        {
            string[] errors = Problems(ProblemUnits[index]);
            if (problem == "")
                Assert.Empty(errors);
            else
                Assert.Contains(problem, string.Join("\n", errors));
        }

        [Fact]
        public void ReportsAnElementThatIsNotAnObject()
        {
            var environment = UnitsEnvironment();
            environment.SetConstant("CUSTOM_UNITS", Value.Array([Value.Number(1)], ""));
            Assert.Contains("is not an Object", Validator.ValidateEnvironment(environment).Errors[0].Message);
        }

        [Fact]
        public void ACustomUnitWithPrefixesInALaterUnit()
        {
            var environment = UnitsEnvironment(
                new Dictionary<string, object?> { ["symbol"] = "pallet", ["prefixes"] = true },
                new Dictionary<string, object?> { ["symbol"] = "truck", ["unit"] = "kpallet", ["factor"] = 0.033 });
            AssertCase("CONVERT(1truck, \"pallet\")", "33pallet", environment);
        }

        // QUANTITY_EQUALITY

        private static string[] Warnings(string formula, Env? environment = null)
            => Executor.Create().Prepare(formula, Context.Create(environment ?? UnitsEnvironment())).Warnings.Select(w => w.ToString()!).ToArray();

        [Fact]
        public void PointsOutEqualityWithAUnitLiteral()
            => Assert.Equal(
                ["QUANTITY_EQUALITY (line 2, column 1): \"==\" compares quantities with their units, so 100cm == 1m is false. " +
                 "Use EQUIV(a, b) to compare quantities in different units."],
                Warnings("$a = 1m\n$a == 100cm"));

        [Fact]
        public void PointsOutInequalityInALambda()
        {
            Assert.Single(Warnings("MAP([1m], (x) => x <> 1m)"));
            Assert.Empty(Warnings("$a = 1m\n$b = 2m\n$a != $b"));
            Assert.Empty(Warnings("$a = 1m\n$a == QTY(1, \"m\")"));
        }

        [Fact]
        public void NoQuantityEqualityWithoutUnits() => Assert.Empty(Warnings("$a = 1\n$a == 1", Env.Create()));

        // Functions extended by a standard after a formula was prepared

        [Fact]
        public void PreparesTheFormulaAgain()
        {
            var environment = Env.Create();
            var executor = Executor.Create();
            var prepared = executor.Prepare("[1] + [2]", Context.Create(environment));
            Assert.Equal("ARGUMENT_ERROR", Show(executor.Evaluate(prepared, Context.Create(environment)).Value));

            environment.RegisterAlgebra();
            Assert.Equal("[3]", Show(executor.Evaluate(prepared, Context.Create(environment)).Value));
        }

        [Fact]
        public void KeepsTheTypeOfAQuantityOfTheHostApplication()
        {
            var obj = new FlObject();
            obj.InitVariable("value", Value.Number(2));
            obj.InitVariable("unit", Value.Text("km", "\"km\""));
            var environment = UnitsEnvironment();
            environment.SetConstant("DISTANCE", Value.Object(obj, UnitsStandard.QuantityType, ""));
            Assert.Equal("2000m", Show(Execute("CONVERT(DISTANCE, \"m\")", environment).Value));
        }

        // Quantities (README.md#quantities)
        public static TheoryData<string, string> QuantityCases => new()
        {
            { "$a = 250cm\n$a.value", "250" },
            { "$a = 250cm\n$a.unit", "cm" },
            { "$a = 250cm\n$a + 5m", "750cm" },
            { "CONVERT(250cm, \"in\")", "98.42519685039372in" },
            { "ISOBJ(5m)", "true" },
            { "ISQTY({ value: 5, unit: \"m\" })", "false" },
        };

        // Unit literals (README.md#unit-literals)
        public static TheoryData<string, string> LiteralCases => new()
        {
            { "250cm", "250cm" },
            { "1.5kg", "1.5kg" },
            { "30min", "30min" },
            { "100km / 2h", "50km/h" },
            { "(2m)^2", "4m^2" },
            { "2m*3m", "6m^2" },
            { "5m.value", "5" },
            { "1e3m", "1000m" },
            { "1E3m", "1000m" },
            { "1_000kg", "1000kg" },
            { "5em", "UNKNOWN_SYMBOL_ERROR" },
            { "5 m", "SYNTAX_ERROR" },
            { "0x10m", "SYNTAX_ERROR" },
            { "10m/x", "UNKNOWN_SYMBOL_ERROR" },
            { "10m / 2", "5m" },
            { "10m/2", "5m" },
            { "2m^-1", "2 1/m" },
            { "2m ^ 2", "4m^2" },
            { "[1m, 2km]", "[1m, 2km]" },
            { "MAX(1m, 120cm, 0.5m)", "120cm" },
            { "10m<#comment#>/s", "UNKNOWN_SYMBOL_ERROR" },
        };

        // Unit expressions and the canonical form (README.md#canonical-form)
        public static TheoryData<string, string> CanonicalForms => new()
        {
            { "km / h", "km/h" },
            { "m*m", "m^2" },
            { "s^-1", "1/s" },
            { "m/s/s", "m/s^2" },
            { "kg*m*s^-2", "kg*m/s^2" },
            { "m/s*kg", "m*kg/s" },
            { "m/m", "" },
            { "m/cm", "m/cm" },
            { "1/s", "1/s" },
            { "1", "" },
            { "", "" },
        };

        // Unit expressions and the canonical form (README.md#canonical-form)
        public static TheoryData<string, string> UnitExpressionCases => new()
        {
            { "QTY(1, \"m^0\")", "OPERATION_ERROR" },
            { "QTY(1, \"s*1\")", "OPERATION_ERROR" },
            { "QTY(1, \"m/\")", "OPERATION_ERROR" },
            { "QTY(1, \"2m\")", "OPERATION_ERROR" },
            { "QTY(1, \"C\")", "1C" },
            { "QTY(1, \"C/s\")", "OPERATION_ERROR" },
            { "QTY(1, \"m*F\")", "OPERATION_ERROR" },
            { "QTY(1, \"W/m^2/K\")", "1W/m^2/K" },
            { "QTY(1, \"nm\")", "1nm" },
            { "QTY(1, \"ms\")", "1ms" },
            { "QTY(1, \"cd\")", "1cd" },
            { "QTY(1, \"ha\")", "1ha" },
            { "QTY(1, \"Pa\")", "1Pa" },
            { "QTY(1, \"mph\")", "1mph" },
            { "QTY(1, \"MiB\")", "1MiB" },
            { "QTY(1, \"Mim\")", "UNKNOWN_SYMBOL_ERROR" },
            { "QTY(1, \"kmin\")", "UNKNOWN_SYMBOL_ERROR" },
        };

        // Conversion (README.md#conversion)
        public static TheoryData<string, string> ConversionCases => new()
        {
            { "CONVERT(1mi, \"km\")", "1.609344km" },
            { "CONVERT(300K, \"C\")", "26.85C" },
            { "CONVERT(1kWh, \"J\")", "3600000J" },
            { "CONVERT(5kg * 9.81m/s^2, \"N\")", "49.05N" },
            { "CONVERT(1GiB, \"MB\")", "1073.741824MB" },
            { "CONVERT(2ha, \"m^2\")", "20000m^2" },
            { "CONVERT(1, \"lb\", \"kg\")", "0.45359237" },
            { "CONVERT(100, \"C\", \"F\")", "212" },
            { "CONVERT(3, \"ft\", \"cm\")", "91.44" },
            { "CONVERT(65, \"mph\", \"km/h\")", "104.60736" },
            { "CONVERT(1, \"m\", \"kg\")", "OPERATION_ERROR" },
            { "CONVERT(null, \"xyz\")", "UNKNOWN_SYMBOL_ERROR" },
            { "CONVERT(null, \"m\", \"s\")", "null" },
            { "CONVERT(1e308, \"km\", \"nm\")", "OPERATION_ERROR" },
            { "CONVERT(1psi, \"Pa\")", "6894.757293168361Pa" },
            { "CONVERT(1L, \"cm^3\")", "1000cm^3" },
            { "CONVERT(1bar, \"kPa\")", "100kPa" },
        };

        // Arithmetic (README.md#arithmetic)
        public static TheoryData<string, string> ArithmeticCases => new()
        {
            { "2m * 3m", "6m^2" },
            { "10N * 2m", "20N*m" },
            { "1kWh / 1J", "3600000" },
            { "20C * 2", "40C" },
            { "20C * 1m", "OPERATION_ERROR" },
            { "1 / 20C", "OPERATION_ERROR" },
            { "5m / 0", "OPERATION_ERROR" },
            { "5m / 0s", "OPERATION_ERROR" },
            { "1 / 0s", "OPERATION_ERROR" },
            { "5m * null", "null" },
            { "null / 5m", "null" },
            { "2 * 5m", "10m" },
            { "1e308m * 10", "OPERATION_ERROR" },
            { "-5C", "-5C" },
            { "ABS(-5C)", "5C" },
            { "-(2m)", "-2m" },
            { "ROUND(1.2345km, 2)", "1.23km" },
            { "ROUND(1.5m)", "2m" },
            { "(3m)^2", "9m^2" },
            { "(2km/h)^2", "4km^2/h^2" },
            { "SQRT(16m^2)", "4m" },
            { "(4m^2)^0.5", "2m" },
            { "(5m)^0", "1" },
            { "(2m)^-1", "0.5 1/m" },
            { "(8m)^(1/3)", "OPERATION_ERROR" },
            { "SQRT(9m)", "OPERATION_ERROR" },
            { "SQRT(-4m^2)", "OPERATION_ERROR" },
            { "(20C)^2", "OPERATION_ERROR" },
            { "5m ^ 2m", "ARGUMENT_ERROR" },
            { "5m % 2", "ARGUMENT_ERROR" },
            { "$mass = 1200kg\n$mass * (100km/h)^2 / 2", "6000000kg*km^2/h^2" },
            { "ROUND(CONVERT(1200kg * (100km/h)^2 / 2, \"kJ\"), 1)", "463kJ" },
        };

        // Temperatures (README.md#temperatures)
        public static TheoryData<string, string> TemperatureCases => new()
        {
            { "20C + 10K", "30C" },
            { "20C + 10C", "30C" },
            { "30C - 20C", "10C" },
            { "68F - 20C", "32F" },
            { "CONVERT(20C, \"F\")", "68F" },
            { "20C > 60F", "true" },
            { "AVG([20C, 86F])", "25C" },
        };

        // Comparisons (README.md#comparisons)
        public static TheoryData<string, string> ComparisonCases => new()
        {
            { "1m > 50cm", "true" },
            { "1km <= 1000m", "true" },
            { "1kg > 1m", "OPERATION_ERROR" },
            { "null > 1m", "false" },
            { "1m < null", "false" },
            { "1m > 1", "OPERATION_ERROR" },
            { "100cm == 1m", "false" },
            { "100cm <= 1m && 100cm >= 1m", "true" },
            { "100cm != 1m", "true" },
        };

        // Aggregates (README.md#aggregates)
        public static TheoryData<string, string> AggregateCases => new()
        {
            { "SUM([1km, 500m, 250m])", "1.75km" },
            { "AVG([20C, 22C, 27C])", "23C" },
            { "MIN([2kg, 1500g])", "1500g" },
            { "MAX([1m, 100cm])", "1m" },
            { "SUM([1m, 1s])", "OPERATION_ERROR" },
            { "SUM([1m, null])", "null" },
            { "MIN(1m, null)", "ARGUMENT_ERROR" },
            { "MIN(2m, 1m, 3m)", "1m" },
            { "SUM([1, 2])", "3" },
            { "SUM([null, null])", "null" },
            { "SUM([])", "0" },
            { "MIN([])", "null" },
            { "SUM([1m, \"a\"])", "ARGUMENT_ERROR" },
            { "SUM([1m, 2])", "ARGUMENT_ERROR" },
        };

        // Functions
        public static TheoryData<string, string> FunctionCases => new()
        {
            { "QTY(9.81, \"m / s^2\")", "9.81m/s^2" },
            { "QTY(-40, \"C\")", "-40C" },
            { "QTY(1, \"m/cm\")", "100" },
            { "ISQTY(QTY(20, \"N*m\"))", "true" },
            { "ISQTY(2m / 50cm)", "false" },
            { "ISQTY(null)", "false" },
            { "ISQTY(ERROR(\"x\"))", "CUSTOM_ERROR" },
            { "COMPATIBLE(1kWh, \"J\")", "true" },
            { "COMPATIBLE(100km/h, \"mph\")", "true" },
            { "COMPATIBLE(\"N\", \"kg*m/s^2\")", "true" },
            { "COMPATIBLE(\"C\", \"K\")", "true" },
            { "COMPATIBLE(5m, \"s\")", "false" },
            { "COMPATIBLE(5m, 5)", "false" },
            { "COMPATIBLE(4, \"\")", "true" },
            { "COMPATIBLE(null, \"m\")", "false" },
            { "COMPATIBLE(null, \"xyz\")", "UNKNOWN_SYMBOL_ERROR" },
            { "COMPATIBLE(5m, \"xyz\")", "UNKNOWN_SYMBOL_ERROR" },
            { "COMPATIBLE(5m, true)", "ARGUMENT_ERROR" },
            { "COMPATIBLE({ a: 1 }, 5)", "ARGUMENT_ERROR" },
            { "EQUIV(100cm, 1m)", "true" },
            { "EQUIV(1m, 100cm)", "true" },
            { "EQUIV(1kWh, 3.6MJ)", "true" },
            { "EQUIV(0.1m + 0.2m, 30cm, 1e-9m)", "true" },
            { "EQUIV(20C, 68F)", "false" },
            { "EQUIV(20C, 68F, 0.001)", "true" },
            { "EQUIV(1m, 1.01m, 2cm)", "true" },
            { "EQUIV(2m / 50cm, 4)", "true" },
            { "EQUIV(1kg, 1m)", "false" },
            { "EQUIV(null, 1m)", "false" },
            { "EQUIV(1m, 1m, 1s)", "OPERATION_ERROR" },
            { "EQUIV(1m, 1m, -1)", "OPERATION_ERROR" },
            { "EQUIV(1, 1, 1m)", "OPERATION_ERROR" },
            { "EQUIV({ value: 1, unit: \"m\" }, 1m)", "ARGUMENT_ERROR" },
        };

        // Examples (examples/units_examples.md)
        public static TheoryData<string, string> ExampleCases => new()
        {
            { "CONVERT(250g + 0.1kg + 4oz, \"kg\")", "0.4633980925kg" },
            { "4.7GB / (100Mbit/s)", "376s" },
        };

        // Custom units (README.md#custom-units)
        public static TheoryData<string, string> CustomUnitCases => new()
        {
            { "CONVERT(120box, \"pallet\")", "3pallet" },
            { "CONVERT(100PLN, \"EUR\")", "23EUR" },
            { "$price = 12EUR / 1pallet\n$price * 40box", "12EUR" },
            { "CONVERT(1hp, \"kW\")", "0.7456998715822702kW" },
            { "COMPATIBLE(1EUR, \"pallet\")", "false" },
        };
    }
}
