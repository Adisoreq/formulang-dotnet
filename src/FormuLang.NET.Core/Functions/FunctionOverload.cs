using FormuLang.NET.Abstractions.Functions;
using FormuLang.NET.Abstractions.Primitives;
using FormuLang.NET.Abstractions.Structures;
using FormuLang.NET.Core.Utils;

namespace FormuLang.NET.Core.Functions
{
    /// <param name="parameters">Arguments that match the overload's template.</param>
    /// <param name="context">Context of the current execution.</param>
    public delegate IValue FunctionImplementation(IReadOnlyList<IValue> parameters, IContext context);

    /// <summary>
    /// An additional condition of an overload, checked after the arguments match its template: an overload of an
    /// extension standard that matches only some values of a type (e.g. the <c>SUM</c> of Units matches only an Array of
    /// quantities). An overload whose condition is not met is not matched, like an overload whose template is not.
    /// </summary>
    public delegate bool OverloadGuard(IReadOnlyList<IValue> parameters, IContext context);

    public class FunctionOverload : IFunctionOverload
    {
        private readonly FunctionImplementation _implementation;
        private readonly OverloadGuard? _guard;
        private readonly IArgumentTemplate[] _template;

        // The base type of every argument of a template of one argument each, of a base type or of any type (null), as
        // the operators and most functions have; null for a template that needs the general rules
        private readonly string?[]? _simpleBases;
        private readonly bool[]? _simpleNullable;

        public IEnumerable<IArgumentTemplate> Template => _template;

        /// <param name="template">Parameter positions, in order.</param>
        /// <param name="implementation">Computes the result. Called only with arguments that match <paramref name="template"/>.</param>
        /// <exception cref="ArgumentException">The template breaks the argument collection rules.</exception>
        public FunctionOverload(IEnumerable<IArgumentTemplate> template, FunctionImplementation implementation)
            : this(template, implementation, null) { }

        /// <param name="template">Parameter positions, in order.</param>
        /// <param name="implementation">Computes the result. Called only with arguments that match <paramref name="template"/> and <paramref name="guard"/>.</param>
        /// <param name="guard">Condition checked after the arguments match the template; <c>null</c> for none.</param>
        /// <exception cref="ArgumentException">The template breaks the argument collection rules.</exception>
        public FunctionOverload(IEnumerable<IArgumentTemplate> template, FunctionImplementation implementation, OverloadGuard? guard)
        {
            _template = template.ToArray();
            _implementation = implementation;
            _guard = guard;

            var validation = ArgumentUtils.ValidateCollection(_template);
            if (validation.IsFailed())
                throw new ArgumentException(validation.Message, nameof(template));

            if (_template.All(t => !t.Multiple && !t.Optional && t.ElementType == null && t.Alternatives.Count == 0 && (t.AnyType || !t.Type.HasExtension())))
            {
                _simpleBases = _template.Select(t => t.AnyType ? null : t.Type.Base).ToArray();
                _simpleNullable = _template.Select(t => t.Nullable).ToArray();
            }
        }

        public IValue Invoke(IEnumerable<IValue> parameters, IContext context)
        {
            return _implementation(parameters as IReadOnlyList<IValue> ?? parameters.ToArray(), context);
        }

        /// <summary>
        /// Whether the arguments match the template (docs/implementation/argument_collection_template.md). A template of
        /// one argument each, of a base type or of any type, is compared without the general rules.
        /// </summary>
        public bool Matches(IEnumerable<IValue> parameters, IContext context)
        {
            if (_guard == null)
                return MatchesTemplate(parameters, context);

            IReadOnlyList<IValue> values = parameters as IReadOnlyList<IValue> ?? parameters.ToArray();
            return MatchesTemplate(values, context) && _guard(values, context);
        }

        private bool MatchesTemplate(IEnumerable<IValue> parameters, IContext context)
        {
            if (_simpleBases == null)
                return ArgumentUtils.MatchCollection(parameters, _template, context.Environment);

            IReadOnlyList<IValue> values = parameters as IReadOnlyList<IValue> ?? parameters.ToArray();

            if (values.Count != _simpleBases.Length)
                return false;

            for (int i = 0; i < _simpleBases.Length; i++)
            {
                string? expected = _simpleBases[i];

                if (expected == null)
                    continue;

                string actual = values[i].Type.Base;

                if (actual != expected && !(_simpleNullable![i] && actual == Primitives.Types.NullName))
                    return false;
            }

            return true;
        }

        public override string ToString() => $"({ArgumentUtils.PrintCollection(Template)})";
    }
}
