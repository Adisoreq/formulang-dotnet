namespace FormuLang.NET.Extensions.Algebra
{
    /// <summary>
    /// Gaussian elimination with partial pivoting, step by step as specified by docs/standards/algebra/README.md#elimination,
    /// so that the floating-point operations are done in the same order as in every other implementation (no fused
    /// multiply-add).
    /// </summary>
    public static class Elimination
    {
        /// <summary>The relative threshold of a pivot: a smaller one makes the matrix singular.</summary>
        public const double SingularThreshold = 1e-12;

        /// <summary>
        /// Eliminates the square matrix <paramref name="a"/> (made upper triangular) and applies the same row operations
        /// to the right-hand side <paramref name="b"/> (a matrix with as many rows as <paramref name="a"/>), if given. Both
        /// are changed in place.
        /// </summary>
        /// <returns>Whether the matrix is singular (the elimination stopped), and the number of the swaps of rows.</returns>
        public static (bool Singular, int Swaps) Eliminate(double[][] a, double[][]? b = null)
        {
            int n = a.Length;

            // 1. The scale: the greatest absolute value
            double scale = 0;
            foreach (double[] row in a)
            {
                foreach (double element in row)
                    scale = Math.Max(scale, Math.Abs(element));
            }

            if (scale == 0)
                return (true, 0);

            // 2. Every column
            int swaps = 0;

            for (int c = 0; c < n; c++)
            {
                // 2.1 The pivot row: the first one with the greatest absolute value
                int p = c;
                for (int r = c + 1; r < n; r++)
                {
                    if (Math.Abs(a[r][c]) > Math.Abs(a[p][c]))
                        p = r;
                }

                // 2.2
                if (Math.Abs(a[p][c]) <= SingularThreshold * scale)
                    return (true, swaps);

                // 2.3
                if (p != c)
                {
                    (a[p], a[c]) = (a[c], a[p]);
                    if (b != null)
                        (b[p], b[c]) = (b[c], b[p]);
                    swaps++;
                }

                // 2.4
                double[] pivotRow = a[c];
                for (int r = c + 1; r < n; r++)
                {
                    double[] row = a[r];
                    double f = row[c] / pivotRow[c];

                    for (int j = c; j < n; j++)
                        row[j] = row[j] - f * pivotRow[j];

                    if (b != null)
                    {
                        double[] target = b[r];
                        double[] source = b[c];
                        for (int j = 0; j < target.Length; j++)
                            target[j] = target[j] - f * source[j];
                    }
                }
            }

            return (false, swaps);
        }

        /// <summary>3. Back substitution: the solution of the eliminated upper triangular <paramref name="a"/> and right-hand side <paramref name="b"/>.</summary>
        public static double[][] BackSubstitute(double[][] a, double[][] b)
        {
            int n = a.Length;
            int columns = b.Length > 0 ? b[0].Length : 0;
            var x = new double[n][];
            for (int i = 0; i < n; i++)
                x[i] = new double[columns];

            for (int r = n - 1; r >= 0; r--)
            {
                for (int j = 0; j < columns; j++)
                {
                    double s = 0;
                    for (int k = r + 1; k < n; k++)
                        s += a[r][k] * x[k][j];
                    x[r][j] = (b[r][j] - s) / a[r][r];
                }
            }

            return x;
        }
    }
}
