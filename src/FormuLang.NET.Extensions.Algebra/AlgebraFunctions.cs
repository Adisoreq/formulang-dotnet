using FormuLang.NET.Abstractions.Functions;
using FormuLang.NET.Abstractions.Primitives;
using FormuLang.NET.Core.Functions;
using FormuLang.NET.Core.Primitives;
using FormuLang.NET.Core.Utils;
using static FormuLang.NET.Extensions.Algebra.AlgebraShape;
using static FormuLang.NET.Extensions.Algebra.AlgebraValues;

namespace FormuLang.NET.Extensions.Algebra
{
    /// <summary>
    /// The functions of the Algebra standard (docs/standards/algebra/functions/README.md), with the order of the checks
    /// of the standard: the sizes, then <c>null</c>, then the result.
    /// </summary>
    public static class AlgebraFunctions
    {
        public const string ZerosName = "ZEROS";
        public const string IdentityName = "IDENTITY";
        public const string ShapeName = "SHAPE";
        public const string IsVecName = "ISVEC";
        public const string IsMatName = "ISMAT";
        public const string ColumnName = "COLUMN";
        public const string DotName = "DOT";
        public const string CrossName = "CROSS";
        public const string NormName = "NORM";
        public const string NormalizeName = "NORMALIZE";
        public const string MatmulName = "MATMUL";
        public const string TransposeName = "TRANSPOSE";
        public const string TraceName = "TRACE";
        public const string DetName = "DET";
        public const string InverseName = "INVERSE";
        public const string SolveName = "SOLVE";

        /// <summary>Every function of the Algebra standard; new instances for every call.</summary>
        public static IReadOnlyList<Function> Create() =>
        [
            Zeros(), Identity(), Shape(),
            Check(IsVecName, value => VectorOf(value) != null),
            Check(IsMatName, value => MatrixOf(value) != null),
            Column(), Dot(), Cross(), Norm(), Normalize(), Matmul(), Transpose(), Trace(), Det(), Inverse(), Solve(),
        ];

        private static Function Fn(string name, params FunctionOverload[] overloads) => new(name, overloads) { SideEffectFree = true };

        private static FunctionOverload Arrays(string[] names, FunctionImplementation implementation)
            => new(names.Select(n => (IArgumentTemplate)ArgumentTemplate.Of(n, Types.Array)), implementation);

        private static double Num(IValue value) => (double)value.Raw!;

        private static bool IsSize(double value) => double.IsFinite(value) && Math.Floor(value) == value && value >= 1;

        // Sizes greater than an array can hold (JavaScript cannot create them either)
        private static bool TooLarge(double count) => count > System.Array.MaxLength;

        private static IValue NotVector(string name, string argument)
            => OperationError($"{name}: \"{argument}\" is not a vector (a non-empty Array of Numbers or null).");

        private static IValue NotMatrix(string name, string argument)
            => OperationError($"{name}: \"{argument}\" is not a matrix (a non-empty Array of vectors of the same length).");

        private static IValue NotSquare(string name, string argument)
            => OperationError($"{name}: \"{argument}\" is not a square matrix.");

        // 1. Construction and shape functions

        /// <summary><c>ZEROS(length)</c>, <c>ZEROS(rows, columns)</c>: docs/standards/algebra/functions/ZEROS.md</summary>
        private static Function Zeros() => Fn(ZerosName,
            new FunctionOverload([ArgumentTemplate.Of("length", Types.Number)], (a, _) =>
            {
                double length = Num(a[0]);
                if (!IsSize(length))
                    return OperationError("ZEROS: the length must be a whole number of at least 1.");
                if (TooLarge(length))
                    return OperationError("ZEROS: the vector is too large.");

                return Vector(new double[(int)length]);
            }),
            new FunctionOverload([ArgumentTemplate.Of("rows", Types.Number), ArgumentTemplate.Of("columns", Types.Number)], (a, _) =>
            {
                double rows = Num(a[0]), columns = Num(a[1]);
                if (!IsSize(rows) || !IsSize(columns))
                    return OperationError("ZEROS: the rows and the columns must be whole numbers of at least 1.");
                if (TooLarge(rows * columns))
                    return OperationError("ZEROS: the matrix is too large.");

                return Matrix(Enumerable.Range(0, (int)rows).Select(_ => (IEnumerable<double>)new double[(int)columns]));
            }));

        internal static double[][] IdentityMatrix(int n)
        {
            var matrix = new double[n][];
            for (int i = 0; i < n; i++)
            {
                matrix[i] = new double[n];
                matrix[i][i] = 1;
            }

            return matrix;
        }

        /// <summary><c>IDENTITY(n)</c>: docs/standards/algebra/functions/IDENTITY.md</summary>
        private static Function Identity() => Fn(IdentityName,
            new FunctionOverload([ArgumentTemplate.Of("n", Types.Number)], (a, _) =>
            {
                double n = Num(a[0]);
                if (!IsSize(n))
                    return OperationError("IDENTITY: n must be a whole number of at least 1.");
                if (TooLarge(n * n))
                    return OperationError("IDENTITY: the matrix is too large.");

                return Matrix(IdentityMatrix((int)n));
            }));

        /// <summary><c>SHAPE(value)</c>: docs/standards/algebra/functions/SHAPE.md</summary>
        private static Function Shape() => Fn(ShapeName,
            Arrays(["value"], (a, _) =>
            {
                if (VectorOf(a[0]) is double?[] vector)
                    return Vector(new double[] { vector.Length });
                if (MatrixOf(a[0]) is double?[][] matrix)
                    return Vector(new double[] { matrix.Length, matrix[0].Length });

                return OperationError("SHAPE: the value is neither a vector nor a matrix.");
            }));

        /// <summary><c>ISVEC(value)</c> and <c>ISMAT(value)</c>: docs/standards/algebra/functions/ISVEC.md, ISMAT.md</summary>
        private static Function Check(string name, Func<IValue, bool> test)
            => Fn(name, new FunctionOverload([ArgumentTemplate.Any("value")], (a, _) => Boolean(test(a[0]))));

        /// <summary><c>COLUMN(matrix, index)</c>: docs/standards/algebra/functions/COLUMN.md</summary>
        private static Function Column() => Fn(ColumnName,
            new FunctionOverload([ArgumentTemplate.Of("matrix", Types.Array), ArgumentTemplate.Of("index", Types.Number)], (a, context) =>
            {
                if (MatrixOf(a[0]) is not double?[][] matrix)
                    return NotMatrix(ColumnName, "matrix");

                double index = Num(a[1]);
                double position = index - ArrayIndexing(context);

                if (Math.Floor(index) != index || position < 0 || position >= matrix[0].Length)
                    return InvalidIndexError($"COLUMN: the matrix has no column at the index {StringConverter.NumberToString(index)}.");

                int column = (int)position;
                return Vector(matrix.Select(row => row[column]));
            }));

        // 2. Vector functions

        /// <summary>The sum of <c>a[k] * b[k]</c>, added from the first position, starting from 0.</summary>
        private static double DotProduct(double[] a, double[] b)
        {
            double sum = 0;
            for (int k = 0; k < a.Length; k++)
                sum += a[k] * b[k];
            return sum;
        }

        private static double[] Numbers(double?[] vector) => vector.Select(v => v!.Value).ToArray();

        /// <summary><c>DOT(a, b)</c>: docs/standards/algebra/functions/DOT.md</summary>
        private static Function Dot() => Fn(DotName,
            Arrays(["a", "b"], (args, _) =>
            {
                double?[]? a = VectorOf(args[0]), b = VectorOf(args[1]);
                if (a == null)
                    return NotVector(DotName, "a");
                if (b == null)
                    return NotVector(DotName, "b");
                if (a.Length != b.Length)
                    return OperationError($"DOT: the vectors have different lengths ({a.Length} and {b.Length}).");
                if (HasNull(a) || HasNull(b))
                    return Null();

                return Finite(DotName, DotProduct(Numbers(a), Numbers(b)));
            }));

        /// <summary><c>CROSS(a, b)</c>: docs/standards/algebra/functions/CROSS.md</summary>
        private static Function Cross() => Fn(CrossName,
            Arrays(["a", "b"], (args, _) =>
            {
                double?[]? a = VectorOf(args[0]), b = VectorOf(args[1]);
                if (a?.Length != 3 || b?.Length != 3)
                    return OperationError("CROSS: the arguments must be vectors of length 3.");
                if (HasNull(a) || HasNull(b))
                    return Null();

                double a1 = a[0]!.Value, a2 = a[1]!.Value, a3 = a[2]!.Value;
                double b1 = b[0]!.Value, b2 = b[1]!.Value, b3 = b[2]!.Value;
                double[] result = [a2 * b3 - a3 * b2, a3 * b1 - a1 * b3, a1 * b2 - a2 * b1];

                return AllFinite(result) ? Vector(result) : NotFinite(CrossName);
            }));

        /// <summary>The norm of a vector without <c>null</c> elements: the square root of the sum of the squares.</summary>
        private static double NormOf(double[] vector) => Math.Sqrt(DotProduct(vector, vector));

        /// <summary><c>NORM(vector)</c>: docs/standards/algebra/functions/NORM.md</summary>
        private static Function Norm() => Fn(NormName,
            Arrays(["vector"], (args, _) =>
            {
                if (VectorOf(args[0]) is not double?[] vector)
                    return NotVector(NormName, "vector");
                if (HasNull(vector))
                    return Null();

                return Finite(NormName, NormOf(Numbers(vector)));
            }));

        /// <summary><c>NORMALIZE(vector)</c>: docs/standards/algebra/functions/NORMALIZE.md</summary>
        private static Function Normalize() => Fn(NormalizeName,
            Arrays(["vector"], (args, _) =>
            {
                if (VectorOf(args[0]) is not double?[] vector)
                    return NotVector(NormalizeName, "vector");
                if (HasNull(vector))
                    return Null();

                double[] numbers = Numbers(vector);
                double length = NormOf(numbers);
                if (length == 0)
                    return OperationError("NORMALIZE: the zero vector has no direction.");
                if (!double.IsFinite(length))
                    return NotFinite(NormalizeName);

                return Vector(numbers.Select(v => v / length));
            }));

        // 3. Matrix functions

        private enum ProductShape { Matrix, Column, Row }

        /// <summary><c>MATMUL(a, b)</c>: docs/standards/algebra/functions/MATMUL.md</summary>
        private static Function Matmul() => Fn(MatmulName,
            Arrays(["a", "b"], (args, _) =>
            {
                double?[][]? aMatrix = MatrixOf(args[0]), bMatrix = MatrixOf(args[1]);

                // 1. The sizes; a vector is used as a row (a) or as a column (b)
                double?[][] a, b;
                ProductShape shape;

                if (aMatrix != null && bMatrix != null)
                {
                    (a, b, shape) = (aMatrix, bMatrix, ProductShape.Matrix);
                }
                else if (aMatrix != null)
                {
                    if (VectorOf(args[1]) is not double?[] vector)
                        return OperationError("MATMUL: b is neither a vector nor a matrix.");
                    (a, b, shape) = (aMatrix, vector.Select(v => new[] { v }).ToArray(), ProductShape.Column);
                }
                else if (bMatrix != null)
                {
                    if (VectorOf(args[0]) is not double?[] vector)
                        return OperationError("MATMUL: a is neither a vector nor a matrix.");
                    (a, b, shape) = ([vector], bMatrix, ProductShape.Row);
                }
                else
                {
                    return OperationError("MATMUL: the product of two vectors is DOT; the arguments must include a matrix.");
                }

                if (a[0].Length != b.Length)
                    return OperationError($"MATMUL: the sizes do not fit ({a[0].Length} columns of a and {b.Length} rows of b).");

                // 2. Missing values
                if (HasNull(a) || HasNull(b))
                    return Null();

                // 3. The products
                double[][] x = AlgebraShape.Numbers(a), y = AlgebraShape.Numbers(b);
                int columns = y[0].Length;
                var product = new double[x.Length][];

                for (int i = 0; i < x.Length; i++)
                {
                    double[] row = x[i];
                    product[i] = new double[columns];

                    for (int j = 0; j < columns; j++)
                    {
                        double sum = 0;
                        for (int k = 0; k < row.Length; k++)
                            sum += row[k] * y[k][j];
                        product[i][j] = sum;
                    }
                }

                // 4.
                if (!product.All(AllFinite))
                    return NotFinite(MatmulName);

                return shape switch
                {
                    ProductShape.Column => Vector(product.Select(row => row[0])),
                    ProductShape.Row => Vector(product[0]),
                    _ => Matrix(product),
                };
            }));

        /// <summary><c>TRANSPOSE(matrix)</c>: docs/standards/algebra/functions/TRANSPOSE.md</summary>
        private static Function Transpose() => Fn(TransposeName,
            Arrays(["matrix"], (args, _) =>
            {
                if (MatrixOf(args[0]) is not double?[][] matrix)
                    return NotMatrix(TransposeName, "matrix");

                return Matrix(Enumerable.Range(0, matrix[0].Length).Select(j => matrix.Select(row => row[j])));
            }));

        /// <summary><c>TRACE(matrix)</c>: docs/standards/algebra/functions/TRACE.md</summary>
        private static Function Trace() => Fn(TraceName,
            Arrays(["matrix"], (args, _) =>
            {
                if (SquareMatrixOf(args[0]) is not double?[][] matrix)
                    return NotSquare(TraceName, "matrix");
                if (HasNull(matrix))
                    return Null();

                double sum = 0;
                for (int i = 0; i < matrix.Length; i++)
                    sum += matrix[i][i]!.Value;

                return Finite(TraceName, sum);
            }));

        /// <summary><c>DET(matrix)</c>: docs/standards/algebra/functions/DET.md</summary>
        private static Function Det() => Fn(DetName,
            Arrays(["matrix"], (args, _) =>
            {
                if (SquareMatrixOf(args[0]) is not double?[][] matrix)
                    return NotSquare(DetName, "matrix");
                if (HasNull(matrix))
                    return Null();

                double[][] a = AlgebraShape.Numbers(matrix);
                (bool singular, int swaps) = Elimination.Eliminate(a);
                if (singular)
                    return Number(0);

                double product = swaps % 2 == 0 ? 1 : -1;
                for (int i = 0; i < a.Length; i++)
                    product *= a[i][i];

                return Finite(DetName, product);
            }));

        /// <summary>
        /// The solution of <c>a * x = b</c> (<paramref name="b"/> with as many rows as <paramref name="a"/>), or the
        /// <c>OPERATION_ERROR</c> of a singular matrix or of a result that is not finite.
        /// </summary>
        private static double[][]? SolveMatrix(string name, double[][] a, double[][] b, out IValue? error)
        {
            error = null;

            if (Elimination.Eliminate(a, b).Singular)
            {
                error = OperationError($"{name}: the matrix is singular (the system has no solution or infinitely many).");
                return null;
            }

            double[][] x = Elimination.BackSubstitute(a, b);
            if (x.All(AllFinite))
                return x;

            error = NotFinite(name);
            return null;
        }

        /// <summary><c>INVERSE(matrix)</c>: docs/standards/algebra/functions/INVERSE.md</summary>
        private static Function Inverse() => Fn(InverseName,
            Arrays(["matrix"], (args, _) =>
            {
                if (SquareMatrixOf(args[0]) is not double?[][] matrix)
                    return NotSquare(InverseName, "matrix");
                if (HasNull(matrix))
                    return Null();

                double[][]? x = SolveMatrix(InverseName, AlgebraShape.Numbers(matrix), IdentityMatrix(matrix.Length), out IValue? error);
                return x == null ? error! : Matrix(x);
            }));

        /// <summary><c>SOLVE(a, b)</c>: docs/standards/algebra/functions/SOLVE.md</summary>
        private static Function Solve() => Fn(SolveName,
            Arrays(["a", "b"], (args, _) =>
            {
                // 1.
                if (SquareMatrixOf(args[0]) is not double?[][] a)
                    return NotSquare(SolveName, "a");

                // 2. A vector is one right-hand side
                double?[]? vector = VectorOf(args[1]);
                double?[][]? b = vector != null ? vector.Select(v => new[] { v }).ToArray() : MatrixOf(args[1]);

                if (b?.Length != a.Length)
                    return OperationError($"SOLVE: b must be a vector of length {a.Length} or a matrix of {a.Length} rows.");

                // 3.
                if (HasNull(a) || HasNull(b))
                    return Null();

                // 4. and 5.
                double[][]? x = SolveMatrix(SolveName, AlgebraShape.Numbers(a), AlgebraShape.Numbers(b), out IValue? error);
                if (x == null)
                    return error!;

                return vector != null ? Vector(x.Select(row => row[0])) : Matrix(x);
            }));
    }
}
