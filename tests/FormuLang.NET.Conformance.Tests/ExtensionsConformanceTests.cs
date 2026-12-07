using FormuLang.NET.Extensions.Algebra;
using FormuLang.NET.Extensions.Units;

namespace FormuLang.NET.Conformance.Tests
{
    /// <summary>
    /// Overloads and syntax added by extension standards (docs/standards/README.md): every formula that gives a value
    /// without an extension standard gives the same value with it. The Core and Stock cases of the conformance tests run
    /// in an environment that also supports Algebra and Units, and must give the same outcomes. A case whose formula
    /// results in an Error may give a value with them (e.g. <c>[1] + [2]</c> with Algebra), so it is not compared.
    /// </summary>
    public class ExtensionsConformanceTests
    {
        private static readonly string[] Extensions = [AlgebraStandard.Identifier, UnitsStandard.Identifier];

        private static IEnumerable<ConformanceCase> Cases => ConformanceRunner.Cases.Values.Where(c =>
            !c.Standards.Any(s => s.StartsWith("algebra-", StringComparison.Ordinal) || s.StartsWith("units-", StringComparison.Ordinal))
            && c.Standards.All(ConformanceRunner.SupportedStandards.Contains)
            && !ConformanceTests.KnownDeviations.ContainsKey(c.Id)
            && !c.Expected.TryGetProperty("error", out _));

        public static TheoryData<string> CaseIds()
        {
            var data = new TheoryData<string>();
            foreach (ConformanceCase testCase in Cases)
                data.Add(testCase.Id);
            return data;
        }

        [Fact]
        public void CoversTheCoreCases()
            => Assert.True(Cases.Count(c => c.File.StartsWith("core/", StringComparison.Ordinal)) > 100);

        [Theory]
        [MemberData(nameof(CaseIds))]
        public void CaseWithAlgebraAndUnits(string id)
        {
            ConformanceCase testCase = ConformanceRunner.Cases[id];
            IReadOnlyList<string> problems = ConformanceRunner.Run(testCase, Extensions);
            Assert.True(problems.Count == 0, $"{id} ({testCase.File}):\n{string.Join("\n", problems)}\nFormula:\n{testCase.Formula}");
        }
    }
}
