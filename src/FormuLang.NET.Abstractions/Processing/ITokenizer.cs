namespace FormuLang.NET.Abstractions.Processing
{
    public interface ITokenizer
    {
        public ITokenizationResult Tokenize(string expression);

        /// <summary>
        /// Tokenizes with options, e.g. the unit suffixes of the Units standard. By default the options are ignored.
        /// </summary>
        public ITokenizationResult Tokenize(string expression, TokenizationOptions options) => Tokenize(expression);
    }

    /// <summary>
    /// Options of one tokenization (since <c>1.4.0</c>).
    /// </summary>
    /// <param name="UnitSuffixes">
    /// A decimal number directly followed by a letter opens a unit suffix (the unit literals of the Units standard,
    /// docs/standards/units/README.md#unit-literals) instead of an Identifier token.
    /// </param>
    /// <param name="Follows">
    /// Whether the character at the line and the column (from 1) of the tokenized text directly follows the character
    /// before it in the original formula, i.e. the clean-up removed no white space or comment between them. Used for the
    /// <c>/</c> and <c>^</c> of a unit suffix; <c>null</c>: every character follows the previous one.
    /// </param>
    public sealed record TokenizationOptions(bool UnitSuffixes = false, Func<int, int, bool>? Follows = null);

    /// <summary>
    /// Syntax added by extension standards (docs/standards/README.md, "Syntax added by extension standards"), enabled in
    /// an environment by the registration of the standard (<see cref="Structures.IEnvironment.HasSyntax"/>).
    /// </summary>
    public static class SyntaxFeature
    {
        /// <summary>Unit literals of Units: <c>250cm</c> is <c>QTY(250, "cm")</c>.</summary>
        public const string UnitLiterals = "unitLiterals";
    }
}
