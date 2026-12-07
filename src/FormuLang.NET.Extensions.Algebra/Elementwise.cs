using FormuLang.NET.Abstractions.Functions;
using FormuLang.NET.Abstractions.Primitives;
using FormuLang.NET.Abstractions.Structures;
using FormuLang.NET.Core.Functions;
using FormuLang.NET.Core.Primitives;
using static FormuLang.NET.Extensions.Algebra.AlgebraShape;
using static FormuLang.NET.Extensions.Algebra.AlgebraValues;

namespace FormuLang.NET.Extensions.Algebra
{
    /// <summary>
    /// The element-wise arithmetic of Algebra (docs/standards/algebra/README.md#element-wise-arithmetic): overloads of
    /// <c>ADD</c>, <c>SUB</c>, <c>MUL</c>, <c>DIV</c> and <c>NEG</c> for Arrays, added after the Core overloads.
    /// The first Error element is the result, without computing the next ones (conformance I42).
    /// </summary>
    public static class Elementwise
    {
        /// <summary>
        /// The overloads of a binary function <b>F</b> (<c>ADD</c>, <c>SUB</c>, <c>MUL</c>, <c>DIV</c>) for Arrays.
        /// </summary>
        /// <param name="core">The function before the overloads are added: it computes a pair of Numbers or <c>null</c>.</param>
        public static IReadOnlyList<IFunctionOverload> Overloads(IFunction core)
        {
            string name = core.Name;

            // Overload A: Array and Array
            IValue Pair(IValue[] a, IValue[] b, IContext context)
            {
                if (a.Length != b.Length)
                    return OperationError($"{name}: the arrays have different lengths ({a.Length} and {b.Length}).");

                var result = new IValue[a.Length];

                for (int k = 0; k < a.Length; k++)
                {
                    IValue x = a[k], y = b[k];
                    IValue[]? xs = ArrayElements(x), ys = ArrayElements(y);
                    IValue element;

                    if (xs != null && ys != null)
                        element = Pair(xs, ys, context);
                    else if (IsScalar(x) && IsScalar(y))
                        element = core.Invoke(new[] { x, y }, context);
                    else
                        return OperationError($"{name}: the elements at the position {k} are neither two Arrays nor two Numbers or null.");

                    if (IsError(element))
                        return element;

                    result[k] = element;
                }

                return Array(result);
            }

            // Overloads B and C: an Array and a scalar, on either side
            IValue WithScalar(IValue[] array, IValue scalar, bool scalarFirst, IContext context)
            {
                var result = new IValue[array.Length];

                for (int k = 0; k < array.Length; k++)
                {
                    IValue x = array[k];
                    IValue[]? xs = ArrayElements(x);
                    IValue element;

                    if (xs != null)
                        element = WithScalar(xs, scalar, scalarFirst, context);
                    else if (IsScalar(x))
                        element = core.Invoke(scalarFirst ? new[] { scalar, x } : new[] { x, scalar }, context);
                    else
                        return OperationError($"{name}: the element at the position {k} is neither an Array, a Number nor null.");

                    if (IsError(element))
                        return element;

                    result[k] = element;
                }

                return Array(result);
            }

            static ArgumentTemplate ArrayArg(string argument) => ArgumentTemplate.Of(argument, Types.Array);
            static ArgumentTemplate ScalarArg(string argument) => ArgumentTemplate.Of(argument, Types.Number, nullable: true);

            return
            [
                new FunctionOverload([ArrayArg("a"), ArrayArg("b")], (args, context) => Pair((IValue[])args[0].Raw!, (IValue[])args[1].Raw!, context)),
                new FunctionOverload([ArrayArg("a"), ScalarArg("b")], (args, context) => WithScalar((IValue[])args[0].Raw!, args[1], false, context)),
                new FunctionOverload([ScalarArg("a"), ArrayArg("b")], (args, context) => WithScalar((IValue[])args[1].Raw!, args[0], true, context)),
            ];
        }

        /// <summary>The overload <c>NEG(num &lt;Array&gt;)</c>.</summary>
        /// <param name="core">The function <c>NEG</c> before the overload is added.</param>
        public static IReadOnlyList<IFunctionOverload> NegationOverloads(IFunction core)
        {
            IValue Negate(IValue[] elements, IContext context)
            {
                var result = new IValue[elements.Length];

                for (int k = 0; k < elements.Length; k++)
                {
                    IValue x = elements[k];
                    IValue[]? xs = ArrayElements(x);
                    IValue element;

                    if (xs != null)
                        element = Negate(xs, context);
                    else if (IsScalar(x))
                        element = core.Invoke(new[] { x }, context);
                    else
                        return OperationError($"NEG: the element at the position {k} is neither an Array, a Number nor null.");

                    if (IsError(element))
                        return element;

                    result[k] = element;
                }

                return Array(result);
            }

            return [new FunctionOverload([ArgumentTemplate.Of("num", Types.Array)], (args, context) => Negate((IValue[])args[0].Raw!, context))];
        }
    }
}
