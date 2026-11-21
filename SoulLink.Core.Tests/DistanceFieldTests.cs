using SoulLink.Core.Geometry;

namespace SoulLink.Core.Tests;

public class DistanceFieldTests
{
    [Fact]
    public void A_single_pixel_gives_straight_line_distances()
    {
        const int Size = 9;
        var inside = new bool[Size * Size];
        inside[(4 * Size) + 4] = true;

        var field = DistanceField.Signed(inside, Size, Size);

        for (var y = 0; y < Size; y++)
        {
            for (var x = 0; x < Size; x++)
            {
                var expected = x == 4 && y == 4 ? -0.5f : MathF.Sqrt(((x - 4) * (x - 4)) + ((y - 4) * (y - 4))) - 0.5f;
                Near(expected, field[(y * Size) + x]);
            }
        }
    }

    [Fact]
    public void Inside_is_negative_and_outside_positive_around_a_block()
    {
        const int Width = 12, Height = 8;
        var inside = new bool[Width * Height];
        for (var y = 2; y < 6; y++)
        {
            for (var x = 3; x < 9; x++)
            {
                inside[(y * Width) + x] = true;
            }
        }

        var field = DistanceField.Signed(inside, Width, Height);

        Near(1.5f, field[(0 * Width) + 5]);   // two rows above the block's top
        Near(0.5f, field[(1 * Width) + 5]);   // just above it
        Near(-0.5f, field[(2 * Width) + 5]);  // its top row
        Near(-1.5f, field[(3 * Width) + 5]);  // one row in
        Near(MathF.Sqrt(2) - 0.5f, field[(1 * Width) + 2]); // diagonally off its corner
    }

    [Fact]
    public void Matches_brute_force_on_random_shapes()
    {
        var random = new Random(1234);
        for (var round = 0; round < 20; round++)
        {
            var width = random.Next(1, 24);
            var height = random.Next(1, 24);
            var inside = new bool[width * height];
            for (var i = 0; i < inside.Length; i++)
            {
                inside[i] = random.NextDouble() < 0.15;
            }

            inside[random.Next(inside.Length)] = true;
            if (inside.All(pixel => pixel))
            {
                inside[0] = false;
            }

            var field = DistanceField.Signed(inside, width, height);

            for (var y = 0; y < height; y++)
            {
                for (var x = 0; x < width; x++)
                {
                    var me = inside[(y * width) + x];
                    var nearest = float.MaxValue;
                    for (var oy = 0; oy < height; oy++)
                    {
                        for (var ox = 0; ox < width; ox++)
                        {
                            if (inside[(oy * width) + ox] != me)
                            {
                                nearest = MathF.Min(nearest, MathF.Sqrt(((ox - x) * (ox - x)) + ((oy - y) * (oy - y))));
                            }
                        }
                    }

                    var expected = me ? -(nearest - 0.5f) : nearest - 0.5f;
                    Near(expected, field[(y * width) + x]);
                }
            }
        }
    }

    [Fact]
    public void An_empty_grid_is_far_outside_everywhere()
    {
        var field = DistanceField.Signed(new bool[16], 4, 4);

        Assert.All(field, distance => Assert.True(distance > 1000));
    }

    [Fact]
    public void A_grid_that_does_not_match_its_size_is_refused()
    {
        Assert.Throws<ArgumentException>(() => DistanceField.Signed(new bool[5], 2, 2));
    }

    private static void Near(float expected, float actual) =>
        Assert.True(MathF.Abs(expected - actual) < 1e-3f, $"Expected {expected}, got {actual}.");
}
