using FormuLang.NET.Abstractions.Functions;
using FormuLang.NET.Abstractions.Primitives;
using FormuLang.NET.Abstractions.Processing;
using FormuLang.NET.Core.Functions;
using FormuLang.NET.Core.Primitives;
using FormuLang.NET.Core.Processing;
using FormuLang.NET.Core.Structures;
using FormuLang.NET.Core.Tests.Support;
using FormuLang.NET.Extensions.Stock;
using FormuLang.NET.Extensions.Stock.Contexts;
using FormuLang.NET.Extensions.Stock.Registry;
using WebPreview.Model;
using Env = FormuLang.NET.Core.Structures.Environment;

namespace FormuLang.NET.Core.Tests
{
    /// <summary>
    /// The compiled <see cref="Evaluator"/> against the tree interpreter of 1.3.0 (<see cref="TreeEvaluator"/>): the same
    /// results, errors, memory and order of side effects, for the formulas of the web preview in every context type and for
    /// formulas written to reach the rules of the evaluation order.
    /// </summary>
    public class EvaluatorDifferentialTests
    {
        private static Candle[] Candles(int count)
        {
            long seed = 7;
            double Random() => (seed = (seed * 1103515245 + 12345) % 2147483648) / 2147483648.0;
            var result = new Candle[count];
            double close = 100;

            for (int i = 0; i < count; i++)
            {
                double open = close;
                close = Math.Max(1, open * (1 + (Random() - 0.5) * 0.06));
                double high = Math.Max(open, close) * (1 + Random() * 0.01);
                double low = Math.Min(open, close) * (1 - Random() * 0.01);
                result[i] = new Candle(open, high, low, close, Math.Round(Random() * 1000), i * 86_400_000.0);
            }

            return result;
        }

        private static readonly Candle[] Chart = Candles(120);

        private static readonly (string Key, double Value)[] ParameterValues =
        [
            ("period", 14), ("deviations", 2), ("short_period", 12), ("long_period", 26), ("signal_period", 9), ("shadow", 2),
            ("max_upper", 0.1), ("max_lower", 0.1), ("oversold", 30), ("overbought", 70), ("threshold", 0.5), ("trend", 20),
            ("count", 5),
        ];

        private static Primitives.Object Parameters()
        {
            var parameters = new Primitives.Object();
            foreach (var (key, value) in ParameterValues)
                parameters.InitVariable(key, Value.Number(value));
            return parameters;
        }

        /// <summary>
        /// An environment like the one of the web preview, with a host function <c>TRACE</c> that records its calls.
        /// </summary>
        private static Env CreateEnvironment(List<string> calls)
        {
            var environment = Env.Create();
            environment.SetNow(1_764_547_200_000);
            FormulaRegistry registry = environment.RegisterStock().Registry;

            foreach (IndicatorConfig indicator in Examples.Indicators.Where(i => i.Formula.Length > 0).DistinctBy(i => i.IndicatorId))
                registry.Indicators.Add(indicator.IndicatorId, indicator.Formula, Definition(indicator.Parameters));

            foreach (PatternConfig pattern in Examples.Patterns.Where(p => p.Formula.Length > 0).DistinctBy(p => p.PatternId))
                registry.Patterns.Add(pattern.PatternId, pattern.Formula, Definition(pattern.Parameters));

            // Not side-effect free: a sequence that calls it follows the parsing queue
            environment.RegisterFunction(new Function("TRACE",
            [
                new FunctionOverload([ArgumentTemplate.Any("values", optional: true, multiple: true)], (arguments, _) =>
                {
                    calls.Add(string.Join(",", arguments.Select(Show)));
                    return arguments.Count > 0 ? arguments[0] : Value.Null();
                }),
            ]));

            return environment;
        }

        private static FormulaParameter[] Definition(IEnumerable<IndicatorParameterConfig> parameters)
            => parameters.Select(p => new FormulaParameter(p.Id, p.DefaultValue)).ToArray();

        private static string Show(IValue value) => $"{value.Type} {value}";

        private static string Memory(IterationContext context)
            => string.Join(";", context.Memory.Entries().Select(e => $"{e.Key}={Show(e.Value)}"));

        /// <summary>
        /// Everything a formula gives in every context type with an evaluator: results, memory and the calls of TRACE.
        /// </summary>
        private static List<string> Trace(string formula, IEvaluator evaluator)
        {
            var calls = new List<string>();
            Env environment = CreateEnvironment(calls);
            Executor executor = Executor.Create().WithEvaluator(evaluator);
            var output = new List<string> { "default: " + Show(executor.Execute(formula, environment).Value) };

            var iteration = IterationContext.Create(environment, 25);
            output.AddRange(executor.ExecuteIterations(formula, iteration, stopOnError: false).Results.Select(r => "iteration: " + Show(r.Value)));
            output.Add("memory: " + Memory(iteration));

            (string Name, IterationContext Context)[] contexts =
            [
                ("stock", StockContext.Create(environment, Chart, executor)),
                ("indicator", IndicatorContext.Create(environment, Chart, Parameters(), executor: executor)),
                ("pattern", PatternContext.Create(environment, Chart, executor, Parameters())),
                ("strategy", StrategyContext.Create(environment, Chart, executor)),
            ];

            foreach (var (name, context) in contexts)
            {
                output.AddRange(executor.ExecuteIterations(formula, context, stopOnError: false).Results.Select(r => $"{name}: {Show(r.Value)}"));
                output.Add("memory: " + Memory(context));
            }

            var time = TimeContext.Create(environment);
            var frames = Enumerable.Range(0, 10).Select(i => (i / 4.0, 0.25, (double?)(1000.0 * i)));
            output.AddRange(executor.ExecuteFrames(formula, time, frames, stopOnError: false).Results.Select(r => "time: " + Show(r.Value)));
            output.AddRange(calls.Select(call => "TRACE " + call));
            return output;
        }

        private static void AssertSame(string formula)
            => Assert.Equal(Trace(formula, new TreeEvaluator()), Trace(formula, new Evaluator()));

        public static IEnumerable<object[]> PreviewFormulas()
            => Examples.ByContext
                .SelectMany(entry => entry.Value.Select(example => (Kind: entry.Key, Example: example)))
                .Where(e => e.Example.Formula.Length > 0)
                .Select(e => new object[] { $"{e.Kind}:{e.Example.Id}" });

        private static string PreviewFormula(string key)
            => Examples.ByContext.SelectMany(entry => entry.Value.Select(example => (Key: $"{entry.Key}:{example.Id}", example.Formula)))
                .First(e => e.Key == key).Formula;

        [Theory]
        [MemberData(nameof(PreviewFormulas))]
        public void GivesTheResultsOfTheTreeInterpreter_ForTheFormulasOfTheWebPreview(string key)
            => AssertSame(PreviewFormula(key));

        [Theory]
        // Side effects in the order of the parsing queue, also in the branches of IF
        [InlineData("TRACE(1) + TRACE(2, TRACE(3)) * TRACE(4)")]
        [InlineData("IF(I > 3, TRACE(\"then\", I), TRACE(\"else\", I))")]
        [InlineData("$x = IF(TRACE(I) > 2, 1, 2)\n$x + TRACE(\"x\", $x)")]
        [InlineData("IF(1, TRACE(1), TRACE(2))")]
        // Writes on the selected path only
        [InlineData("IF(I > 2, STORE(\"a\", I), STORE(\"b\", I))\nRECALL(\"a\", 0) + RECALL(\"b\", 0)")]
        [InlineData("AND(I > 3, STORE(\"c\", I))\nOR(I > 3, STORE(\"d\", I))\n[RECALL(\"c\"), RECALL(\"d\")]")]
        [InlineData("IF(I, STORE(\"e\", 1), STORE(\"f\", 2))")]
        // Two writes on different levels: the deeper one is evaluated first in the queue
        [InlineData("[STORE(\"g\", 1), [STORE(\"g\", 2)]]\nRECALL(\"g\")")]
        [InlineData("STORE(\"h\", RECALL(\"h\", 0) + 1)\nRECALL(\"h\")")]
        [InlineData("MAP([1, 2, 3], (x) => STORE(\"m\" + TEXT(x), x * I))\nRECALL(\"m2\")")]
        [InlineData("IF(I > 1, MAP([1, 2], (x) => IF(x > 1, STORE(\"n\", x), CLEAR(\"n\"))), 0)\nRECALL(\"n\", -1)")]
        [InlineData("STORE(\"p\", I)\nCLEAR(\"p\")\nSTORE(\"q\", I)\n[RECALL(\"p\"), RECALL(\"q\")]")]
        [InlineData("IF(I > 2, 1 / 0, STORE(\"r\", I))")]
        [InlineData("MAP([1, 2], (x) => IF(x > 1, STORE(\"s\", x * I), 0))\nRECALL(\"s\", -1)")]
        // Variables, lambdas and scopes
        [InlineData("$f = (x) => (y) => x + y + I\n$g = $f(10)\n$g(5)")]
        [InlineData("$a = 1\n$a = $a + 1\n$b\n$b = 3\n$a * $b")]
        [InlineData("@array_indexing = 1\nI")]
        [InlineData("$x = (a, a) => a\n$x(1, 2)")]
        [InlineData("((x) => x * 2)(I)")]
        [InlineData("REDUCE(SEQ(5), (acc, e) => acc + e * I, 0)")]
        [InlineData("$rec = (n) => IF(n <= 0, 0, n + $rec(n - 1))\n$rec(10)")]
        [InlineData("PREV + 1")]
        [InlineData("LEN(HISTORY)")]
        [InlineData("UNKNOWN_FUNCTION(1)")]
        [InlineData("$missing + 1")]
        [InlineData("SET $x 5\nINIT $x 6\nCOND_SET $y 1\n$x")]
        [InlineData("@suppress_errors = true\n1 / 0\n2")]
        [InlineData("IF(\"text\", TRACE(1), TRACE(2))")]
        [InlineData("AVG([1, null, 3])\nAVG(SEQ(100))")]
        public void KeepsTheOrderOfEvaluationAndTheWritesToTheMemory(string formula) => AssertSame(formula);

        [Fact]
        public void SharedValues_CannotBeChanged()
        {
            Assert.True(Value.Null().SetValue(Value.Null()).IsFailed());
            Assert.True(Value.Boolean(true, "true").SetValue(Value.Boolean(false, "false")).IsFailed());
            Assert.Equal("true", Value.Boolean(true, "true").Expression);
            Assert.Equal(Errors.SuccessCode, ((IError)Value.Success().Raw!).Code);

            // A value with another expression is a new value, which can be changed as before
            Value other = Value.Boolean(true, "TRUE");
            Assert.True(other.SetValue(Value.Boolean(false, "false")).IsSuccess());
        }

        [Fact]
        public void ElementTypesOfALongArray_AreCheckedForEveryElementType()
        {
            Env environment = Env.Create();
            var context = Context.Create(environment);
            Value numbers = Value.Array(Enumerable.Range(0, 100).Select(i => (IValue)Value.Number(i)), "");
            Value mixed = Value.Array([.. Enumerable.Range(0, 99).Select(i => (IValue)Value.Number(i)), Value.Text("a", "\"a\"")], "");
            IFunction avg = environment.GetFunction("AVG")!;

            for (int i = 0; i < 3; i++)
            {
                Assert.Equal(49.5, avg.Invoke([numbers], context).Raw);
                Assert.Equal(Types.ErrorName, avg.Invoke([mixed], context).Type.Base);
            }
        }
    }
}
