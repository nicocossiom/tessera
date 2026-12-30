using System.Text;
namespace Tessera.Exchange;

// LZ-String wire format. Codes are little-endian inside a stream of big-endian sextets.
internal static class ClipboardCompression
{
    const string Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/";
    static readonly sbyte[] AlphabetMap = BuildAlphabetMap();
    static sbyte[] BuildAlphabetMap()
    {
        var map = new sbyte[128];
        Array.Fill(map, (sbyte)-1);
        for (int i = 0; i < Alphabet.Length; i++) map[Alphabet[i]] = (sbyte)i;
        return map;
    }
    public static string Pack(string input)
    {
        var result = new StringBuilder();
        int buffer = 0, used = 0, width = 2, next = 3, count = 2;
        void Write(int number, int bits)
        {
            for (int i = 0; i < bits; i++)
            {
                buffer = (buffer << 1) | ((number >> i) & 1);
                if (++used == 6) { result.Append(Alphabet[buffer]); buffer = used = 0; }
            }
        }
        void Advance() { if (++count == 1 << width) width++; }
        var codes = new Dictionary<(int, char), int>();
        var fresh = new Dictionary<int, char>();
        void Emit(int code)
        {
            if (fresh.Remove(code, out var c))
            {
                Write(c < 256 ? 0 : 1, width);
                Write(c, c < 256 ? 8 : 16);
                Advance();
            }
            else Write(code, width);
            Advance();
        }
        int prefix = 0;
        foreach (var c in input)
        {
            if (!codes.TryGetValue((0, c), out int literal))
            {
                codes[(0, c)] = literal = next++;
                fresh[literal] = c;
            }
            if (codes.TryGetValue((prefix, c), out int combined)) prefix = combined;
            else { Emit(prefix); codes[(prefix, c)] = next++; prefix = literal; }
        }
        if (prefix != 0) Emit(prefix);
        Write(2, width);
        Write(0, 6 - used);
        return result.Append('=', (4 - result.Length % 4) % 4).ToString();
    }

    public static string Unpack(string input)
    {
        int position = 0, width = 2;
        int Read(int bits)
        {
            int value = 0;
            for (int i = 0; i < bits; i++, position++)
            {
                int idx = position / 6;
                if (idx >= input.Length) throw new InvalidDataException();
                char ch = input[idx];
                int sextet = ch < 128 ? AlphabetMap[ch] : -1;
                if (sextet < 0) throw new InvalidDataException();
                value |= ((sextet >> (5 - position % 6)) & 1) << i;
            }
            return value;
        }
        var output = new StringBuilder();
        var entries = new List<string> { "", "", "" };
        string previous = "";
        while (output.Length < 16_000_000 && entries.Count < 1_000_000)
        {
            int code = Read(width);
            if (code == 2) return output.ToString();
            if (code < 2)
            {
                entries.Add(((char)Read(code == 0 ? 8 : 16)).ToString());
                code = entries.Count - 1;
            }
            if (code > entries.Count) throw new InvalidDataException();
            string current = code == entries.Count ? previous + previous[0] : entries[code];
            output.Append(current);
            if (previous.Length > 0) entries.Add(previous + current[0]);
            previous = current;
            if (entries.Count >= 1 << width) width++;
        }
        throw new InvalidDataException("Clipboard limit");
    }
}
