using System.Buffers.Binary;
using System.Globalization;
using AstroForge.Core.Parsing;

namespace AstroForge.Core.Quality;

/// <summary>Pixels ready for a screen: 8-bit BGRA, top row first.</summary>
public sealed record FramePicture(int Width, int Height, byte[] Bgra)
{
    /// <summary>
    /// A FITS frame the way an astrophotographer expects to see it: whole cells averaged down (which also quiets the noise),
    /// Bayer colour, and the automatic screen stretch PixInsight applies, each channel on its own so the sky comes out neutral.
    /// The file is only read.
    /// </summary>
    public static FramePicture Render(string path, string? bayer, int longSide, CancellationToken cancellationToken = default)
    {
        var headers = FitsHeaderReader.Read(path, cancellationToken);
        int Whole(string key) => headers.TryGetValue(key, out var value) && value is not null ? Convert.ToInt32(value, CultureInfo.InvariantCulture) : 0;
        double Real(string key, double otherwise) => headers.TryGetValue(key, out var value) && value is not null ? Convert.ToDouble(value, CultureInfo.InvariantCulture) : otherwise;
        int width = Whole("NAXIS1"), height = Whole("NAXIS2"), depth = Whole("BITPIX");
        if (width < 2 || height < 2 || depth is not (8 or 16 or 32 or -32)) throw new NotSupportedException($"FITS {width}×{height}, BITPIX {depth}");
        double scale = Real("BSCALE", 1), zero = Real("BZERO", 0);
        var size = Math.Abs(depth) / 8;
        var pattern = (bayer ?? "").Trim().ToUpperInvariant() is "RGGB" or "BGGR" or "GRBG" or "GBRG" ? bayer!.Trim().ToUpperInvariant() : null;

        var cell = Math.Max(1, (int)Math.Floor(Math.Max(width, height) / (double)longSide));
        if (pattern is not null && cell % 2 != 0) cell++;
        int columns = width / cell, rows = height / cell;
        var channels = pattern is null ? 1 : 3;
        var planes = Enumerable.Range(0, channels).Select(_ => new float[columns * rows]).ToArray();
        // Which channel each position of the 2×2 cell belongs to.
        var map = pattern?.Select(letter => letter switch { 'R' => 0, 'G' => 1, _ => 2 }).ToArray();
        long data = DataOffset(path);

        Parallel.For(0, rows, new ParallelOptions { CancellationToken = cancellationToken, MaxDegreeOfParallelism = Math.Clamp(Environment.ProcessorCount / 4, 1, 4) },
            () => (File: File.OpenHandle(path), Bytes: new byte[width * size * cell], Sum: new double[3], Count: new int[3]),
            (row, _, local) =>
            {
                var read = 0;
                while (read < local.Bytes.Length && RandomAccess.Read(local.File, local.Bytes.AsSpan(read), data + (long)row * cell * width * size + read) is > 0 and var got) read += got;
                for (var column = 0; column < columns; column++)
                {
                    Array.Clear(local.Sum);
                    Array.Clear(local.Count);
                    for (var y = 0; y < cell; y++)
                    {
                        var at = (y * width + column * cell) * size;
                        for (var x = 0; x < cell; x++, at += size)
                        {
                            var raw = depth switch
                            {
                                8 => local.Bytes[at],
                                16 => BinaryPrimitives.ReadInt16BigEndian(local.Bytes.AsSpan(at)),
                                32 => BinaryPrimitives.ReadInt32BigEndian(local.Bytes.AsSpan(at)),
                                _ => BinaryPrimitives.ReadSingleBigEndian(local.Bytes.AsSpan(at))
                            };
                            var channel = map is null ? 0 : map[(y & 1) * 2 + (x & 1)];
                            local.Sum[channel] += raw;
                            local.Count[channel]++;
                        }
                    }
                    for (var channel = 0; channel < channels; channel++) planes[channel][row * columns + column] = (float)(local.Sum[channel] / Math.Max(1, local.Count[channel]) * scale + zero);
                }
                return local;
            },
            local => local.File.Dispose());

        foreach (var plane in planes) Level(plane, columns, rows);
        var curves = planes.Select(Stretch).ToArray();
        var pixels = new byte[columns * rows * 4];
        // Capture software writes rows top first unless ROWORDER says otherwise.
        var flip = headers.TryGetValue("ROWORDER", out var order) && order?.ToString()?.Trim().Equals("BOTTOM-UP", StringComparison.OrdinalIgnoreCase) == true;
        var tones = planes.Select((plane, index) => Array.ConvertAll(plane, value => (float)curves[index](value))).ToArray();
        var grey = channels == 1 ? tones[0] : new float[columns * rows];
        if (channels == 3)
        {
            for (var index = 0; index < grey.Length; index++)
            {
                // Nothing in the sky is green: what is left over is the filter and the Bayer matrix.
                tones[1][index] = Math.Min(tones[1][index], (tones[0][index] + tones[2][index]) / 2 * 0.35f + tones[1][index] * 0.65f);
                grey[index] = (tones[0][index] + tones[1][index] + tones[2][index]) / 3;
            }
            // Detail stays in the brightness; colour, where one frame is mostly noise, is averaged with its neighbours and then lifted.
            foreach (var tone in tones)
            {
                for (var index = 0; index < tone.Length; index++) tone[index] -= grey[index];
                Soften(tone, columns, rows, 3);
                for (var index = 0; index < tone.Length; index++) tone[index] = grey[index] + tone[index] * 2f;
            }
        }
        for (var row = 0; row < rows; row++)
            for (var column = 0; column < columns; column++)
            {
                var from = (flip ? rows - 1 - row : row) * columns + column;
                var to = (row * columns + column) * 4;
                pixels[to] = Byte(tones[^1][from]);
                pixels[to + 1] = Byte(tones[channels / 2][from]);
                pixels[to + 2] = Byte(tones[0][from]);
                pixels[to + 3] = 255;
            }
        return new(columns, rows, pixels);
    }

    private static byte Byte(float value) => (byte)Math.Clamp(MathF.Round(value), 0, 255);

    /// <summary>Two running averages per axis: close to a Gaussian, at a cost that does not depend on the radius.</summary>
    private static void Soften(float[] plane, int columns, int rows, int radius)
    {
        var line = new float[Math.Max(columns, rows)];
        void Pass(int start, int step, int length)
        {
            float sum = 0;
            for (var index = -radius; index <= radius; index++) sum += plane[start + Math.Clamp(index, 0, length - 1) * step];
            for (var index = 0; index < length; index++)
            {
                line[index] = sum / (2 * radius + 1);
                sum += plane[start + Math.Min(index + radius + 1, length - 1) * step] - plane[start + Math.Max(index - radius, 0) * step];
            }
            for (var index = 0; index < length; index++) plane[start + index * step] = line[index];
        }
        for (var twice = 0; twice < 2; twice++)
        {
            for (var row = 0; row < rows; row++) Pass(row * columns, 1, columns);
            for (var column = 0; column < columns; column++) Pass(column, columns, rows);
        }
    }

    /// <summary>
    /// Takes out vignetting and sky gradient for display: a second-degree surface fitted to the dark side of a 24×16 grid.
    /// So smooth a surface follows the lens and the Moon, not a nebula.
    /// </summary>
    private static void Level(float[] plane, int columns, int rows)
    {
        const int across = 24, down = 16;
        if (columns < across * 4 || rows < down * 4) return;
        var points = new List<(double X, double Y, double Value)>();
        for (var j = 0; j < down; j++)
            for (var i = 0; i < across; i++)
            {
                var cell = new List<float>();
                for (var y = j * rows / down; y < (j + 1) * rows / down; y += 2)
                    for (var x = i * columns / across; x < (i + 1) * columns / across; x += 2)
                        if (float.IsFinite(plane[y * columns + x])) cell.Add(plane[y * columns + x]);
                if (cell.Count == 0) continue;
                cell.Sort();
                points.Add(((i + 0.5) / across * 2 - 1, (j + 0.5) / down * 2 - 1, cell[cell.Count * 3 / 10]));
            }
        double[]? surface = null;
        for (var pass = 0; pass < 4 && points.Count >= 40; pass++)
        {
            surface = Fit(points);
            if (surface is null) return;
            var fitted = surface;
            var residuals = points.Select(point => point.Value - At(fitted, point.X, point.Y)).ToArray();
            var spread = Math.Sqrt(residuals.Average(value => value * value));
            points = points.Where((_, index) => residuals[index] < spread * 0.8 && residuals[index] > -spread * 3).ToList();
        }
        if (surface is null) return;
        var centre = At(surface, 0, 0);
        for (var y = 0; y < rows; y++)
            for (var x = 0; x < columns; x++) plane[y * columns + x] -= (float)(At(surface, (x + 0.5) / columns * 2 - 1, (y + 0.5) / rows * 2 - 1) - centre);
    }

    private static double At(double[] c, double x, double y) => c[0] + c[1] * x + c[2] * y + c[3] * x * x + c[4] * y * y + c[5] * x * y;

    private static double[]? Fit(List<(double X, double Y, double Value)> points)
    {
        var m = new double[6, 7];
        foreach (var (x, y, value) in points)
        {
            double[] basis = [1, x, y, x * x, y * y, x * y];
            for (var i = 0; i < 6; i++) { for (var j = 0; j < 6; j++) m[i, j] += basis[i] * basis[j]; m[i, 6] += basis[i] * value; }
        }
        for (var i = 0; i < 6; i++)
        {
            var best = Enumerable.Range(i, 6 - i).MaxBy(row => Math.Abs(m[row, i]));
            if (Math.Abs(m[best, i]) < 1e-12) return null;
            for (var j = 0; j < 7; j++) (m[i, j], m[best, j]) = (m[best, j], m[i, j]);
            for (var row = 0; row < 6; row++)
            {
                if (row == i) continue;
                var factor = m[row, i] / m[i, i];
                for (var j = i; j < 7; j++) m[row, j] -= factor * m[i, j];
            }
        }
        return Enumerable.Range(0, 6).Select(i => m[i, 6] / m[i, i]).ToArray();
    }

    /// <summary>PixInsight's screen transfer function: clip 2.8 deviations under the sky, then the midtones that bring the sky to a dark grey.</summary>
    private static Func<float, byte> Stretch(float[] plane)
    {
        var step = Math.Max(1, plane.Length / 200_000);
        var sample = Enumerable.Range(0, plane.Length / step).Select(index => plane[index * step]).Where(float.IsFinite).ToArray();
        if (sample.Length == 0) return _ => 0;
        Array.Sort(sample);
        double median = sample[sample.Length / 2];
        var deviations = sample.Select(value => Math.Abs(value - median)).ToArray();
        Array.Sort(deviations);
        var spread = Math.Max(deviations[deviations.Length / 2] * 1.4826, 1e-9);
        var black = median - 1.6 * spread;
        double white = Math.Max(sample[^1], black + spread);
        const double sky = 0.115;
        var level = Math.Clamp((median - black) / (white - black), 1e-9, 0.999);
        var middle = level * (sky - 1) / ((2 * sky - 1) * level - sky);
        return value =>
        {
            var x = Math.Clamp((value - black) / (white - black), 0, 1);
            return (byte)Math.Round(255 * (x <= 0 ? 0 : x >= 1 ? 1 : (middle - 1) * x / ((2 * middle - 1) * x - middle)));
        };
    }

    private static long DataOffset(string path)
    {
        using var file = File.OpenRead(path);
        var block = new byte[2880];
        for (long blocks = 1; blocks < 4096; blocks++)
        {
            file.ReadExactly(block);
            for (var card = 0; card < 2880; card += 80)
                if (block.AsSpan(card, 8).SequenceEqual("END     "u8)) return blocks * 2880;
        }
        throw new InvalidDataException("END card not found.");
    }
}
