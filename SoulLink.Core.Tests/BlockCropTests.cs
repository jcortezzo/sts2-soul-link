using SoulLink.Core.Geometry;

namespace SoulLink.Core.Tests;

public class BlockCropTests
{
    /// <summary>A compressed image whose every block is two bytes: its column and its row.</summary>
    private static byte[] Labelled(int across, int down, int extraBytes = 0)
    {
        var data = new byte[(across * down * 2) + extraBytes];
        for (var row = 0; row < down; row++)
        {
            for (var column = 0; column < across; column++)
            {
                data[((row * across) + column) * 2] = (byte)column;
                data[(((row * across) + column) * 2) + 1] = (byte)row;
            }
        }

        return data;
    }

    [Fact]
    public void Copies_the_blocks_under_the_rectangle_row_by_row()
    {
        // 10x9 pixels in 4x4 blocks is 3 blocks across and 3 down. Pixels 5-9 across and 1-7 down sit in columns 1-2
        // and rows 0-1.
        var cut = BlockCrop.Take(Labelled(3, 3), 10, 9, 4, 2, 5, 1, 5, 7);

        Assert.Equal(new byte[] { 1, 0, 2, 0, 1, 1, 2, 1 }, cut.Data);
        Assert.Equal(8, cut.Width);
        Assert.Equal(8, cut.Height);
        Assert.Equal(1, cut.OffsetX);
        Assert.Equal(1, cut.OffsetY);
    }

    [Fact]
    public void A_rectangle_on_block_edges_takes_exactly_its_blocks()
    {
        var cut = BlockCrop.Take(Labelled(4, 4), 16, 16, 4, 2, 4, 8, 4, 4);

        Assert.Equal(new byte[] { 1, 2 }, cut.Data);
        Assert.Equal(4, cut.Width);
        Assert.Equal(4, cut.Height);
        Assert.Equal(0, cut.OffsetX);
        Assert.Equal(0, cut.OffsetY);
    }

    [Fact]
    public void The_whole_image_takes_every_block_and_ignores_smaller_sizes_after_it()
    {
        var data = Labelled(2, 2, extraBytes: 6);

        var cut = BlockCrop.Take(data, 8, 8, 4, 2, 0, 0, 8, 8);

        Assert.Equal(data.Take(8).ToArray(), cut.Data);
    }

    [Theory]
    [InlineData(-1, 0, 4, 4)]
    [InlineData(0, 0, 0, 4)]
    [InlineData(6, 0, 4, 4)]
    [InlineData(0, 6, 4, 4)]
    public void Throws_for_a_rectangle_outside_the_image(int x, int y, int w, int h)
    {
        Assert.Throws<ArgumentException>(() => BlockCrop.Take(Labelled(2, 2), 8, 8, 4, 2, x, y, w, h));
    }

    [Fact]
    public void Throws_when_the_data_is_too_short_for_the_image()
    {
        Assert.Throws<ArgumentException>(() => BlockCrop.Take(new byte[6], 8, 8, 4, 2, 0, 0, 4, 4));
    }
}
