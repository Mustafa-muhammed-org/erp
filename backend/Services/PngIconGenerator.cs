using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace ERP.Warehouse.Api.Services;

/// <summary>
/// Pure-C# PNG generator for white-label PWA icons (zero native GDI+ dependencies, Linux/Docker safe).
/// Renders a clean, solid brand-colored icon with a crisp anti-aliased sans-serif monogram letter.
/// </summary>
public static class PngIconGenerator
{
    private static readonly uint[] CrcTable = BuildCrcTable();

    public static byte[] GenerateMonogramPng(
        int size,
        string brandColorHex,
        string? displayName,
        string? fallbackSlug = null,
        bool opaqueSquare = false)
    {
        size = size == 512 ? 512 : 192;
        var (r, g, b) = ParseHexColor(brandColorHex);

        var raw = new byte[size * (1 + size * 4)];
        float half = size / 2f;
        float cornerRadius = size * 0.225f;
        float innerLimit = half - cornerRadius;

        char ch = ResolveMonogramChar(displayName, fallbackSlug);
        var segments = GetVectorSegments(ch);
        var fallbackGlyph = segments == null ? ResolveGlyph(displayName ?? fallbackSlug) : null;

        // Letter bounding box centered inside the icon (~44% of icon height)
        float boxW = size * 0.36f;
        float boxH = size * 0.42f;
        float boxX = (size - boxW) / 2f;
        float boxY = (size - boxH) / 2f;
        float strokeRadius = size * 0.048f; // Bold sans-serif stroke

        int cellSize = Math.Max(4, size / 12);
        int glyphW = 5 * cellSize;
        int glyphH = 7 * cellSize;
        int glyphStartX = (size - glyphW) / 2;
        int glyphStartY = (size - glyphH) / 2;

        for (int y = 0; y < size; y++)
        {
            int rowOffset = y * (1 + size * 4);
            raw[rowOffset] = 0;

            float py = y + 0.5f;
            float dy = Math.Abs(py - half);
            float cy = Math.Max(0f, dy - innerLimit);

            for (int x = 0; x < size; x++)
            {
                float px = x + 0.5f;
                float dx = Math.Abs(px - half);
                float cx = Math.Max(0f, dx - innerLimit);
                float cornerDist = MathF.Sqrt(cx * cx + cy * cy);

                byte pr = r, pg = g, pb = b, pa = 255;

                if (!opaqueSquare && cornerDist > cornerRadius + 0.75f)
                {
                    pa = 0;
                }
                else
                {
                    if (!opaqueSquare && cornerDist > cornerRadius - 0.75f)
                    {
                        float alphaFactor = Math.Clamp((cornerRadius + 0.75f - cornerDist) / 1.5f, 0f, 1f);
                        pa = (byte)Math.Round(alphaFactor * 255);
                    }

                    if (segments != null)
                    {
                        float minDist = float.MaxValue;
                        foreach (var seg in segments)
                        {
                            float ax = boxX + seg.X1 * boxW;
                            float ay = boxY + seg.Y1 * boxH;
                            float bx = boxX + seg.X2 * boxW;
                            float by = boxY + seg.Y2 * boxH;
                            float d = DistanceToSegment(px, py, ax, ay, bx, by);
                            if (d < minDist) minDist = d;
                        }

                        if (minDist <= strokeRadius + 0.85f)
                        {
                            float fgAlpha = Math.Clamp((strokeRadius + 0.85f - minDist) / 1.7f, 0f, 1f);
                            pr = (byte)Math.Round(r * (1f - fgAlpha) + 255f * fgAlpha);
                            pg = (byte)Math.Round(g * (1f - fgAlpha) + 255f * fgAlpha);
                            pb = (byte)Math.Round(b * (1f - fgAlpha) + 255f * fgAlpha);
                        }
                    }
                    else if (fallbackGlyph != null &&
                             x >= glyphStartX && x < glyphStartX + glyphW &&
                             y >= glyphStartY && y < glyphStartY + glyphH)
                    {
                        int gx = (x - glyphStartX) / cellSize;
                        int gy = (y - glyphStartY) / cellSize;
                        if (gy >= 0 && gy < 7 && gx >= 0 && gx < 5 && ((fallbackGlyph[gy] >> (4 - gx)) & 1) == 1)
                        {
                            pr = 255;
                            pg = 255;
                            pb = 255;
                        }
                    }
                }

                int pxOffset = rowOffset + 1 + x * 4;
                raw[pxOffset] = pr;
                raw[pxOffset + 1] = pg;
                raw[pxOffset + 2] = pb;
                raw[pxOffset + 3] = pa;
            }
        }

        using var ms = new MemoryStream();
        ms.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });

        var ihdr = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(0, 4), size);
        BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(4, 4), size);
        ihdr[8] = 8;
        ihdr[9] = 6;
        ihdr[10] = 0;
        ihdr[11] = 0;
        ihdr[12] = 0;
        WriteChunk(ms, "IHDR", ihdr);

        byte[] compressed;
        using (var compMs = new MemoryStream())
        {
            using (var zlib = new ZLibStream(compMs, CompressionLevel.Fastest, leaveOpen: true))
            {
                zlib.Write(raw, 0, raw.Length);
            }
            compressed = compMs.ToArray();
        }
        WriteChunk(ms, "IDAT", compressed);
        WriteChunk(ms, "IEND", ReadOnlySpan<byte>.Empty);

        return ms.ToArray();
    }

    private readonly record struct Seg(float X1, float Y1, float X2, float Y2);

    private static float DistanceToSegment(float px, float py, float ax, float ay, float bx, float by)
    {
        float abx = bx - ax;
        float aby = by - ay;
        float lenSq = abx * abx + aby * aby;
        if (lenSq <= 1e-6f)
        {
            float dx = px - ax, dy = py - ay;
            return MathF.Sqrt(dx * dx + dy * dy);
        }
        float t = Math.Clamp(((px - ax) * abx + (py - ay) * aby) / lenSq, 0f, 1f);
        float projX = ax + t * abx;
        float projY = ay + t * aby;
        float rx = px - projX;
        float ry = py - projY;
        return MathF.Sqrt(rx * rx + ry * ry);
    }

    private static char ResolveMonogramChar(string? displayName, string? fallbackSlug)
    {
        foreach (var source in new[] { displayName, fallbackSlug })
        {
            if (string.IsNullOrWhiteSpace(source)) continue;
            foreach (var rawCh in source.Trim())
            {
                if (char.IsLetterOrDigit(rawCh) && rawCh < 128)
                {
                    return char.ToUpperInvariant(rawCh);
                }
            }
        }
        return 'S';
    }

    private static Seg[]? GetVectorSegments(char ch) => ch switch
    {
        'A' => new Seg[] { new(0.5f, 0f, 0.05f, 1f), new(0.5f, 0f, 0.95f, 1f), new(0.22f, 0.65f, 0.78f, 0.65f) },
        'B' => new Seg[] { new(0.15f, 0f, 0.15f, 1f), new(0.15f, 0f, 0.72f, 0f), new(0.72f, 0f, 0.88f, 0.18f), new(0.88f, 0.18f, 0.88f, 0.32f), new(0.88f, 0.32f, 0.72f, 0.48f), new(0.15f, 0.48f, 0.76f, 0.48f), new(0.76f, 0.48f, 0.92f, 0.66f), new(0.92f, 0.66f, 0.92f, 0.84f), new(0.92f, 0.84f, 0.74f, 1f), new(0.15f, 1f, 0.74f, 1f) },
        'C' => new Seg[] { new(0.88f, 0.18f, 0.65f, 0f), new(0.65f, 0f, 0.35f, 0f), new(0.35f, 0f, 0.12f, 0.22f), new(0.12f, 0.22f, 0.12f, 0.78f), new(0.12f, 0.78f, 0.35f, 1f), new(0.35f, 1f, 0.65f, 1f), new(0.65f, 1f, 0.88f, 0.82f) },
        'D' => new Seg[] { new(0.15f, 0f, 0.15f, 1f), new(0.15f, 0f, 0.62f, 0f), new(0.62f, 0f, 0.88f, 0.25f), new(0.88f, 0.25f, 0.88f, 0.75f), new(0.88f, 0.75f, 0.62f, 1f), new(0.15f, 1f, 0.62f, 1f) },
        'E' => new Seg[] { new(0.18f, 0f, 0.18f, 1f), new(0.18f, 0f, 0.85f, 0f), new(0.18f, 0.5f, 0.75f, 0.5f), new(0.18f, 1f, 0.85f, 1f) },
        'F' => new Seg[] { new(0.2f, 0f, 0.2f, 1f), new(0.2f, 0f, 0.85f, 0f), new(0.2f, 0.5f, 0.75f, 0.5f) },
        'G' => new Seg[] { new(0.85f, 0.18f, 0.62f, 0f), new(0.62f, 0f, 0.34f, 0f), new(0.34f, 0f, 0.12f, 0.22f), new(0.12f, 0.22f, 0.12f, 0.78f), new(0.12f, 0.78f, 0.34f, 1f), new(0.34f, 1f, 0.68f, 1f), new(0.68f, 1f, 0.88f, 0.8f), new(0.88f, 0.8f, 0.88f, 0.52f), new(0.55f, 0.52f, 0.88f, 0.52f) },
        'H' => new Seg[] { new(0.15f, 0f, 0.15f, 1f), new(0.85f, 0f, 0.85f, 1f), new(0.15f, 0.5f, 0.85f, 0.5f) },
        'I' => new Seg[] { new(0.5f, 0f, 0.5f, 1f), new(0.25f, 0f, 0.75f, 0f), new(0.25f, 1f, 0.75f, 1f) },
        'J' => new Seg[] { new(0.75f, 0f, 0.75f, 0.76f), new(0.75f, 0.76f, 0.56f, 1f), new(0.56f, 1f, 0.32f, 1f), new(0.32f, 1f, 0.15f, 0.8f) },
        'K' => new Seg[] { new(0.18f, 0f, 0.18f, 1f), new(0.85f, 0f, 0.22f, 0.52f), new(0.35f, 0.42f, 0.88f, 1f) },
        'L' => new Seg[] { new(0.2f, 0f, 0.2f, 1f), new(0.2f, 1f, 0.85f, 1f) },
        'M' => new Seg[] { new(0.08f, 1f, 0.08f, 0f), new(0.08f, 0f, 0.5f, 0.62f), new(0.5f, 0.62f, 0.92f, 0f), new(0.92f, 0f, 0.92f, 1f) },
        'N' => new Seg[] { new(0.14f, 1f, 0.14f, 0f), new(0.14f, 0f, 0.86f, 1f), new(0.86f, 1f, 0.86f, 0f) },
        'O' => new Seg[] { new(0.35f, 0f, 0.65f, 0f), new(0.65f, 0f, 0.88f, 0.22f), new(0.88f, 0.22f, 0.88f, 0.78f), new(0.88f, 0.78f, 0.65f, 1f), new(0.65f, 1f, 0.35f, 1f), new(0.35f, 1f, 0.12f, 0.78f), new(0.12f, 0.78f, 0.12f, 0.22f), new(0.12f, 0.22f, 0.35f, 0f) },
        'P' => new Seg[] { new(0.18f, 0f, 0.18f, 1f), new(0.18f, 0f, 0.7f, 0f), new(0.7f, 0f, 0.88f, 0.18f), new(0.88f, 0.18f, 0.88f, 0.36f), new(0.88f, 0.36f, 0.7f, 0.54f), new(0.18f, 0.54f, 0.7f, 0.54f) },
        'R' => new Seg[] { new(0.18f, 0f, 0.18f, 1f), new(0.18f, 0f, 0.7f, 0f), new(0.7f, 0f, 0.88f, 0.18f), new(0.88f, 0.18f, 0.88f, 0.36f), new(0.88f, 0.36f, 0.7f, 0.52f), new(0.18f, 0.52f, 0.7f, 0.52f), new(0.55f, 0.52f, 0.88f, 1f) },
        'S' => new Seg[] { new(0.84f, 0.16f, 0.64f, 0f), new(0.64f, 0f, 0.32f, 0f), new(0.32f, 0f, 0.14f, 0.16f), new(0.14f, 0.16f, 0.14f, 0.34f), new(0.14f, 0.34f, 0.34f, 0.48f), new(0.34f, 0.48f, 0.68f, 0.52f), new(0.68f, 0.52f, 0.88f, 0.66f), new(0.88f, 0.66f, 0.88f, 0.84f), new(0.88f, 0.84f, 0.68f, 1f), new(0.68f, 1f, 0.32f, 1f), new(0.32f, 1f, 0.12f, 0.84f) },
        'T' => new Seg[] { new(0.08f, 0f, 0.92f, 0f), new(0.5f, 0f, 0.5f, 1f) },
        'U' => new Seg[] { new(0.15f, 0f, 0.15f, 0.76f), new(0.15f, 0.76f, 0.35f, 1f), new(0.35f, 1f, 0.65f, 1f), new(0.65f, 1f, 0.85f, 0.76f), new(0.85f, 0.76f, 0.85f, 0f) },
        'V' => new Seg[] { new(0.1f, 0f, 0.5f, 1f), new(0.5f, 1f, 0.9f, 0f) },
        'W' => new Seg[] { new(0.05f, 0f, 0.28f, 1f), new(0.28f, 1f, 0.5f, 0.36f), new(0.5f, 0.36f, 0.72f, 1f), new(0.72f, 1f, 0.95f, 0f) },
        'X' => new Seg[] { new(0.12f, 0f, 0.88f, 1f), new(0.88f, 0f, 0.12f, 1f) },
        'Y' => new Seg[] { new(0.12f, 0f, 0.5f, 0.52f), new(0.88f, 0f, 0.5f, 0.52f), new(0.5f, 0.52f, 0.5f, 1f) },
        'Z' => new Seg[] { new(0.12f, 0f, 0.88f, 0f), new(0.88f, 0f, 0.12f, 1f), new(0.12f, 1f, 0.88f, 1f) },
        _ => null
    };

    private static (byte R, byte G, byte B) ParseHexColor(string? hex)
    {
        if (!string.IsNullOrWhiteSpace(hex))
        {
            var clean = hex.Trim().TrimStart('#');
            if (clean.Length == 6 &&
                byte.TryParse(clean[..2], System.Globalization.NumberStyles.HexNumber, null, out var r) &&
                byte.TryParse(clean[2..4], System.Globalization.NumberStyles.HexNumber, null, out var g) &&
                byte.TryParse(clean[4..6], System.Globalization.NumberStyles.HexNumber, null, out var b))
            {
                return (r, g, b);
            }
        }
        return (0, 184, 255); // Clean sky-blue default (#00B8FF)
    }

    private static byte[] ResolveGlyph(string? displayName)
    {
        return new byte[] { 0b01110, 0b10001, 0b10000, 0b01110, 0b00001, 0b10001, 0b01110 };
    }

    private static void WriteChunk(Stream stream, string type, ReadOnlySpan<byte> data)
    {
        Span<byte> lenBytes = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(lenBytes, data.Length);
        stream.Write(lenBytes);

        var typeBytes = Encoding.ASCII.GetBytes(type);
        stream.Write(typeBytes);
        stream.Write(data);

        uint crc = 0xFFFFFFFF;
        crc = UpdateCrc(crc, typeBytes);
        crc = UpdateCrc(crc, data);
        crc ^= 0xFFFFFFFF;

        Span<byte> crcBytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(crcBytes, crc);
        stream.Write(crcBytes);
    }

    private static uint[] BuildCrcTable()
    {
        var table = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            uint c = n;
            for (int k = 0; k < 8; k++)
                c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            table[n] = c;
        }
        return table;
    }

    private static uint UpdateCrc(uint crc, ReadOnlySpan<byte> buf)
    {
        foreach (var b in buf)
            crc = CrcTable[(crc ^ b) & 0xFF] ^ (crc >> 8);
        return crc;
    }
}
