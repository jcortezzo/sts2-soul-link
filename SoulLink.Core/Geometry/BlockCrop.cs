namespace SoulLink.Core.Geometry;

/// <summary>
/// Cuts a rectangle out of block-compressed pixels, as GPU texture formats store them: square blocks of pixels, each a
/// fixed number of bytes, row by row. Only whole blocks can be copied, so the cut covers the rectangle and says where
/// the rectangle starts inside it. Decompressing just the cut is far cheaper than decompressing a whole texture sheet.
/// </summary>
public static class BlockCrop
{
    /// <summary>The blocks covering a rectangle.</summary>
    /// <param name="Data">The blocks' bytes, row by row.</param>
    /// <param name="Width">The cut's width in pixels, a whole number of blocks.</param>
    /// <param name="Height">The cut's height in pixels, a whole number of blocks.</param>
    /// <param name="OffsetX">Where the rectangle starts inside the cut, in pixels from the left.</param>
    /// <param name="OffsetY">Where the rectangle starts inside the cut, in pixels from the top.</param>
    public readonly record struct Cut(byte[] Data, int Width, int Height, int OffsetX, int OffsetY);

    /// <summary>Copies out the blocks covering a rectangle of an image.</summary>
    /// <param name="data">The compressed image, full size first, as any smaller sizes after it are ignored.</param>
    /// <param name="width">The image's width in pixels.</param>
    /// <param name="height">The image's height in pixels.</param>
    /// <param name="block">A block's side in pixels.</param>
    /// <param name="blockBytes">A block's size in bytes.</param>
    /// <param name="x">The rectangle's left, in pixels.</param>
    /// <param name="y">The rectangle's top, in pixels.</param>
    /// <param name="w">The rectangle's width, in pixels.</param>
    /// <param name="h">The rectangle's height, in pixels.</param>
    public static Cut Take(byte[] data, int width, int height, int block, int blockBytes, int x, int y, int w, int h)
    {
        if (block <= 0 || blockBytes <= 0)
        {
            throw new ArgumentException("Blocks need a size.");
        }

        if (x < 0 || y < 0 || w <= 0 || h <= 0 || x + w > width || y + h > height)
        {
            throw new ArgumentException($"The rectangle ({x}, {y}, {w}x{h}) isn't inside the {width}x{height} image.");
        }

        var across = (width + block - 1) / block;
        var down = (height + block - 1) / block;
        if (data.Length < (long)across * down * blockBytes)
        {
            throw new ArgumentException($"A {width}x{height} image needs {across * down * blockBytes} bytes, not {data.Length}.");
        }

        var left = x / block;
        var top = y / block;
        var right = (x + w + block - 1) / block;
        var bottom = (y + h + block - 1) / block;
        var rowBytes = (right - left) * blockBytes;
        var bytes = new byte[rowBytes * (bottom - top)];
        for (var row = top; row < bottom; row++)
        {
            Array.Copy(data, ((row * across) + left) * blockBytes, bytes, (row - top) * rowBytes, rowBytes);
        }

        return new Cut(bytes, (right - left) * block, (bottom - top) * block, x - (left * block), y - (top * block));
    }
}
