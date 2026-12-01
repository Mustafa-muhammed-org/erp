using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace ERP.Warehouse.Api.Services;

/// <summary>
/// Pure-C# PNG generator for white-label PWA icons (zero native GDI+ dependencies, Linux/Docker safe).
/// </summary>
public static class PngIconGenerator
{
    private static readonly uint[] CrcTable = BuildCrcTable();

    public static byte[] GenerateMonogramPng(int size, string brandColorHex, string? displayName)
    {
        size = size == 512 ? 512 : 192;
        var (r, g, b) = ParseHexColor(brandColorHex);
        var (lr, lg, lb) = Lighten(r, g, b, 0.16);

        // Precompute pixel buffer (RGBA)
        var raw = new byte[size * (1 + size * 4)];
        float half = size / 2f;
        float cornerRadius = size * 0.22f;
        float innerLimit = half - cornerRadius;

        // Simple 5x7 bitmap glyph for first ASCII/Arabic-fallback character or geometric emblem
        var glyph = ResolveGlyph(displayName);
        int cellSize = Math.Max(4, size / 12);
        int glyphW = 5 * cellSize;
        int glyphH = 7 * cellSize;
        int glyphStartX = (size - glyphW) / 2;
        int glyphStartY = (size - glyphH) / 2;

        // Subtle inner badge ring
        float ringOuter = size * 0.36f;
        float ringInner = size * 0.33f;

        for (int y = 0; y < size; y++)
        {
            int rowOffset = y * (1 + size * 4);
            raw[rowOffset] = 0; // PNG filter type 0 (None)

            float dy = Math.Abs(y + 0.5f - half);
            float cy = Math.Max(0f, dy - innerLimit);

            for (int x = 0; x < size; x++)
            {
                float dx = Math.Abs(x + 0.5f - half);
                float cx = Math.Max(0f, dx - innerLimit);
                float cornerDist = MathF.Sqrt(cx * cx + cy * cy);

                byte pr = r, pg = g, pb = b, pa = 255;

                if (cornerDist > cornerRadius + 0.75f)
                {
                    pa = 0;
                }
                else
                {
                    if (cornerDist > cornerRadius - 0.75f)
                    {
                        float alphaFactor = Math.Clamp((cornerRadius + 0.75f - cornerDist) / 1.5f, 0f, 1f);
                        pa = (byte)Math.Round(alphaFactor * 255);
                    }

                    // Subtle top-to-bottom gradient
                    float grad = (float)y / size;
                    pr = (byte)Math.Round(lr * (1f - grad) + r * grad);
                    pg = (byte)Math.Round(lg * (1f - grad) + g * grad);
                    pb = (byte)Math.Round(lb * (1f - grad) + b * grad);

                    // Subtle white ring
                    float distCenter = MathF.Sqrt((x + 0.5f - half) * (x + 0.5f - half) + (y + 0.5f - half) * (y + 0.5f - half));
                    if (distCenter <= ringOuter && distCenter >= ringInner)
                    {
                        pr = (byte)Math.Round(pr * 0.72f + 255 * 0.28f);
                        pg = (byte)Math.Round(pg * 0.72f + 255 * 0.28f);
                        pb = (byte)Math.Round(pb * 0.72f + 255 * 0.28f);
                    }

                    // White glyph
                    if (x >= glyphStartX && x < glyphStartX + glyphW &&
                        y >= glyphStartY && y < glyphStartY + glyphH)
                    {
                        int gx = (x - glyphStartX) / cellSize;
                        int gy = (y - glyphStartY) / cellSize;
                        if (gy >= 0 && gy < 7 && gx >= 0 && gx < 5 && ((glyph[gy] >> (4 - gx)) & 1) == 1)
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
        // PNG signature
        ms.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 });

        // IHDR
        var ihdr = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(0, 4), size);
        BinaryPrimitives.WriteInt32BigEndian(ihdr.AsSpan(4, 4), size);
        ihdr[8] = 8; // bit depth
        ihdr[9] = 6; // RGBA
        ihdr[10] = 0;
        ihdr[11] = 0;
        ihdr[12] = 0;
        WriteChunk(ms, "IHDR", ihdr);

        // IDAT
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

        // IEND
        WriteChunk(ms, "IEND", Array.Empty<byte>());
        return ms.ToArray();
    }

    private static (byte R, byte G, byte B) ParseHexColor(string? hex)
    {
        if (string.IsNullOrWhiteSpace(hex)) return (37, 99, 235);
        var clean = hex.Trim().TrimStart('#');
        if (clean.Length != 6) return (37, 99, 235);
        if (byte.TryParse(clean[0..2], System.Globalization.NumberStyles.HexNumber, null, out var r) &&
            byte.TryParse(clean[2..4], System.Globalization.NumberStyles.HexNumber, null, out var g) &&
            byte.TryParse(clean[4..6], System.Globalization.NumberStyles.HexNumber, null, out var b))
        {
            return (r, g, b);
        }
        return (37, 99, 235);
    }

    private static (byte R, byte G, byte B) Lighten(byte r, byte g, byte b, double amount) => (
        (byte)Math.Min(255, Math.Round(r + (255 - r) * amount)),
        (byte)Math.Min(255, Math.Round(g + (255 - g) * amount)),
        (byte)Math.Min(255, Math.Round(b + (255 - b) * amount))
    );

    private static int[] ResolveGlyph(string? displayName)
    {
        var ch = !string.IsNullOrWhiteSpace(displayName)
            ? char.ToUpperInvariant(displayName.Trim()[0])
            : '*';

        return ch switch
        {
            'A' => new[] { 0b01110, 0b10001, 0b10001, 0b11111, 0b10001, 0b10001, 0b10001 },
            'B' => new[] { 0b11110, 0b10001, 0b10001, 0b11110, 0b10001, 0b10001, 0b11110 },
            'C' => new[] { 0b01110, 0b10001, 0b10000, 0b10000, 0b10000, 0b10001, 0b01110 },
            'D' => new[] { 0b11100, 0b10010, 0b10001, 0b10001, 0b10001, 0b10010, 0b11100 },
            'E' => new[] { 0b11111, 0b10000, 0b10000, 0b11110, 0b10000, 0b10000, 0b11111 },
            'F' => new[] { 0b11111, 0b10000, 0b10000, 0b11110, 0b10000, 0b10000, 0b10000 },
            'G' => new[] { 0b01110, 0b10001, 0b10000, 0b10111, 0b10001, 0b10001, 0b01110 },
            'H' => new[] { 0b10001, 0b10001, 0b10001, 0b11111, 0b10001, 0b10001, 0b10001 },
            'I' => new[] { 0b01110, 0b00100, 0b00100, 0b00100, 0b00100, 0b00100, 0b01110 },
            'J' => new[] { 0b00111, 0b00010, 0b00010, 0b00010, 0b10010, 0b10010, 0b01100 },
            'K' => new[] { 0b10001, 0b10010, 0b10100, 0b11000, 0b10100, 0b10010, 0b10001 },
            'L' => new[] { 0b10000, 0b10000, 0b10000, 0b10000, 0b10000, 0b10000, 0b11111 },
            'M' => new[] { 0b10001, 0b11011, 0b10101, 0b10101, 0b10001, 0b10001, 0b10001 },
            'N' => new[] { 0b10001, 0b11001, 0b10101, 0b10011, 0b10001, 0b10001, 0b10001 },
            'O' => new[] { 0b01110, 0b10001, 0b10001, 0b10001, 0b10001, 0b10001, 0b01110 },
            'P' => new[] { 0b11110, 0b10001, 0b10001, 0b11110, 0b10000, 0b10000, 0b10000 },
            'Q' => new[] { 0b01110, 0b10001, 0b10001, 0b10001, 0b10101, 0b10010, 0b01101 },
            'R' => new[] { 0b11110, 0b10001, 0b10001, 0b11110, 0b10100, 0b10010, 0b10001 },
            'S' => new[] { 0b01111, 0b10000, 0b10000, 0b01110, 0b00001, 0b00001, 0b11110 },
            'T' => new[] { 0b11111, 0b00100, 0b00100, 0b00100, 0b00100, 0b00100, 0b00100 },
            'U' => new[] { 0b10001, 0b10001, 0b10001, 0b10001, 0b10001, 0b10001, 0b01110 },
            'V' => new[] { 0b10001, 0b10001, 0b10001, 0b10001, 0b10001, 0b01010, 0b00100 },
            'W' => new[] { 0b10001, 0b10001, 0b10001, 0b10101, 0b10101, 0b11011, 0b10001 },
            'X' => new[] { 0b10001, 0b10001, 0b01010, 0b00100, 0b01010, 0b10001, 0b10001 },
            'Y' => new[] { 0b10001, 0b10001, 0b01010, 0b00100, 0b00100, 0b00100, 0b00100 },
            'Z' => new[] { 0b11111, 0b00001, 0b00010, 0b00100, 0b01000, 0b10000, 0b11111 },
            // Crown / Star emblem for Arabic or non-ASCII store names
            _ => new[] { 0b00100, 0b01110, 0b11111, 0b01110, 0b11011, 0b10001, 0b00000 }
        };
    }

    private static void WriteChunk(Stream stream, string type, byte[] data)
    {
        Span<byte> lenBytes = stackalloc byte[4];
        BinaryPrimitives.WriteInt32BigEndian(lenBytes, data.Length);
        stream.Write(lenBytes);

        var typeBytes = Encoding.ASCII.GetBytes(type);
        stream.Write(typeBytes);
        if (data.Length > 0) stream.Write(data);

        uint crc = 0xFFFFFFFF;
        crc = UpdateCrc(crc, typeBytes);
        crc = UpdateCrc(crc, data);
        crc ^= 0xFFFFFFFF;

        Span<byte> crcBytes = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(crcBytes, crc);
        stream.Write(crcBytes);
    }

    private static uint UpdateCrc(uint crc, ReadOnlySpan<byte> data)
    {
        foreach (var b in data)
        {
            crc = CrcTable[(crc ^ b) & 0xFF] ^ (crc >> 8);
        }
        return crc;
    }

    private static uint[] BuildCrcTable()
    {
        var table = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            uint c = n;
            for (int k = 0; k < 8; k++)
            {
                c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            }
            table[n] = c;
        }
        return table;
    }
}
