using System.IO.Compression;

// Never extract archives. Only read the exact distribution filenames.
sealed class Package : IDisposable
{
    internal const int MaxSize = 512 * 1024 * 1024;
    internal static readonly Dictionary<string, string[]> Files = new()
    {
        ["windows"] = ["YueCi.exe", "ffmpeg.exe", "FFmpeg-LICENSE.txt", "DotNet-LICENSE.txt",
            "DotNet-ThirdPartyNotices.txt", "NOTICES.md", "使用说明.txt", "实时剪辑说明.txt"],
        ["live"] = ["YueCiLive.exe", "ffmpeg.exe", "FFmpeg-LICENSE.txt", "DotNet-LICENSE.txt",
            "DotNet-ThirdPartyNotices.txt", "NOTICES.md", "使用说明.txt"],
        ["android"] = ["YueCi.apk"]
    };
    readonly ZipArchive? zip;
    readonly Dictionary<string, (long size, Func<Stream> open)> sources = new();
    internal readonly string Version;
    internal readonly string Target;

    public static string Apk(string version) => $"YueCi-{version}-Android.apk";

    internal static Package? Find(string input, string target, string version, bool required)
    {
        string file = target switch
        {
            "android" => Apk(version),
            "windows" => $"YueCi-{version}-Windows-x64",
            "live" => $"YueCi-Live-{version}-Windows-x64",
            _ => throw new ArgumentException(nameof(target))
        };
        string path = Path.Combine(input, file);
        bool exists = target == "android" ? File.Exists(path) : File.Exists(path + ".zip") || Directory.Exists(path);
        if (exists) return new Package(path, target, version, required);
        if (required) throw new FileNotFoundException($"找不到 {file}");
        return null;
    }

    Package(string path, string target, string version, bool required)
    {
        Version = version;
        Target = target;
        var names = Files[target];
        try
        {
            if (target != "android" && File.Exists(path + ".zip"))
            {
                zip = ZipFile.OpenRead(path + ".zip");
                string? folder = null;
                foreach (var entry in zip.Entries)
                {
                    string[] parts = entry.FullName.Replace('\\','/').Split('/');
                    string file = parts[^1];
                    if (!names.Contains(file, StringComparer.Ordinal)) continue;
                    string parent = parts.Length == 1 ? "" : parts[0];
                    if (parts.Length > 2 || parent is "." or ".." || folder != null && parent != folder ||
                        !sources.TryAdd(file, (entry.Length, entry.Open)))
                        throw new InvalidDataException($"ZIP 内存在多个根目录或重复文件 {file}");
                    folder = parent;
                }
            }
            else
            {
                foreach (string file in names)
                {
                    var item = new FileInfo(target == "android" ? path : Path.Combine(path, file));
                    if (!item.Exists) continue;
                    if (item.Attributes.HasFlag(FileAttributes.ReparsePoint))
                        throw new InvalidDataException($"请提供实体文件 {file}");
                    sources.Add(file, (item.Length, item.OpenRead));
                }
            }
            foreach (string file in names)
            {
                if (!sources.TryGetValue(file, out var source))
                {
                    if (required || file == names[0]) throw new InvalidDataException($"{path} 缺少 {file}");
                    continue;
                }
                if (source.size is <= 0 or > MaxSize) throw new InvalidDataException($"{file} 文件大小超出允许范围");
            }
        }
        catch { Dispose(); throw; }
    }

    internal byte[]? Read(string file, byte[]? current = null)
    {
        if (!sources.TryGetValue(file, out var source)) return null;
        using var stream = source.open();
        // A typical history contains many identical 160 MiB FFmpeg binaries.
        // Compare in chunks and only allocate an old image on first difference.
        if (current?.Length == source.size)
        {
            byte[] block = new byte[Math.Min(65536,current.Length)];
            for (int pos = 0; pos < current.Length; pos += block.Length)
            {
                int count = Math.Min(block.Length, current.Length - pos);
                stream.ReadExactly(block, 0, count);
                if (block.AsSpan(0,count).SequenceEqual(current.AsSpan(pos,count))) continue;
                var previous = GC.AllocateUninitializedArray<byte>(current.Length);
                current.AsSpan(0,pos).CopyTo(previous);
                block.AsSpan(0,count).CopyTo(previous.AsSpan(pos));
                stream.ReadExactly(previous.AsSpan(pos + count));
                if (stream.ReadByte() != -1) throw new InvalidDataException($"{file} 大小不一致");
                return previous;
            }
            if (stream.ReadByte() != -1) throw new InvalidDataException($"{file} 大小不一致");
            return current;
        }
        byte[] data = GC.AllocateUninitializedArray<byte>((int)source.size);
        stream.ReadExactly(data);
        if (stream.ReadByte() != -1) throw new InvalidDataException($"{file} 大小不一致");
        return data;
    }
    public void Dispose() => zip?.Dispose();
}
