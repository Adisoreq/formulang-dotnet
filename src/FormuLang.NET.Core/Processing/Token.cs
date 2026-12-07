using FormuLang.NET.Abstractions.Processing;
using FormuLang.NET.Abstractions.Operators;

namespace FormuLang.NET.Core.Processing
{
    internal class Token : IToken
    {
        public TokenType Type { get; private set; }
        public string Value { get; private set; }

        /// <summary>
        /// Line of the first character of the token, from 1 (the <see cref="Tokenizer"/> gives the line of the text it
        /// tokenizes; the executor maps it to the original formula).
        /// </summary>
        public int? Line { get; }

        /// <summary>
        /// Column of the first character of the token, from 1.
        /// </summary>
        public int? Column { get; }

        /// <summary>
        /// The unit suffix of a Number token (a unit literal of the Units standard), e.g. <c>cm</c> of <c>250cm</c>.
        /// </summary>
        public string? Unit { get; }

        internal Token(TokenType type, string value, int? line = null, int? column = null, string? unit = null)
        {
            Type = type;
            Value = value;
            Line = line;
            Column = column;
            Unit = unit;
        }

        private string DisplayValue => 
            Value.Replace("\n", "\\n")
                .Replace("\r", "\\r")
                .Replace("\t", "\\t");

        public override string ToString()
        {
            return Unit == null ? $"({Type}: '{DisplayValue}')" : $"({Type}: '{DisplayValue}' '{Unit}')";
        }
    }
}
