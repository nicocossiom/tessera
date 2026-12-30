using System.IO.Compression;
using System.Text;
using System.Text.Json.Nodes;

namespace Tessera.Exchange;

public static partial class DrawingExchange
{
    // Excalidraw payload v2 is base64 of a Latin-1 JSON envelope containing zlib-compressed UTF-8.
    public static Board ReadExcalidrawFile(string data, Func<string,string?>? saveImage = null)
    {
        const string marker = "<!-- payload-start -->";
        int pos = data.IndexOf(marker, StringComparison.Ordinal);
        if (pos >= 0)
        {
            int end = data.IndexOf("<!-- payload-end -->", pos, StringComparison.Ordinal);
            var encoded = Convert.FromBase64String(data[(pos + marker.Length)..end]);
            var envelope = JsonNode.Parse(Encoding.Latin1.GetString(encoded))!;
            if ((string?)envelope["encoding"] != "bstring") throw new InvalidDataException("Excalidraw payload");
            byte[] raw = Encoding.Latin1.GetBytes((string)envelope["encoded"]!);
            if ((bool?)envelope["compressed"] == true)
            {
                using var input = new ZLibStream(new MemoryStream(raw), CompressionMode.Decompress);
                using var output = new MemoryStream();
                var block = new byte[32768];
                int n;
                while ((n = input.Read(block)) > 0)
                {
                    if (output.Length + n > 16_000_000) throw new InvalidDataException("Excalidraw payload");
                    output.Write(block, 0, n);
                }
                raw = output.ToArray();
            }
            data = Encoding.UTF8.GetString(raw);
        }
        return ReadExcalidraw(data, saveImage);
    }
}
