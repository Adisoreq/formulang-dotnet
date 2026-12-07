using FormuLang.NET.Abstractions.Functions;
using FormuLang.NET.Abstractions.Primitives;
using FormuLang.NET.Abstractions.Processing;
using FormuLang.NET.Core.Functions;
using FormuLang.NET.Core.Primitives;
using FormuLang.NET.Core.Processing;
using FormuLang.NET.Core.Structures;
using Env = FormuLang.NET.Core.Structures.Environment;

namespace FormuLang.NET.Core.Tests
{
    /// <summary>
    /// The hooks of the core for extension standards (since 1.4.0): added overloads, overload guards, templates of
    /// several types, environment and warning checks, and the unit-literal syntax of Units.
    /// </summary>
    public class ExtensionHooksTests
    {
        private static FunctionOverload ArrayPlus()
            => new([ArgumentTemplate.Of("a", Types.Array), ArgumentTemplate.Of("b", Types.Array)],
                (_, _) => Value.Text("arrays", "\"arrays\""));

        // Added overloads

        [Fact]
        public void ExtendFunction_AddsOverloadsAfterTheExistingOnes_InOneEnvironmentOnly()
        {
            var environment = Env.Create();
            var other = Env.Create();
            IFunction original = environment.GetFunction("ADD")!;

            Assert.Same(original, environment.ExtendFunction("ADD", [ArrayPlus()]));

            var executor = Executor.Create();
            Assert.Equal("arrays", executor.Execute("[1] + [2]", environment).Value.ToString());
            Assert.Equal("3", executor.Execute("1 + 2", environment).Value.ToString());
            Assert.StartsWith("[ARGUMENT_ERROR", executor.Execute("[1] + [2]", other).Value.ToString());
            Assert.Same(original, other.GetFunction("ADD"));

            var extended = Assert.IsType<Function>(environment.GetFunction("ADD"));
            Assert.True(extended.SideEffectFree);
            Assert.Equal(original.Overloads.Count() + 1, extended.Overloads.Count());
        }

        [Fact]
        public void ExtendFunction_KeepsAProcedure()
        {
            var environment = Env.Create();
            var original = Assert.IsType<Procedure>(environment.GetFunction("STORE"));

            environment.ExtendFunction("STORE", []);

            var extended = Assert.IsType<Procedure>(environment.GetFunction("STORE"));
            Assert.Equal(original.ParameterCount, extended.ParameterCount);
            Assert.Equal(original.TakesVariable, extended.TakesVariable);
            Assert.Equal(original.WritesMemoryOnly, extended.WritesMemoryOnly);
        }

        [Fact]
        public void ExtendFunction_ThrowsForAnUnknownOrADerivedFunction()
        {
            var environment = Env.Create();

            Assert.Throws<InvalidOperationException>(() => environment.ExtendFunction("NOPE", []));
            Assert.Throws<InvalidOperationException>(() => environment.ExtendFunction("AND", [])); // short circuit
        }

        [Fact]
        public void ExtendFunction_PreparesAndCompilesAgain()
        {
            var environment = Env.Create();
            var executor = Executor.Create();
            IPreparedFormula prepared = executor.Prepare("$a = [1]\n$a + [2]", Context.Create(environment));
            int revision = environment.FunctionsRevision;

            Assert.StartsWith("[ARGUMENT_ERROR", executor.Evaluate(prepared, Context.Create(environment)).Value.ToString());

            environment.ExtendFunction("ADD", [ArrayPlus()]);

            Assert.NotEqual(revision, environment.FunctionsRevision);
            Assert.False(((PreparedFormula)prepared).IsPreparedFor(environment));
            Assert.Equal("arrays", executor.Evaluate(prepared, Context.Create(environment)).Value.ToString());
            Assert.Equal("arrays", executor.Execute("[1] + [2]", environment).Value.ToString());
        }

        // Guards and templates of several types

        [Fact]
        public void OverloadGuard_MatchesOnlyTheValuesItAccepts()
        {
            var environment = Env.Create();
            environment.ExtendFunction("SUM", [new FunctionOverload([ArgumentTemplate.Of("values", Types.Array)],
                (_, _) => Value.Text("texts", "\"texts\""),
                (args, _) => ((IValue[])args[0].Raw!).All(v => v.Type.Base == Types.TextName))]);

            var executor = Executor.Create();
            Assert.Equal("texts", executor.Execute("SUM([\"a\"])", environment).Value.ToString());
            Assert.Equal("3", executor.Execute("SUM([1, 2])", environment).Value.ToString());
            Assert.StartsWith("[ARGUMENT_ERROR", executor.Execute("SUM([1, \"a\"])", environment).Value.ToString());
        }

        [Fact]
        public void OneOf_MatchesEveryTypeAndPrintsThem()
        {
            ArgumentTemplate template = ArgumentTemplate.OneOf("a", [Types.Of(Types.ObjectName, "Units.Quantity"), Types.Number, Types.Text], nullable: true);
            Assert.Equal("a <Units.Quantity | Number | Text | Null>", template.ToString());
            Assert.Throws<ArgumentException>(() => ArgumentTemplate.OneOf("a", []));

            var environment = Env.Create();
            environment.RegisterFunction(new Function("KIND", [new FunctionOverload([ArgumentTemplate.OneOf("a", [Types.Number, Types.Text], nullable: true)],
                (args, _) => Value.Text(args[0].Type.Base, "\"\""))]) { SideEffectFree = true });

            var executor = Executor.Create();
            Assert.Equal("Number", executor.Execute("KIND(1)", environment).Value.ToString());
            Assert.Equal("Text", executor.Execute("KIND(\"a\")", environment).Value.ToString());
            Assert.Equal("Null", executor.Execute("KIND(null)", environment).Value.ToString());
            Assert.StartsWith("[ARGUMENT_ERROR", executor.Execute("KIND(true)", environment).Value.ToString());
        }

        // Checks

        [Fact]
        public void EnvironmentCheck_IsAnErrorOfTheValidation()
        {
            var environment = Env.Create();
            environment.RegisterEnvironmentCheck((_, report) => report(Errors.EnvironmentError("Broken.")));

            Assert.Contains(Validator.ValidateEnvironment(environment).Errors, e => e.Message == "Broken.");
            Assert.StartsWith("[ENVIRONMENT_ERROR", Executor.Create().Execute("1", environment).Value.ToString());
        }

        [Fact]
        public void WarningCheck_ReportsAtThePositionOfTheSequence()
        {
            var environment = Env.Create();
            environment.RegisterWarningCheck((root, report, _) =>
            {
                if (root is CallNode { Name: "EQU" })
                    report("TEST_WARNING", "An equality.");
            });

            var result = Executor.Create().Execute("$a = 1\n  $a == 1", environment);
            IWarning warning = Assert.Single(result.Warnings, w => w.Code == "TEST_WARNING");
            Assert.Equal((2, 3), (warning.Line, warning.Column));
        }

        // Unit literals

        private static string[] Tokens(string formula, TokenizationOptions? options)
            => Tokenizer.Tokenize(formula, options).Tokens.Select(t => t.ToString()!).ToArray();

        [Theory]
        [InlineData("250cm", "(Number: '250' 'cm')")]
        [InlineData("9.81m/s^2", "(Number: '9.81' 'm/s^2')")]
        [InlineData("1m^-1", "(Number: '1' 'm^-1')")]
        [InlineData("5em", "(Number: '5' 'em')")]
        [InlineData("1e3m", "(Number: '1e3' 'm')")]
        [InlineData("0x1Fm", "(Number: '0x1F')|(Identifier: 'm')")]
        [InlineData("10m/2", "(Number: '10' 'm')|(Operator: '/')|(Number: '2')")]
        [InlineData("10m^x", "(Number: '10' 'm')|(Operator: '^')|(Identifier: 'x')")]
        public void UnitSuffixes(string formula, string expected)
            => Assert.Equal(expected.Split('|'), Tokens(formula, new TokenizationOptions(UnitSuffixes: true)));

        [Fact]
        public void WithoutUnitSuffixes_TheLettersAreAnIdentifier()
            => Assert.Equal(["(Number: '250')", "(Identifier: 'cm')"], Tokens("250cm", null));

        [Fact]
        public void Follows_SeparatesADivisionWrittenWithSpaces()
        {
            (_, CleanUpPositions positions) = Cleaner.CleanUpWithPositions("10m / s + 10m/s");

            Assert.False(positions.Follows(1, 4)); // "/" after the removed space
            Assert.True(positions.Follows(1, 2));
            Assert.False(positions.Follows(1, 1));
        }

        [Fact]
        public void ParserMakesACallOfQty()
        {
            var tokens = Tokenizer.Tokenize("250cm", new TokenizationOptions(UnitSuffixes: true)).Tokens;
            var parsing = new Parser().Parse(tokens);

            var call = Assert.IsType<CallNode>(parsing.Sequences[0].Root);
            Assert.Equal("QTY", call.Name);
            Assert.Equal("250cm", call.Literal);
            Assert.Equal("QTY(250,\"cm\")", call.Key);
        }

        [Theory]
        [InlineData("1 +\n250cm", "\"250cm\" at line 2 is a number with a unit, which requires the \"units-1.0\" standard. Otherwise, put an operator between \"250\" and \"cm\".")]
        [InlineData("250 cm", "Unexpected")]
        [InlineData("0x10m", "Unexpected")]
        public void WithoutUnits_ANumberWithLettersNamesUnits(string formula, string message)
        {
            IValue value = FormulaRunner.Execute(formula).Value;
            var error = Assert.IsAssignableFrom<IError>(value.Raw);
            Assert.Equal("SYNTAX_ERROR", error.Name);
            Assert.StartsWith(message, error.Message);
        }
    }
}
