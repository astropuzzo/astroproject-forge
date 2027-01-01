using System.Buffers.Binary;
using System.Globalization;
using System.Text;

/// <summary>Small FITS and XISF files written by hand, so the readers are tested against the formats and not against our own writer.</summary>
internal static class TestImages
{
    public static void Fits(string path, int width, int height, Func<int, int, double> pixel, IEnumerable<(string Key, object Value)> headers, int bitpix = 16, int planes = 1)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var text = new StringBuilder();
        void Card(string key, string value) => text.Append($"{key,-8}= {value,20}".PadRight(80));
        Card("SIMPLE", "T"); Card("BITPIX", bitpix.ToString(CultureInfo.InvariantCulture)); Card("NAXIS", planes > 1 ? "3" : "2");
        Card("NAXIS1", width.ToString(CultureInfo.InvariantCulture)); Card("NAXIS2", height.ToString(CultureInfo.InvariantCulture));
        if (planes > 1) Card("NAXIS3", planes.ToString(CultureInfo.InvariantCulture));
        if (bitpix == 16) { Card("BZERO", "32768"); Card("BSCALE", "1"); }
        foreach (var (key, value) in headers) Card(key, value is string word ? $"'{word.PadRight(8)}'" : Convert.ToString(value, CultureInfo.InvariantCulture)!);
        text.Append("END".PadRight(80));
        using var stream = File.Create(path);
        stream.Write(Encoding.ASCII.GetBytes(text.ToString().PadRight((text.Length + 2879) / 2880 * 2880)));
        var size = Math.Abs(bitpix) / 8;
        var data = new byte[(width * height * planes * size + 2879) / 2880 * 2880];
        for (var index = 0; index < width * height * planes; index++)
        {
            var value = pixel(index % width, index / width % height);
            if (bitpix == 16) BinaryPrimitives.WriteInt16BigEndian(data.AsSpan(index * 2), (short)(Math.Clamp(Math.Round(value), 0, 65535) - 32768));
            else BinaryPrimitives.WriteSingleBigEndian(data.AsSpan(index * 4), (float)value);
        }
        stream.Write(data);
    }

    /// <param name="pack">Turns the raw little-endian samples into the stored block and gives the value of the compression attribute.</param>
    public static void Xisf(string path, int width, int height, int channels, string format, byte[] samples, IEnumerable<(string Key, string Value)> keywords,
        IEnumerable<string>? properties = null, Func<byte[], (byte[] Block, string Compression)>? pack = null)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var (block, compression) = pack is null ? (samples, "") : pack(samples);
        const int position = 8192;
        var xml = new StringBuilder("<?xml version=\"1.0\" encoding=\"UTF-8\"?><xisf version=\"1.0\" xmlns=\"http://www.pixinsight.com/xisf\">");
        xml.Append($"<Image geometry=\"{width}:{height}:{channels}\" sampleFormat=\"{format}\" bounds=\"0:1\" colorSpace=\"{(channels == 3 ? "RGB" : "Gray")}\" location=\"attachment:{position}:{block.Length}\"{(compression.Length > 0 ? $" compression=\"{compression}\"" : "")}>");
        foreach (var (key, value) in keywords) xml.Append($"<FITSKeyword name=\"{key}\" value=\"{value}\" comment=\"\"/>");
        foreach (var id in properties ?? []) xml.Append($"<Property id=\"{id}\" type=\"String\">x</Property>");
        xml.Append("</Image></xisf>");
        var header = Encoding.UTF8.GetBytes(xml.ToString());
        var file = new byte[position + block.Length];
        "XISF0100"u8.CopyTo(file);
        BinaryPrimitives.WriteUInt32LittleEndian(file.AsSpan(8), (uint)header.Length);
        header.CopyTo(file, 16);
        block.CopyTo(file, position);
        File.WriteAllBytes(path, file);
    }
}
