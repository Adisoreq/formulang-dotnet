using FormuLang.NET.Abstractions.Primitives;
using FormuLang.NET.Abstractions.Structures;
using FormuLang.NET.Core;
using FormuLang.NET.Core.Primitives;

namespace FormuLang.NET.Extensions.Algebra
{
    /// <summary>
    /// Vectors and matrices (docs/standards/algebra/README.md#vectors-and-matrices): plain Array values. A matrix of
    /// numbers has <c>null</c> for a <c>null</c> element; positions are zero-based.
    /// </summary>
    internal static class AlgebraShape
    {
        /// <summary>Whether the value is a Number or <c>null</c>: an element of a vector, or the scalar of the element-wise arithmetic.</summary>
        public static bool IsScalar(IValue value)
        {
            string type = value.Type.Base;
            return type == Types.NumberName || type == Types.NullName;
        }

        /// <summary>The elements of an Array value, or <c>null</c> for another value.</summary>
        public static IValue[]? ArrayElements(IValue value)
            => value.Type.Base == Types.ArrayName ? value.Raw as IValue[] : null;

        /// <summary>The elements of a vector (a non-empty Array of Numbers and <c>null</c>), or <c>null</c> if the value is not a vector.</summary>
        public static double?[]? VectorOf(IValue value)
        {
            IValue[]? elements = ArrayElements(value);
            if (elements == null || elements.Length == 0)
                return null;

            var numbers = new double?[elements.Length];

            for (int i = 0; i < elements.Length; i++)
            {
                IValue element = elements[i];

                if (!IsScalar(element))
                    return null;

                numbers[i] = element.Type.Base == Types.NullName ? null : (double)element.Raw!;
            }

            return numbers;
        }

        /// <summary>The rows of a matrix (a non-empty Array of vectors of the same length), or <c>null</c> if the value is not a matrix.</summary>
        public static double?[][]? MatrixOf(IValue value)
        {
            IValue[]? rows = ArrayElements(value);
            if (rows == null || rows.Length == 0)
                return null;

            var matrix = new double?[rows.Length][];

            for (int i = 0; i < rows.Length; i++)
            {
                double?[]? vector = VectorOf(rows[i]);

                if (vector == null || vector.Length != (i == 0 ? vector.Length : matrix[0].Length))
                    return null;

                matrix[i] = vector;
            }

            return matrix;
        }

        /// <summary>A square matrix, or <c>null</c>.</summary>
        public static double?[][]? SquareMatrixOf(IValue value)
            => MatrixOf(value) is double?[][] matrix && matrix.Length == matrix[0].Length ? matrix : null;

        public static bool HasNull(double?[] vector) => System.Array.Exists(vector, v => v == null);

        public static bool HasNull(double?[][] matrix) => System.Array.Exists(matrix, HasNull);

        /// <summary>A copy of a matrix without <c>null</c> elements (checked before).</summary>
        public static double[][] Numbers(double?[][] matrix)
            => matrix.Select(row => row.Select(v => v!.Value).ToArray()).ToArray();
    }

    internal static class AlgebraValues
    {
        public static IValue OperationError(string message) => Value.Error(Errors.OperationError(message), "");

        public static IValue InvalidIndexError(string message) => Value.Error(Errors.InvalidIndexError(message), "");

        public static IValue Null() => Value.Null("null");

        public static IValue Boolean(bool value) => Value.Boolean(value, value ? "true" : "false");

        public static bool IsError(IValue value) => value.Type.Base == Types.ErrorName;

        /// <summary>A Number; <c>-0</c> is <c>0</c>, as in the Core functions.</summary>
        public static IValue Number(double value) => Value.Number(value == 0 ? 0 : value);

        public static IValue Array(IEnumerable<IValue> values) => Value.Array(values, "");

        public static IValue Vector(IEnumerable<double?> values) => Array(values.Select(v => v is double d ? Number(d) : Null()));

        public static IValue Vector(IEnumerable<double> values) => Array(values.Select(Number));

        public static IValue Matrix(IEnumerable<IEnumerable<double?>> rows) => Array(rows.Select(Vector));

        public static IValue Matrix(IEnumerable<IEnumerable<double>> rows) => Array(rows.Select(Vector));

        /// <summary>A finite Number, or the <c>OPERATION_ERROR</c> of a result that is not finite.</summary>
        public static IValue Finite(string name, double value) => double.IsFinite(value) ? Number(value) : NotFinite(name);

        public static IValue NotFinite(string name) => OperationError($"{name}: the result is not a finite number.");

        public static bool AllFinite(IEnumerable<double> values) => values.All(double.IsFinite);

        /// <summary>Value of the <c>array_indexing</c> environment variable in the current execution.</summary>
        public static double ArrayIndexing(IContext context)
        {
            IObject variables = context.EnvironmentVariables;
            return variables.HasKey("array_indexing") && variables.GetProperty("array_indexing").GetValue().Raw is double indexing ? indexing : 0;
        }
    }
}
