namespace SoulLink.Core.Geometry;

/// <summary>
/// How far each pixel of a grid is from a shape's edge, for effects that follow a shape, like flames rising from a
/// button's art. An exact Euclidean distance transform: one pass down the columns and one along the rows (Felzenszwalb
/// and Huttenlocher, "Distance Transforms of Sampled Functions").
/// </summary>
public static class DistanceField
{
    private const float Far = 1e20f;

    /// <summary>
    /// The signed distance from each pixel's centre to the shape's edge: positive outside, negative inside, about
    /// half a pixel either side of the edge. Pixels are numbered row by row.
    /// </summary>
    /// <param name="inside">Whether each pixel is part of the shape.</param>
    /// <param name="width">The grid's width in pixels.</param>
    /// <param name="height">The grid's height in pixels.</param>
    public static float[] Signed(bool[] inside, int width, int height)
    {
        ArgumentNullException.ThrowIfNull(inside);
        if (width <= 0 || height <= 0 || inside.Length != width * height)
        {
            throw new ArgumentException("The grid's size doesn't match its pixels.", nameof(inside));
        }

        var toInside = Squared(inside, width, height, true);
        var toOutside = Squared(inside, width, height, false);
        var result = new float[inside.Length];
        for (var i = 0; i < inside.Length; i++)
        {
            result[i] = inside[i] ? -(MathF.Sqrt(toOutside[i]) - 0.5f) : MathF.Sqrt(toInside[i]) - 0.5f;
        }

        return result;
    }

    /// <summary>The squared distance from each pixel to the nearest pixel that is (or isn't) inside.</summary>
    private static float[] Squared(bool[] inside, int width, int height, bool target)
    {
        var grid = new float[inside.Length];
        for (var i = 0; i < inside.Length; i++)
        {
            grid[i] = inside[i] == target ? 0 : Far;
        }

        var n = Math.Max(width, height);
        var f = new float[n];
        var d = new float[n];
        var v = new int[n];
        var z = new float[n + 1];
        for (var x = 0; x < width; x++)
        {
            for (var y = 0; y < height; y++)
            {
                f[y] = grid[(y * width) + x];
            }

            Transform(f, height, d, v, z);
            for (var y = 0; y < height; y++)
            {
                grid[(y * width) + x] = d[y];
            }
        }

        for (var y = 0; y < height; y++)
        {
            Array.Copy(grid, y * width, f, 0, width);
            Transform(f, width, d, v, z);
            Array.Copy(d, 0, grid, y * width, width);
        }

        return grid;
    }

    /// <summary>The one-dimensional transform: the lower envelope of parabolas rooted at each sample.</summary>
    private static void Transform(float[] f, int n, float[] d, int[] v, float[] z)
    {
        var k = 0;
        v[0] = 0;
        z[0] = float.NegativeInfinity;
        z[1] = float.PositiveInfinity;
        for (var q = 1; q < n; q++)
        {
            var s = Intersection(f, q, v[k]);
            while (s <= z[k])
            {
                k--;
                s = Intersection(f, q, v[k]);
            }

            k++;
            v[k] = q;
            z[k] = s;
            z[k + 1] = float.PositiveInfinity;
        }

        k = 0;
        for (var q = 0; q < n; q++)
        {
            while (z[k + 1] < q)
            {
                k++;
            }

            var offset = q - v[k];
            d[q] = (offset * offset) + f[v[k]];
        }
    }

    private static float Intersection(float[] f, int q, int p) =>
        ((f[q] + (q * (float)q)) - (f[p] + (p * (float)p))) / ((2f * q) - (2f * p));
}
