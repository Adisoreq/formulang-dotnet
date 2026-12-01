// Benchmark of formulas executed for every candle (Iteration Contexts of the Stock standard).
//
//   dotnet run -c Release --project bench/FormuLang.NET.Benchmarks                  all cases, 10 000 candles
//   dotnet run -c Release --project bench/FormuLang.NET.Benchmarks -- 2000 rsi ema  2 000 candles, only the cases whose name contains "rsi" or "ema"
//
// Every case reports the time per candle (the shortest of the runs) and, where a plain C# implementation exists, how many
// times slower the formula is. The results of the formulas are checked against the plain implementations, so a faster
// evaluator that computes something else fails here. The formulas are those of bench/run.ts of FormuLang-TS, so the
// times of the two libraries can be compared.

using System.Diagnostics;
using System.Globalization;
using FormuLang.NET.Abstractions.Primitives;
using FormuLang.NET.Abstractions.Processing;
using FormuLang.NET.Core.Primitives;
using FormuLang.NET.Core.Processing;
using FormuLang.NET.Extensions.Stock;
using FormuLang.NET.Extensions.Stock.Contexts;
using FormuLang.NET.Extensions.Stock.Registry;
using Env = FormuLang.NET.Core.Structures.Environment;

namespace FormuLang.NET.Benchmarks;

internal static class Program
{
    // Formulas (the samples of the web preview)

    private const string Sma = """
        $period = PARAMETERS.period
        $skip = I < $period
        IF($skip, null, AVG(RANGE(CLOSE, I - $period, I)))
        """;

    private const string Ema = """
        $period = PARAMETERS.period
        $alpha = 2 / ($period + 1)
        $x = SOURCE[I]
        $window = RANGE(SOURCE, MAX(I - $period + 1, @array_indexing), I)
        $complete = AND(LEN($window) == $period, LEN(FILTER($window, (e) => ISNULL(e))) == 0)

        IF(ISNULL($x),
           null,
           IF(NOT(ISNULL(PREV)),
              $alpha * $x + (1 - $alpha) * PREV,
              IF($complete, AVG($window), null)))
        """;

    private const string Rsi = """
        $p = PARAMETERS.period
        $n = I - @array_indexing
        $change = IF($n == 0, 0, SOURCE[I] - SOURCE[I - 1])
        $gain = MAX($change, 0)
        $loss = MAX(-$change, 0)
        $sumGain = RECALL("sumGain", 0) + $gain
        $sumLoss = RECALL("sumLoss", 0) + $loss
        STORE("sumGain", $sumGain)
        STORE("sumLoss", $sumLoss)
        $avgGain = IF($n < $p, null, IF($n == $p, $sumGain / $p, (RECALL("avgGain") * ($p - 1) + $gain) / $p))
        $avgLoss = IF($n < $p, null, IF($n == $p, $sumLoss / $p, (RECALL("avgLoss") * ($p - 1) + $loss) / $p))
        STORE("avgGain", $avgGain)
        STORE("avgLoss", $avgLoss)
        IF(ISNULL($avgGain), null, IF($avgLoss == 0, 100, 100 - 100 / (1 + $avgGain / $avgLoss)))
        """;

    private const string Bollinger = """
        $period = PARAMETERS.period
        $k = PARAMETERS.deviations
        $window = RANGE(SOURCE, MAX(I - $period + 1, @array_indexing), I)
        $complete = AND(LEN($window) == $period, LEN(FILTER($window, (e) => ISNULL(e))) == 0)
        $mean = IF($complete, AVG($window), 0)
        $sd = IF($complete, SQRT(AVG(MAP($window, (e) => (e - $mean) ^ 2))), 0)
        IF($complete, { upper: $mean + $k * $sd, middle: $mean, lower: $mean - $k * $sd }, null)
        """;

    private const string Typical = "(HIGH[I] + LOW[I] + CLOSE[I]) / 3";

    private const string Hammer = """
        $c = CANDLES[I]
        $body = ABS($c.close - $c.open)
        $range = $c.high - $c.low
        $lower = MIN($c.open, $c.close) - $c.low
        $upper = $c.high - MAX($c.open, $c.close)
        AND($range > 0, AND($lower >= PARAMETERS.shadow * $body, $upper <= PARAMETERS.max_upper * $range))
        """;

    private const string Momentum = """
        $n = 10
        $t = 0.06
        $now = IF(I < $n, 0, (CLOSE[I] - CLOSE[I - $n]) / CLOSE[I - $n])
        $before = IF(I < $n + 1, 0, (CLOSE[I - 1] - CLOSE[I - 1 - $n]) / CLOSE[I - 1 - $n])
        IF(AND(ABS($now) > $t, ABS($before) <= $t), SIGN($now), NEUTRAL)
        """;

    private const string Crossover = """
        $fast = LOAD_INDICATOR("SMA", { period: 10 })
        $slow = LOAD_INDICATOR("SMA", { period: 30 })
        IF(CROSSOVER($fast, $slow), BUY, IF(CROSSUNDER($fast, $slow), SELL, NEUTRAL))
        """;

    // Candles: a deterministic random walk

    private static Candle[] Candles(int count)
    {
        long seed = 42;
        double Random() => (seed = (seed * 1103515245 + 12345) % 2147483648) / 2147483648.0;
        var result = new Candle[count];
        double close = 100;

        for (int i = 0; i < count; i++)
        {
            double open = close;
            close = Math.Max(1, open * (1 + (Random() - 0.5) * 0.04));
            double high = Math.Max(open, close) * (1 + Random() * 0.01);
            double low = Math.Min(open, close) * (1 - Random() * 0.01);
            result[i] = new Candle(open, high, low, close, Math.Round(Random() * 1000), i * 86_400_000.0);
        }

        return result;
    }

    // Plain C# implementations (the same definitions as the formulas)

    private static double?[] PlainSma(Candle[] c, int period)
    {
        // RANGE(CLOSE, I - period, I) has period + 1 elements
        var result = new double?[c.Length];

        for (int i = period; i < c.Length; i++)
        {
            double sum = 0;
            for (int j = i - period; j <= i; j++)
                sum += c[j].Close;
            result[i] = sum / (period + 1);
        }

        return result;
    }

    private static double?[] PlainEma(Candle[] c, int period)
    {
        double alpha = 2.0 / (period + 1);
        var result = new double?[c.Length];
        double? prev = null;

        for (int i = 0; i < c.Length; i++)
        {
            double? value = null;

            if (prev != null)
                value = alpha * c[i].Close + (1 - alpha) * prev;
            else if (i + 1 >= period)
            {
                double sum = 0;
                for (int j = i - period + 1; j <= i; j++)
                    sum += c[j].Close;
                value = sum / period;
            }

            result[i] = value;
            prev = value;
        }

        return result;
    }

    private static double?[] PlainRsi(Candle[] c, int p)
    {
        var result = new double?[c.Length];
        double sumGain = 0, sumLoss = 0;
        double? avgGain = null, avgLoss = null;

        for (int n = 0; n < c.Length; n++)
        {
            double change = n == 0 ? 0 : c[n].Close - c[n - 1].Close;
            double gain = Math.Max(change, 0);
            double loss = Math.Max(-change, 0);
            sumGain += gain;
            sumLoss += loss;

            if (n < p)
                avgGain = avgLoss = null;
            else if (n == p)
            {
                avgGain = sumGain / p;
                avgLoss = sumLoss / p;
            }
            else
            {
                avgGain = (avgGain!.Value * (p - 1) + gain) / p;
                avgLoss = (avgLoss!.Value * (p - 1) + loss) / p;
            }

            result[n] = avgGain == null ? null : avgLoss == 0 ? 100 : 100 - 100 / (1 + avgGain / avgLoss);
        }

        return result;
    }

    private static double?[] PlainTypical(Candle[] c) => c.Select(x => (double?)((x.High + x.Low + x.Close) / 3)).ToArray();

    // Cases

    private sealed record Setup(Env Environment, Executor Executor, Candle[] Candles, Dictionary<string, IPreparedFormula> Prepared);

    private sealed record Case(string Name, Func<Setup, double?[]> Formula, Func<Candle[], double?[]>? Plain = null);

    private static Core.Primitives.Object Params(params (string Key, double Value)[] entries)
    {
        var obj = new Core.Primitives.Object();
        foreach (var (key, value) in entries)
            obj.InitVariable(key, Value.Number(value));
        return obj;
    }

    private static IPreparedFormula Prepared(Setup setup, string formula, StockContext context)
    {
        if (!setup.Prepared.TryGetValue(formula, out IPreparedFormula? known))
        {
            PreparedFormula result = setup.Executor.Prepare(formula, context);
            if (!result.Successful)
                throw new InvalidOperationException($"The formula does not prepare: {result.Error}");
            setup.Prepared[formula] = known = result;
        }

        return known;
    }

    private static double?[] Numbers(IEnumerable<IValue> values) => values.Select(v => v.Raw is double d ? d : (double?)null).ToArray();

    private static Func<Setup, double?[]> Indicator(string formula, params (string, double)[] parameters) => setup =>
    {
        var context = IndicatorContext.Create(setup.Environment, setup.Candles, Params(parameters), executor: setup.Executor);
        IValue result = setup.Executor.ExecuteIndicator(Prepared(setup, formula, context), context);
        if (result.Raw is not IValue[] values)
            throw new InvalidOperationException($"The indicator failed: {result}");
        return Numbers(values);
    };

    private static Func<Setup, double?[]> Pattern(string formula, params (string, double)[] parameters) => setup =>
    {
        var context = PatternContext.Create(setup.Environment, setup.Candles, setup.Executor, Params(parameters));
        PatternResult result = setup.Executor.ExecutePattern(Prepared(setup, formula, context), context);
        if (!result.Successful)
            throw new InvalidOperationException($"The pattern failed: {result.Error}");
        return result.Indices.Select(i => (double?)i).ToArray();
    };

    private static Func<Setup, double?[]> Strategy(string formula) => setup =>
    {
        var context = StrategyContext.Create(setup.Environment, setup.Candles, setup.Executor);
        StrategyResult result = setup.Executor.ExecuteStrategy(Prepared(setup, formula, context), context);
        if (!result.Successful)
            throw new InvalidOperationException($"The strategy failed: {result.Error}");
        return result.Signals.ToArray();
    };

    private static readonly Case[] Cases =
    [
        new("typical", Indicator(Typical), PlainTypical),
        new("sma-20", Indicator(Sma, ("period", 20)), c => PlainSma(c, 20)),
        new("ema-20", Indicator(Ema, ("period", 20)), c => PlainEma(c, 20)),
        new("rsi-14", Indicator(Rsi, ("period", 14)), c => PlainRsi(c, 14)),
        new("bollinger-20", Indicator(Bollinger, ("period", 20), ("deviations", 2))),
        new("hammer", Pattern(Hammer, ("shadow", 2), ("max_upper", 0.1))),
        new("momentum", Strategy(Momentum)),
        new("crossover", Strategy(Crossover)),
    ];

    // Running

    private static bool Same(double?[] a, double?[] b)
        => a.Length == b.Length && a.Zip(b).All(p => p.First == p.Second
            || (p.First is double x && p.Second is double y && Math.Abs(x - y) <= 1e-9 * Math.Max(1, Math.Abs(x))));

    /// <summary>
    /// The shortest time of the runs, in milliseconds (the run least disturbed by other programs).
    /// </summary>
    private static double Time(Action run, double budgetMs)
    {
        run(); // warm-up
        double best = double.PositiveInfinity;
        int runs = 0;
        var total = Stopwatch.StartNew();

        do
        {
            long started = Stopwatch.GetTimestamp();
            run();
            best = Math.Min(best, Stopwatch.GetElapsedTime(started).TotalMilliseconds);
            runs++;
        } while (total.Elapsed.TotalMilliseconds < budgetMs || runs < 5);

        return best;
    }

    private static int Main(string[] args)
    {
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;

        int count = args.Select(a => int.TryParse(a, out int n) ? n : 0).FirstOrDefault(n => n > 0, 10_000);
        string[] filters = args.Where(a => !int.TryParse(a, out _) && !a.StartsWith("--")).ToArray();

        var environment = Env.Create();
        FormulaRegistry registry = environment.RegisterStock().Registry;
        registry.Indicators.Add("SMA", Sma, new FormulaParameter("period", 20));
        var setup = new Setup(environment, Executor.Create(), Candles(count), []);

        Console.WriteLine($"{count} candles, .NET {System.Environment.Version}");
        Console.WriteLine();
        Console.WriteLine("case".PadRight(14) + "µs/candle".PadLeft(11) + "ms/run".PadLeft(10) + "plain µs".PadLeft(11) + "× plain".PadLeft(10));

        bool failed = false;

        foreach (Case c in Cases)
        {
            if (filters.Length > 0 && !filters.Any(f => c.Name.Contains(f)))
                continue;

            double?[] result = c.Formula(setup);
            string plainCell = "", ratioCell = "";
            double ms = Time(() => c.Formula(setup), 1500);

            if (c.Plain != null)
            {
                double?[] expected = c.Plain(setup.Candles);
                if (!Same(result, expected))
                {
                    failed = true;
                    Console.WriteLine($"{c.Name}: the result differs from the plain implementation");
                }

                double plainMs = Time(() => c.Plain(setup.Candles), 300);
                plainCell = (plainMs * 1000 / count).ToString("F3");
                ratioCell = (ms / plainMs).ToString("F0") + "×";
            }

            Console.WriteLine(c.Name.PadRight(14) + (ms * 1000 / count).ToString("F2").PadLeft(11) + ms.ToString("F1").PadLeft(10)
                + plainCell.PadLeft(11) + ratioCell.PadLeft(10));
        }

        return failed ? 1 : 0;
    }
}
