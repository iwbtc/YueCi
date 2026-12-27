using System.Security.Cryptography;
using System.Text;

namespace SpikeCut;

// Only decoded numbers and sound-match times are stored. Never cache the user's footage.
static class ScanCache
{
    const int Version = 1101;
    static readonly string Root = Path.Combine(Path.GetTempPath(), "SpikeCut", "scan");
    static void Identity(BinaryWriter w, string path)
    {
        var f = new FileInfo(path);
        w.Write(f.FullName); w.Write(f.Length); w.Write(f.LastWriteTimeUtc.Ticks);
        using var s = f.Open(FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        var sample = new byte[(int)Math.Min(4096, s.Length)];
        foreach (long offset in new[] { 0L, (s.Length - sample.Length) / 2, s.Length - sample.Length })
        {
            s.Position = offset; s.ReadExactly(sample); w.Write(sample);
        }
    }
    public static string? Key(Movie m, string kind, SaveSample? effect = null)
    {
        try
        {
            using var buf = new MemoryStream();
            using var w = new BinaryWriter(buf, Encoding.UTF8, true);
            w.Write(Version); w.Write(kind); Identity(w, m.File);
            if (effect != null)
            {
                w.Write("save-template-v1");
                w.Write(System.Runtime.InteropServices.MemoryMarshal.AsBytes(effect.Shape.AsSpan()));
            }
            return Path.Combine(Root, Convert.ToHexString(SHA256.HashData(buf.ToArray())) + ".scn");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return null; }
    }
    public static T? Load<T>(string? path, Func<BinaryReader, T> read) where T : class
    {
        if (path == null || !File.Exists(path)) return null;
        try
        {
            using var f = File.OpenRead(path);
            if (f.Length > 48 * 1024 * 1024 || f.Length < 36) return null;
            byte[] data = new byte[f.Length - 32], expected = new byte[32];
            f.ReadExactly(data); f.ReadExactly(expected);
            if (!SHA256.HashData(data).AsSpan().SequenceEqual(expected)) return null;
            using var r = new BinaryReader(new MemoryStream(data));
            return r.ReadInt32() == Version ? read(r) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or FormatException or InvalidDataException) { return null; }
    }
    public static void Store(string? path, Action<BinaryWriter> write)
    {
        if (path == null) return;
        string temp = path + "." + Guid.NewGuid().ToString("N");
        try
        {
            Directory.CreateDirectory(Root);
            using var buf = new MemoryStream();
            using var w = new BinaryWriter(buf, Encoding.UTF8, true);
            w.Write(Version); write(w); w.Flush();
            if (buf.Length > 47 * 1024 * 1024) return;
            var data = buf.GetBuffer().AsSpan(0, (int)buf.Length);
            using (var f = File.Open(temp, FileMode.CreateNew, FileAccess.Write))
            {
                f.Write(data); f.Write(SHA256.HashData(data));
            }
            File.Move(temp, path, true);
            long size = 0;
            foreach (var file in new DirectoryInfo(Root).EnumerateFiles("*.scn").OrderByDescending(f => f.LastWriteTimeUtc))
            {
                if (file.Name.Length != 68 || !file.Name[..64].All(Uri.IsHexDigit)) continue;
                size += file.Length;
                if (size > 96 * 1024 * 1024 || file.LastWriteTimeUtc < DateTime.UtcNow.AddDays(-14)) file.Delete();
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        finally { try { File.Delete(temp); } catch { } }
    }
    public static Scan? Frames(string? key, Movie m) => Load(key, r =>
    {
        string label = r.ReadString(); bool stretched = r.ReadBoolean(); int count = r.ReadInt32();
        if (count <= 0 || count > m.Seconds * 31 + 300 || r.BaseStream.Length - r.BaseStream.Position != count * 26L)
            throw new InvalidDataException();
        List<Sample> frames = new(count);
        for (int i = 0; i < count; i++) frames.Add(new(r.ReadInt32(), r.ReadDouble(), r.ReadDouble(), r.ReadByte(), r.ReadBoolean(), r.ReadInt16(), r.ReadInt16()));
        return new Scan(m with {Stretched=stretched}, frames, [], label);
    });
    public static void SaveFrames(string? key, List<Sample> frames, string label, bool stretched=false) => Store(key, w =>
    {
        w.Write(label); w.Write(stretched); w.Write(frames.Count);
        foreach (var q in frames) { w.Write(q.Count); w.Write(q.X); w.Write(q.Y); w.Write(q.DimLevel); w.Write(q.Result); w.Write(q.Item1); w.Write(q.Item2); }
    });
    public static List<(double, double)>? Sounds(string? key) => Load(key, r =>
    {
        int count = r.ReadInt32();
        if (count < 0 || r.BaseStream.Length - r.BaseStream.Position != count * 16L) throw new InvalidDataException();
        List<(double, double)> hits = new(count);
        for (int i = 0; i < count; i++) hits.Add((r.ReadDouble(), r.ReadDouble()));
        return hits;
    });
    public static void SaveSounds(string? key, List<(double, double)> hits) => Store(key, w =>
    {
        w.Write(hits.Count); foreach (var h in hits) { w.Write(h.Item1); w.Write(h.Item2); }
    });
}
