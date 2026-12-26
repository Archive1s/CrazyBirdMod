using System.IO;
using System.Runtime.InteropServices;

namespace CrazyBirdMod.Core;

/// <summary>Turns any sound file Windows can play into the .mp3 files the game uses, with the converter built into Windows.</summary>
public static unsafe class Audio
{
    [DllImport("mfplat.dll")] static extern int MFStartup(uint version, uint flags);
    [DllImport("mfplat.dll")] static extern int MFShutdown();
    [DllImport("mfplat.dll")] static extern int MFCreateMediaType(out nint type);
    [DllImport("mfreadwrite.dll", CharSet = CharSet.Unicode)] static extern int MFCreateSourceReaderFromURL(string url, nint attributes, out nint reader);
    [DllImport("mfreadwrite.dll", CharSet = CharSet.Unicode)] static extern int MFCreateSinkWriterFromURL(string url, nint stream, nint attributes, out nint writer);
    [DllImport("mf.dll")] static extern int MFTranscodeGetAudioOutputAvailableTypes(in Guid subtype, uint flags, nint config, out nint types);

    static readonly Guid Major = new("48eba18e-f8c9-4687-bf11-0a74c9f96a8f"), Subtype = new("f7e34c9a-42e8-4714-b74b-cb29d72c35e5"), Sound = new("73647561-0000-0010-8000-00AA00389B71"), Pcm = new("00000001-0000-0010-8000-00AA00389B71"),
        Mp3 = new("00000055-0000-0010-8000-00AA00389B71"), Channels = new("37e48bf5-645e-4c5b-89de-ada9e29b696a"), Rate = new("5faeeae7-0290-4c31-9e8a-c534f68d9dba"), BytesPerSecond = new("1aab75c8-cfef-451c-ab95-ac034b8e1731"), Bits = new("f2deb57f-40fa-4764-aa33-ed4f2d1ff669");
    const uint FirstSound = 0xFFFFFFFD, AllStreams = 0xFFFFFFFE;

    static nint* Table(nint o) => *(nint**)o;
    static void Free(ref nint o) { if (o != 0) { Marshal.Release(o); o = 0; } }
    static void Check(int hr) { if (hr < 0) Marshal.ThrowExceptionForHR(hr); }
    static void Set(nint type, Guid key, Guid value) => Check(((delegate* unmanaged[Stdcall]<nint, Guid*, Guid*, int>)Table(type)[24])(type, &key, &value));
    static void Set(nint type, Guid key, uint value) => Check(((delegate* unmanaged[Stdcall]<nint, Guid*, uint, int>)Table(type)[21])(type, &key, value));
    static uint Get(nint type, Guid key) { uint v = 0; ((delegate* unmanaged[Stdcall]<nint, Guid*, uint*, int>)Table(type)[7])(type, &key, &v); return v; }

    /// <summary>Converts from into an .mp3 at to. A file that already is an .mp3 is copied as it is.</summary>
    public static void ToMp3(string from, string to)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(to));
        if (Path.GetExtension(from).Equals(".mp3", StringComparison.OrdinalIgnoreCase)) { File.Copy(from, to, true); return; }
        var temp = to + ".part.mp3"; File.Delete(temp);
        try { Convert(from, temp); File.Move(temp, to, true); }
        catch (Exception e) when (e is COMException or InvalidOperationException or NotSupportedException or ArgumentException or DllNotFoundException or EntryPointNotFoundException) { throw new ModException($"{Path.GetFileName(from)} can't be converted. Use an .mp3 or .wav file. ({e.Message.Trim()})"); }
        finally { File.Delete(temp); }
    }

    static void Convert(string from, string to)
    {
        nint reader = 0, writer = 0, want = 0, pcm = 0, types = 0, mp3 = 0;
        Check(MFStartup(0x20070, 1));
        try
        {
            Check(MFCreateSourceReaderFromURL(from, 0, out reader));
            var r = Table(reader);
            Check(((delegate* unmanaged[Stdcall]<nint, uint, int, int>)r[4])(reader, AllStreams, 0)); Check(((delegate* unmanaged[Stdcall]<nint, uint, int, int>)r[4])(reader, FirstSound, 1));
            Check(MFCreateMediaType(out want)); Set(want, Major, Sound); Set(want, Subtype, Pcm);
            Check(((delegate* unmanaged[Stdcall]<nint, uint, uint*, nint, int>)r[7])(reader, FirstSound, null, want));
            nint t; Check(((delegate* unmanaged[Stdcall]<nint, uint, nint*, int>)r[6])(reader, FirstSound, &t)); pcm = t;
            uint channels = Math.Min(2, Get(pcm, Channels)), rate = Get(pcm, Rate); if (rate is not (32000 or 48000)) rate = 44100;

            // The converter only accepts the exact formats it lists itself.
            Check(MFTranscodeGetAudioOutputAvailableTypes(Mp3, 0x3F, 0, out types));
            uint n; Check(((delegate* unmanaged[Stdcall]<nint, uint*, int>)Table(types)[3])(types, &n)); long best = long.MaxValue;
            for (uint i = 0; i < n; i++)
            {
                nint one; Check(((delegate* unmanaged[Stdcall]<nint, uint, nint*, int>)Table(types)[4])(types, i, &one));
                long miss = Math.Abs((long)Get(one, BytesPerSecond) - 12000 * channels);
                if (Get(one, Channels) == channels && Get(one, Rate) == rate && miss < best) { Free(ref mp3); mp3 = one; best = miss; } else Marshal.Release(one);
            }
            if (mp3 == 0) throw new InvalidOperationException("Windows has no .mp3 converter for this format.");

            Check(MFCreateSinkWriterFromURL(to, 0, 0, out writer)); var w = Table(writer);
            uint stream; Check(((delegate* unmanaged[Stdcall]<nint, nint, uint*, int>)w[3])(writer, mp3, &stream));
            Check(((delegate* unmanaged[Stdcall]<nint, uint, nint, nint, int>)w[4])(writer, stream, pcm, 0)); Check(((delegate* unmanaged[Stdcall]<nint, int>)w[5])(writer));
            while (true)
            {
                uint index, flags; long time; nint sample = 0;
                Check(((delegate* unmanaged[Stdcall]<nint, uint, uint, uint*, uint*, long*, nint*, int>)r[9])(reader, FirstSound, 0, &index, &flags, &time, &sample));
                if (sample != 0) { int hr = ((delegate* unmanaged[Stdcall]<nint, uint, nint, int>)w[6])(writer, stream, sample); Marshal.Release(sample); Check(hr); }
                if ((flags & 2) != 0) break;
            }
            Check(((delegate* unmanaged[Stdcall]<nint, int>)w[11])(writer));
        }
        finally { Free(ref writer); Free(ref reader); Free(ref want); Free(ref pcm); Free(ref types); Free(ref mp3); MFShutdown(); }
    }
}
