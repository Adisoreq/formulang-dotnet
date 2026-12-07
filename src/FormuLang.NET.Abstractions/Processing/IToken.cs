using FormuLang.NET.Abstractions.Operators;

namespace FormuLang.NET.Abstractions.Processing
{
    public interface IToken
    {
        public TokenType Type { get; }
        public string Value { get; }

        /// <summary>
        /// Line of the first character of the token (from 1), or <c>null</c> if the tokenizer does not record positions.
        /// </summary>
        public int? Line => null;

        /// <summary>
        /// Column of the first character of the token (from 1), or <c>null</c> if the tokenizer does not record positions.
        /// </summary>
        public int? Column => null;

        /// <summary>
        /// The unit suffix of a <see cref="TokenType.Number"/> token, e.g. <c>cm</c> of <c>250cm</c> (a unit literal of the
        /// Units standard, docs/standards/units/README.md#unit-literals); <c>null</c> for a number without a suffix.
        /// <see cref="Value"/> is the number part.
        /// </summary>
        public string? Unit => null;

        public bool IsOperator() => Type == TokenType.Operator;
    }
}
