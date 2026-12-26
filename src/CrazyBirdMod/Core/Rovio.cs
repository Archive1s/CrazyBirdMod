using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace CrazyBirdMod.Core;

/// <summary>Script and save-file formats used by Angry Birds Star Wars II (Rovio's Fusion engine).</summary>
public static class Rovio
{
    static readonly byte[] ScriptKey = Encoding.ASCII.GetBytes("B0pm3TAlzkN9ghzoe2NizEllPdN0hQni");
    static readonly byte[] SaveKey = Encoding.ASCII.GetBytes("taT3vigDoNlqd44yiPbt21biCpVma6nb");

    static byte[] Crypt(byte[] data, byte[] key, bool encrypt)
    {
        using var aes = Aes.Create();
        aes.Key = key;
        return encrypt ? aes.EncryptCbc(data, new byte[16]) : aes.DecryptCbc(data, new byte[16]);
    }

    public static byte[] EncodeScript(byte[] lua, string name) => Crypt(SevenZip.Store(lua, name), ScriptKey, true);
    public static byte[] EncodeScript(string lua, string name) => EncodeScript(new UTF8Encoding(false).GetBytes(lua), name);
    public static byte[] DecodeScript(byte[] file) => SevenZip.Read(Crypt(file, ScriptKey, false));
    public static byte[] EncodeSave(string lua) => Crypt(new UTF8Encoding(false).GetBytes(lua), SaveKey, true);
    public static string DecodeSave(byte[] file) => Encoding.UTF8.GetString(Crypt(file, SaveKey, false));

    /// <summary>True when the bytes are an already encrypted script rather than plain Lua text.</summary>
    public static bool IsEncodedScript(byte[] file)
    {
        if (file.Length == 0 || file.Length % 16 != 0) return false;
        try { var d = Crypt(file, ScriptKey, false); return d.Length > 32 && d[0] == '7' && d[1] == 'z'; }
        catch (CryptographicException) { return false; }
    }
}

/// <summary>Just enough 7z: write one uncompressed file, read one file stored with Copy or LZMA.</summary>
public static class SevenZip
{
    static readonly uint[] Table = MakeTable();
    static uint[] MakeTable()
    {
        var t = new uint[256];
        for (uint i = 0; i < 256; i++) { uint c = i; for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1; t[i] = c; }
        return t;
    }
    public static uint Crc(ReadOnlySpan<byte> d)
    {
        uint c = 0xFFFFFFFF;
        foreach (var b in d) c = Table[(c ^ b) & 255] ^ (c >> 8);
        return ~c;
    }

    static void Num(List<byte> o, ulong v)
    {
        byte first = 0, mask = 0x80;
        int i;
        for (i = 0; i < 8; i++)
        {
            if (v < 1UL << (7 * (i + 1))) { first |= (byte)(v >> (8 * i)); break; }
            first |= mask; mask >>= 1;
        }
        o.Add(first);
        for (; i > 0; i--) { o.Add((byte)v); v >>= 8; }
    }

    public static byte[] Store(byte[] data, string name)
    {
        var h = new List<byte> { 1, 4, 6, 0, 1, 9 };
        Num(h, (ulong)data.Length);
        h.AddRange(new byte[] { 0, 7, 0x0B, 1, 0, 1, 1, 0, 0x0C });
        Num(h, (ulong)data.Length);
        h.AddRange(new byte[] { 0, 8, 0x0A, 1 });
        h.AddRange(BitConverter.GetBytes(Crc(data)));
        h.AddRange(new byte[] { 0, 0, 5, 1, 0x11 });
        var n = Encoding.Unicode.GetBytes(name + "\0");
        Num(h, (ulong)n.Length + 1);
        h.Add(0); h.AddRange(n);
        h.AddRange(new byte[] { 0x15, 6, 1, 0, 0x20, 0, 0, 0, 0, 0 });
        var head = h.ToArray();
        var start = new byte[20];
        BitConverter.GetBytes((ulong)data.Length).CopyTo(start, 0);
        BitConverter.GetBytes((ulong)head.Length).CopyTo(start, 8);
        BitConverter.GetBytes(Crc(head)).CopyTo(start, 16);
        using var ms = new MemoryStream();
        ms.Write(new byte[] { (byte)'7', (byte)'z', 0xBC, 0xAF, 0x27, 0x1C, 0, 4 });
        ms.Write(BitConverter.GetBytes(Crc(start)));
        ms.Write(start); ms.Write(data); ms.Write(head);
        return ms.ToArray();
    }

    sealed class Rd
    {
        public byte[] D; public int P;
        public byte B() => D[P++];
        public long N()
        {
            byte first = B(), mask = 0x80; ulong v = 0;
            for (int i = 0; i < 8; i++)
            {
                if ((first & mask) == 0) return (long)(v | ((ulong)(first & (mask - 1)) << (8 * i)));
                v |= (ulong)B() << (8 * i); mask >>= 1;
            }
            return (long)v;
        }
    }

    public static byte[] Read(byte[] f)
    {
        if (f.Length < 32 || f[0] != '7' || f[1] != 'z') throw new InvalidDataException("Not a script archive.");
        long off = BitConverter.ToInt64(f, 12), size = BitConverter.ToInt64(f, 20);
        var r = new Rd { D = f, P = checked((int)(32 + off)) };
        byte id = r.B();
        while (id == 0x17) // packed header
        {
            var hd = Unpack(f, r);
            r = new Rd { D = hd }; id = r.B();
        }
        if (id != 1) throw new InvalidDataException("Unknown script archive header.");
        if (r.B() != 4) throw new InvalidDataException("Script archive has no data.");
        return Unpack(f, r);
    }

    static byte[] Unpack(byte[] f, Rd r)
    {
        long pos = 0, pack = 0, unpack = 0; int method = -1; byte[] props = null;
        while (true)
        {
            byte id = r.B();
            if (id == 0) break;
            if (id == 6)
            {
                pos = r.N(); long n = r.N();
                if (n != 1) throw new InvalidDataException("Unexpected script archive layout.");
                while ((id = r.B()) != 0)
                {
                    if (id == 9) pack = r.N();
                    else if (id == 0x0A) Digests(r, 1);
                }
            }
            else if (id == 7)
            {
                while ((id = r.B()) != 0)
                {
                    if (id == 0x0B)
                    {
                        if (r.N() != 1 || r.B() != 0 || r.N() != 1) throw new InvalidDataException("Unexpected script archive layout.");
                        byte flag = r.B(); int len = flag & 15; method = 0;
                        for (int i = 0; i < len; i++) method = method << 8 | r.B();
                        if ((flag & 0x20) != 0) { props = new byte[r.N()]; for (int i = 0; i < props.Length; i++) props[i] = r.B(); }
                    }
                    else if (id == 0x0C) unpack = r.N();
                    else if (id == 0x0A) Digests(r, 1);
                }
            }
            else if (id == 8) { while ((id = r.B()) != 0) { if (id == 0x0A) Digests(r, 1); else if (id == 0x0D) r.N(); } }
            else throw new InvalidDataException("Unexpected script archive section.");
        }
        if (unpack < 0 || unpack > 64 << 20) throw new InvalidDataException("Script archive is too large.");
        var src = new ReadOnlySpan<byte>(f, checked((int)(32 + pos)), checked((int)pack));
        return method switch
        {
            0 => src.ToArray(),
            0x030101 => Lzma.Decode(props, src.ToArray(), (int)unpack),
            _ => throw new InvalidDataException($"Unsupported script compression {method:x}."),
        };
    }
    static void Digests(Rd r, int n) { if (r.B() == 0) throw new InvalidDataException("Unexpected checksum layout."); r.P += 4 * n; }
}

/// <summary>Plain LZMA decoder (public-domain algorithm).</summary>
static class Lzma
{
    sealed class Range
    {
        public byte[] D; public int P; public uint R = 0xFFFFFFFF, C;
        public void Init() { P = 1; for (int i = 0; i < 4; i++) C = C << 8 | D[P++]; }
        void Norm() { if (R < 1 << 24) { R <<= 8; C = C << 8 | (P < D.Length ? D[P++] : (byte)0); } }
        public int Bit(ushort[] p, int i)
        {
            Norm();
            uint b = (R >> 11) * p[i];
            if (C < b) { R = b; p[i] += (ushort)((2048 - p[i]) >> 5); return 0; }
            R -= b; C -= b; p[i] -= (ushort)(p[i] >> 5); return 1;
        }
        public int Direct(int n) { int v = 0; while (n-- > 0) { Norm(); R >>= 1; int b = C >= R ? 1 : 0; if (b == 1) C -= R; v = v << 1 | b; } return v; }
        public int Tree(ushort[] p, int o, int bits) { int m = 1; for (int i = 0; i < bits; i++) m = m << 1 | Bit(p, o + m); return m - (1 << bits); }
        public int Rev(ushort[] p, int o, int bits) { int m = 1, v = 0; for (int i = 0; i < bits; i++) { int b = Bit(p, o + m); m = m << 1 | b; v |= b << i; } return v; }
    }
    static ushort[] Probs(int n) { var a = new ushort[n]; Array.Fill(a, (ushort)1024); return a; }
    sealed class Len
    {
        readonly ushort[] c = Probs(2), lo = Probs(16 << 3), mid = Probs(16 << 3), hi = Probs(256);
        public int Get(Range r, int ps) => r.Bit(c, 0) == 0 ? r.Tree(lo, ps << 3, 3) : r.Bit(c, 1) == 0 ? 8 + r.Tree(mid, ps << 3, 3) : 16 + r.Tree(hi, 0, 8);
    }

    public static byte[] Decode(byte[] props, byte[] src, int size)
    {
        int d = props[0], lc = d % 9; d /= 9; int lp = d % 5, pb = d / 5;
        var o = new byte[size];
        var r = new Range { D = src }; r.Init();
        ushort[] lit = Probs(0x300 << (lc + lp)), match = Probs(12 << 4), rep = Probs(12), rep0 = Probs(12), rep1 = Probs(12), rep2 = Probs(12), rep0l = Probs(12 << 4), slot = Probs(4 << 6), spec = Probs(128), align = Probs(16);
        Len len = new(), rlen = new();
        int st = 0, a = 0, b = 0, c = 0, e = 0, pos = 0;
        while (pos < size)
        {
            int ps = pos & ((1 << pb) - 1);
            if (r.Bit(match, (st << 4) + ps) == 0)
            {
                int prev = pos > 0 ? o[pos - 1] : 0;
                int off = 0x300 * (((pos & ((1 << lp) - 1)) << lc) + (prev >> (8 - lc))), sym = 1;
                if (st >= 7)
                {
                    int mb = o[pos - a - 1];
                    while (sym < 0x100)
                    {
                        int m = mb >> 7 & 1; mb <<= 1;
                        int bit = r.Bit(lit, off + ((1 + m) << 8) + sym);
                        sym = sym << 1 | bit;
                        if (m != bit) break;
                    }
                }
                while (sym < 0x100) sym = sym << 1 | r.Bit(lit, off + sym);
                o[pos++] = (byte)sym;
                st = st < 4 ? 0 : st < 10 ? st - 3 : st - 6;
                continue;
            }
            int n;
            if (r.Bit(rep, st) == 1)
            {
                if (r.Bit(rep0, st) == 0)
                {
                    if (r.Bit(rep0l, (st << 4) + ps) == 0) { st = st < 7 ? 9 : 11; o[pos] = o[pos - a - 1]; pos++; continue; }
                }
                else
                {
                    int t;
                    if (r.Bit(rep1, st) == 0) t = b;
                    else { if (r.Bit(rep2, st) == 0) t = c; else { t = e; e = c; } c = b; }
                    b = a; a = t;
                }
                n = rlen.Get(r, ps); st = st < 7 ? 8 : 11;
            }
            else
            {
                e = c; c = b; b = a;
                n = len.Get(r, ps); st = st < 7 ? 7 : 10;
                int s = r.Tree(slot, Math.Min(n, 3) << 6, 6);
                if (s < 4) a = s;
                else
                {
                    int nb = (s >> 1) - 1; a = (2 | s & 1) << nb;
                    if (s < 14) a += r.Rev(spec, a - s, nb);
                    else { a += r.Direct(nb - 4) << 4; a += r.Rev(align, 0, 4); }
                }
                if (a == -1) break;
            }
            n += 2;
            if (a >= pos) throw new InvalidDataException("Damaged script data.");
            while (n-- > 0 && pos < size) { o[pos] = o[pos - a - 1]; pos++; }
        }
        return o;
    }
}
