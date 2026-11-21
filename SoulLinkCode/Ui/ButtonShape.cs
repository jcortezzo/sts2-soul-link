using Godot;
using SoulLink.Core.Geometry;

namespace SoulLink.SoulLinkCode.Ui;

/// <summary>
/// The outline of a button's visible art, for flames to rise from. The art's control is usually bigger than what it
/// shows, with see-through margins, so flames drawn around the control float around an invisible box. This reads the
/// art's own pictures instead: where they're opaque, how far every pixel around them is from that, and which way is
/// out, packed into a small texture the flame shader reads.
/// </summary>
internal static class ButtonShape
{
    /// <summary>The farthest distance the texture holds, in pixels, either side of the edge.</summary>
    public const float Range = 128;

    /// <summary>How far apart the distance is read to find which way is out, so a slanted edge's steps don't show.</summary>
    private const int Step = 3;

    /// <summary>The most pixels the outline reads, so an art far bigger than a button can't stall the lobby.</summary>
    private const long MaxPixels = 1_000_000;

    /// <summary>Pictures already read, by texture, as their size and alpha.</summary>
    private static readonly Dictionary<ulong, (int Width, int Height, byte[] Alpha)?> Alphas = [];

    /// <summary>The art's outline, as a texture over the flame node's rectangle.</summary>
    /// <param name="Texture">Distance in red (0.5 at the edge, <see cref="Range"/> pixels to 0 or 1), and the way out in green and blue.</param>
    /// <param name="Area">The flame node's rectangle, in the button's coordinates.</param>
    /// <param name="Bounds">The opaque part of the art, in the button's coordinates.</param>
    public sealed record Outline(ImageTexture Texture, Rect2 Area, Rect2 Bounds);

    /// <summary>
    /// Reads the outline of the button's art, with room around it for flames: <paramref name="side"/> pixels left and
    /// right, <paramref name="top"/> above and <paramref name="bottom"/> below. Null if the art isn't pictures this can
    /// read, in which case flames fall back to the art's rectangle.
    /// </summary>
    public static Outline? Read(Control button, IReadOnlyCollection<Node> skip, float side, float top, float bottom)
    {
        var sources = Sources(button, skip).ToList();
        if (sources.Count == 0)
        {
            return null;
        }

        if (sources.Any(source => source.Width * source.Height > source.Alpha.Length))
        {
            return null;
        }

        var toButton = button.GetGlobalTransform().AffineInverse();
        var reach = sources.Select(source => toButton * source.Rect.GetGlobalRect()).Aggregate((a, b) => a.Merge(b));
        if (Bounds(button, sources, reach) is not { } bounds)
        {
            return null;
        }

        var area = new Rect2(
            Mathf.Floor(bounds.Position.X - side),
            Mathf.Floor(bounds.Position.Y - top),
            Mathf.Ceil(bounds.Size.X + side * 2),
            Mathf.Ceil(bounds.Size.Y + top + bottom));
        var width = (int)area.Size.X;
        var height = (int)area.Size.Y;
        if (width <= 0 || height <= 0 || (long)width * height > MaxPixels)
        {
            return null;
        }

        var inside = new bool[width * height];
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                inside[(y * width) + x] = IsOpaque(button, sources, area.Position + new Vector2(x + 0.5f, y + 0.5f));
            }
        }

        var distance = DistanceField.Signed(inside, width, height);
        var bytes = new byte[width * height * 3];
        for (var y = 0; y < height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var i = (y * width) + x;
                var gx = distance[(y * width) + Math.Min(width - 1, x + Step)] - distance[(y * width) + Math.Max(0, x - Step)];
                var gy = distance[(Math.Min(height - 1, y + Step) * width) + x] - distance[(Math.Max(0, y - Step) * width) + x];
                var length = MathF.Sqrt((gx * gx) + (gy * gy));
                var (dx, dy) = length > 1e-6f ? (gx / length, gy / length) : (0f, -1f);
                bytes[(i * 3) + 0] = Encode((distance[i] / Range * 0.5f) + 0.5f);
                bytes[(i * 3) + 1] = Encode((dx * 0.5f) + 0.5f);
                bytes[(i * 3) + 2] = Encode((dy * 0.5f) + 0.5f);
            }
        }

        var image = Image.CreateFromData(width, height, false, Image.Format.Rgb8, bytes);
        return new Outline(ImageTexture.CreateFromImage(image), area, bounds);
    }

    private static byte Encode(float value) => (byte)Math.Clamp((int)MathF.Round(value * 255f), 0, 255);

    /// <summary>The nodes under the button and their types, for the log when the outline can't be read.</summary>
    public static string Describe(Control button, IReadOnlyCollection<Node> skip)
    {
        var names = new List<string>();
        var pending = new Stack<Node>(button.GetChildren());
        while (pending.Count > 0 && names.Count < 20)
        {
            var node = pending.Pop();
            if (skip.Contains(node))
            {
                continue;
            }

            names.Add($"{node.Name} ({node.GetClass()})");
            foreach (var child in node.GetChildren())
            {
                pending.Push(child);
            }
        }

        return names.Count == 0 ? "nothing" : string.Join(", ", names);
    }

    /// <summary>A picture in the button's art and where it's drawn.</summary>
    private sealed record Source(TextureRect Rect, Transform2D ToRect, int Width, int Height, byte[] Alpha);

    /// <summary>The button's visible pictures, leaving out the mod's own nodes and the hover outline.</summary>
    private static IEnumerable<Source> Sources(Control button, IReadOnlyCollection<Node> skip)
    {
        var toGlobal = button.GetGlobalTransform();
        var pending = new Stack<Node>(button.GetChildren());
        while (pending.Count > 0)
        {
            var node = pending.Pop();
            if (skip.Contains(node) || node.Name == "Outline" || node is CanvasItem { Visible: false })
            {
                continue;
            }

            foreach (var child in node.GetChildren())
            {
                pending.Push(child);
            }

            if (node is TextureRect { Texture: { } texture } rect && rect.Modulate.A * rect.SelfModulate.A > 0.05f
                && AlphaOf(texture) is { } alpha)
            {
                yield return new Source(rect, rect.GetGlobalTransform().AffineInverse() * toGlobal, alpha.Width, alpha.Height, alpha.Alpha);
            }
        }
    }

    /// <summary>A picture's alpha, read once per texture. Null if it can't be read.</summary>
    private static (int Width, int Height, byte[] Alpha)? AlphaOf(Texture2D texture)
    {
        var id = texture.GetInstanceId();
        if (Alphas.TryGetValue(id, out var known))
        {
            return known;
        }

        (int, int, byte[])? read = null;
        try
        {
            if (PixelsOf(texture) is { } image)
            {
                var data = image.GetData();
                var alpha = new byte[image.GetWidth() * image.GetHeight()];
                for (var i = 0; i < alpha.Length; i++)
                {
                    alpha[i] = data[(i * 4) + 3];
                }

                read = (image.GetWidth(), image.GetHeight(), alpha);
            }
        }
        catch (Exception ex)
        {
            MainFile.Logger.Warn($"Soul Link couldn't read a button picture for its flames: {ex.Message}");
        }

        Alphas[id] = read;
        return read;
    }

    /// <summary>
    /// A texture's pixels as plain RGBA, or null if it has none. The game's button art is a piece of a compressed
    /// sheet, which the engine can't cut out itself, so an atlas texture's piece is cut here: only the compressed blocks
    /// under it are decompressed, not the whole sheet, and the margins its sheet trimmed off are put back.
    /// </summary>
    private static Image? PixelsOf(Texture2D texture)
    {
        if (texture is not AtlasTexture piece)
        {
            return Plain(texture.GetImage()?.Duplicate() as Image);
        }

        if (piece.Atlas is not { } atlas || (atlas is AtlasTexture inner ? PixelsOf(inner) : atlas.GetImage()) is not { } sheet
            || sheet.IsEmpty())
        {
            return null;
        }

        var size = sheet.GetSize();
        var region = piece.Region;
        var left = Math.Max(0, (int)MathF.Round(region.Position.X));
        var top = Math.Max(0, (int)MathF.Round(region.Position.Y));
        var right = Math.Min(size.X, region.Size.X > 0 ? (int)MathF.Round(region.End.X) : size.X);
        var bottom = Math.Min(size.Y, region.Size.Y > 0 ? (int)MathF.Round(region.End.Y) : size.Y);
        if (right <= left || bottom <= top || Cut(sheet, new Rect2I(left, top, right - left, bottom - top)) is not { } part)
        {
            return null;
        }

        var margin = piece.Margin;
        var extra = new Vector2I(Math.Max(0, (int)MathF.Round(margin.Size.X)), Math.Max(0, (int)MathF.Round(margin.Size.Y)));
        if (extra == Vector2I.Zero)
        {
            return part;
        }

        var whole = Image.CreateEmpty(part.GetWidth() + extra.X, part.GetHeight() + extra.Y, false, Image.Format.Rgba8);
        whole.BlitRect(part, new Rect2I(Vector2I.Zero, part.GetSize()), new Vector2I((int)MathF.Round(margin.Position.X), (int)MathF.Round(margin.Position.Y)));
        return whole;
    }

    /// <summary>A piece of a sheet as plain RGBA. A block-compressed sheet is cut block by block before it's decompressed.</summary>
    private static Image? Cut(Image sheet, Rect2I piece)
    {
        if (!sheet.IsCompressed())
        {
            return Plain(sheet.GetRegion(piece));
        }

        if (BlockBytes(sheet.GetFormat()) is not { } blockBytes)
        {
            return Plain(sheet.Duplicate() as Image)?.GetRegion(piece);
        }

        var cut = BlockCrop.Take(
            sheet.GetData(), sheet.GetWidth(), sheet.GetHeight(), 4, blockBytes, piece.Position.X, piece.Position.Y, piece.Size.X, piece.Size.Y);
        return Plain(Image.CreateFromData(cut.Width, cut.Height, false, sheet.GetFormat(), cut.Data))
            ?.GetRegion(new Rect2I(cut.OffsetX, cut.OffsetY, piece.Size.X, piece.Size.Y));
    }

    /// <summary>The bytes in each 4x4 block of a block-compressed format, or null for a format laid out otherwise.</summary>
    private static int? BlockBytes(Image.Format format) => format switch
    {
        Image.Format.Dxt1 or Image.Format.RgtcR or Image.Format.Etc or Image.Format.Etc2R11 or Image.Format.Etc2R11S
            or Image.Format.Etc2Rgb8 or Image.Format.Etc2Rgb8A1 => 8,
        Image.Format.Dxt3 or Image.Format.Dxt5 or Image.Format.RgtcRg or Image.Format.BptcRgba or Image.Format.BptcRgbf
            or Image.Format.BptcRgbfu or Image.Format.Etc2Rg11 or Image.Format.Etc2Rg11S or Image.Format.Etc2Rgba8
            or Image.Format.Etc2RaAsRg or Image.Format.Dxt5RaAsRg or Image.Format.Astc4X4 or Image.Format.Astc4X4Hdr => 16,
        _ => null,
    };

    /// <summary>
    /// An image as plain RGBA without mipmaps, changed in place, so it must be the caller's own copy. Null if it's empty;
    /// throws if it's compressed in a way the engine can't undo.
    /// </summary>
    private static Image? Plain(Image? image)
    {
        if (image is null || image.IsEmpty())
        {
            return null;
        }

        if (image.HasMipmaps())
        {
            image.ClearMipmaps();
        }

        if (image.IsCompressed())
        {
            image.Decompress();
            if (image.IsCompressed())
            {
                throw new InvalidOperationException($"its {image.GetFormat()} pictures can't be decompressed");
            }
        }

        if (image.GetFormat() != Image.Format.Rgba8)
        {
            image.Convert(Image.Format.Rgba8);
        }

        return image;
    }

    /// <summary>The opaque part of the art within an area of the button, or null if there's none.</summary>
    private static Rect2? Bounds(Control button, List<Source> sources, Rect2 area)
    {
        int left = int.MaxValue, top = int.MaxValue, right = int.MinValue, bottom = int.MinValue;
        var x0 = (int)Mathf.Floor(area.Position.X);
        var y0 = (int)Mathf.Floor(area.Position.Y);
        var x1 = (int)Mathf.Ceil(area.End.X);
        var y1 = (int)Mathf.Ceil(area.End.Y);
        for (var y = y0; y < y1; y++)
        {
            for (var x = x0; x < x1; x++)
            {
                if (IsOpaque(button, sources, new Vector2(x + 0.5f, y + 0.5f)))
                {
                    left = Math.Min(left, x);
                    top = Math.Min(top, y);
                    right = Math.Max(right, x + 1);
                    bottom = Math.Max(bottom, y + 1);
                }
            }
        }

        return right > left && bottom > top ? new Rect2(left, top, right - left, bottom - top) : null;
    }

    /// <summary>Whether any of the art's pictures is solid at a point in the button's coordinates.</summary>
    private static bool IsOpaque(Control button, List<Source> sources, Vector2 point)
    {
        foreach (var source in sources)
        {
            if (TexelOf(source, source.ToRect * point) is { } texel && source.Alpha[texel] > 127)
            {
                return true;
            }
        }

        return false;
    }

    /// <summary>Which pixel of the picture is drawn at a point in its control's coordinates, as the control stretches it.</summary>
    private static int? TexelOf(Source source, Vector2 local)
    {
        var rect = source.Rect;
        var size = rect.Size;
        var picture = new Vector2(source.Width, source.Height);
        if (size.X <= 0 || size.Y <= 0)
        {
            return null;
        }

        Vector2 uv;
        switch (rect.StretchMode)
        {
            case TextureRect.StretchModeEnum.Keep:
                uv = local / picture;
                break;
            case TextureRect.StretchModeEnum.KeepCentered:
                uv = (local - ((size - picture) / 2)) / picture;
                break;
            case TextureRect.StretchModeEnum.KeepAspect:
            case TextureRect.StretchModeEnum.KeepAspectCentered:
            case TextureRect.StretchModeEnum.KeepAspectCovered:
            {
                var scale = rect.StretchMode == TextureRect.StretchModeEnum.KeepAspectCovered
                    ? Math.Max(size.X / picture.X, size.Y / picture.Y)
                    : Math.Min(size.X / picture.X, size.Y / picture.Y);
                var drawn = picture * scale;
                var offset = rect.StretchMode == TextureRect.StretchModeEnum.KeepAspect ? Vector2.Zero : (size - drawn) / 2;
                uv = (local - offset) / drawn;
                break;
            }

            case TextureRect.StretchModeEnum.Tile:
                if (local.X < 0 || local.Y < 0 || local.X >= size.X || local.Y >= size.Y)
                {
                    return null;
                }

                uv = new Vector2(Mathf.PosMod(local.X, picture.X) / picture.X, Mathf.PosMod(local.Y, picture.Y) / picture.Y);
                break;
            default:
                uv = local / size;
                break;
        }

        if (uv.X < 0 || uv.Y < 0 || uv.X >= 1 || uv.Y >= 1)
        {
            return null;
        }

        if (rect.FlipH)
        {
            uv.X = 1 - uv.X;
        }

        if (rect.FlipV)
        {
            uv.Y = 1 - uv.Y;
        }

        var tx = Math.Clamp((int)(uv.X * source.Width), 0, source.Width - 1);
        var ty = Math.Clamp((int)(uv.Y * source.Height), 0, source.Height - 1);
        return (ty * source.Width) + tx;
    }
}
