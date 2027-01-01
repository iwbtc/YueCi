using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;

sealed class Publisher(Options options)
{
    internal const string Manifest = "YueCi-Update-v1.json";
    record Asset(string asset, int size, string sha256);
    readonly Dictionary<string,Asset> full = new();
    readonly Dictionary<(string source, string target),Asset?> patches = new();
    readonly Dictionary<string,List<object>> targets = new();

    static string Digest(byte[] data) => Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();
    FileStream Create(string name) => new(Path.Combine(options.Output,name), FileMode.CreateNew, FileAccess.Write);
    FileStream Read(string name) => File.OpenRead(Path.Combine(options.Output,name));

    Asset Describe(string name)
    {
        using var file = Read(name);
        if (file.Length > Package.MaxSize) throw new InvalidDataException($"资源过大 {name}");
        return new(name,(int)file.Length,Convert.ToHexString(SHA256.HashData(file)).ToLowerInvariant());
    }

    Asset Full(string target, string prefix, byte[] data, string hash)
    {
        if (target == "android")
        {
            string apk = Package.Apk(options.Version);
            using (var stream = Create(apk)) stream.Write(data);
            var result = Describe(apk);
            if (result.sha256 != hash) throw new InvalidDataException($"安装包复核失败 {apk}");
            return result;
        }
        if (full.TryGetValue(hash, out var reused)) return reused;
        string name = prefix + ".gz";
        using (var stream = Create(name))
        using (var gzip = new GZipStream(stream, CompressionLevel.Optimal)) gzip.Write(data);
        using (var stream = Read(name))
        using (var gzip = new GZipStream(stream, CompressionMode.Decompress))
            if (Convert.ToHexString(SHA256.HashData(gzip)).ToLowerInvariant() != hash)
                throw new InvalidDataException($"完整资源复核失败 {name}");
        return full[hash] = Describe(name);
    }

    Asset? Patch(string name, byte[] before, byte[] after, int fullSize)
    {
        // Only write useful patches. If a very different build has no
        // reusable blocks the existing full fallback is the smaller download.
        using var packed = new MemoryStream();
        if (!Delta.Create(before,after,packed) || packed.Length >= fullSize) return null;
        using (var stream = Create(name)) packed.WriteTo(stream);
        using (var stream = Read(name)) Delta.Verify(stream,before,after);
        return Describe(name);
    }

    void Build(Package current, IEnumerable<Package> previous)
    {
        var target = current.Target;
        var outputs = targets[target] = [];
        int index = 0;
        var totals = previous.ToDictionary(x=>x.Version,_=>0L);
        foreach (string file in Package.Files[target])
        {
            byte[] data = current.Read(file)!;
            string hash = Digest(data);
            string prefix = $"YueCi-{options.Version}-{target}-{++index:00}";
            Asset asset = Full(target,prefix,data,hash);
            var entries = new List<object>();
            var seen = new HashSet<string>();
            foreach (var old in previous)
            {
                byte[]? source = old.Read(file,data);
                if (source == null) { totals[old.Version] += asset.size; continue; }
                if (ReferenceEquals(source,data)) continue;
                string from = Digest(source);
                if (!patches.TryGetValue((from,hash), out var patch))
                {
                    string name = $"{prefix}-from-{old.Version}.ycd";
                    patches[(from,hash)] = patch = Patch(name,source,data,asset.size);
                }
                totals[old.Version] += patch?.size ?? asset.size;
                if (patch != null && seen.Add(from))
                    entries.Add(new {from,patch.asset,patch.size,patch.sha256});
            }
            outputs.Add(new {name=file,sha256=hash,size=data.Length,full=asset,patches=entries});
        }
        foreach (var (v,n) in totals)
            Console.WriteLine($"{target,-8} {v} → {options.Version}  预计下载 {n:N0} 字节");
    }

    static ECDsa LoadKey(Options opts)
    {
        using Stream input = opts.PublicKey != null ? File.OpenRead(opts.PublicKey)
            : typeof(Publisher).Assembly.GetManifestResourceStream("YueCi.PublicKey")
                ?? throw new InvalidDataException("缺少 updates/public-key.der，可用 --public 指定公钥");
        using var output = new MemoryStream();
        input.CopyTo(output);
        var key = ECDsa.Create();
        byte[] secret = File.ReadAllBytes(opts.Key);
        try
        {
            key.ImportPkcs8PrivateKey(secret,out int read);
            if (read != secret.Length ||
                key.ExportParameters(false).Curve.Oid.Value != ECCurve.NamedCurves.nistP256.Oid.Value ||
                !key.ExportSubjectPublicKeyInfo().AsSpan().SequenceEqual(output.ToArray()))
                throw new InvalidDataException("密钥与指定的 P-256 公钥不匹配");
            return key;
        }
        catch { key.Dispose(); throw; }
        finally { CryptographicOperations.ZeroMemory(secret); }
    }

    public void Run()
    {
        if (Directory.Exists(options.Output) && Directory.EnumerateFileSystemEntries(options.Output).Any())
            throw new IOException("输出目录非空，请改用空目录");
        using var key = LoadKey(options);
        var packages = new List<Package>();
        try
        {
            foreach (string version in options.From.Prepend(options.Version))
            {
                int count = packages.Count;
                foreach (string target in Package.Files.Keys)
                    if (Package.Find(options.Input,target,version,version==options.Version) is {} p)
                        packages.Add(p);
                if (count == packages.Count) throw new FileNotFoundException($"没有找到 {version} 的任何发行包");
            }
            Directory.CreateDirectory(options.Output);
            foreach (var latest in packages.Where(x=>x.Version == options.Version))
                Build(latest,packages.Where(x=>x.Target == latest.Target && x.Version != options.Version).ToArray());
            // Only publish the envelope after all three targets verify.
            byte[] data = JsonSerializer.SerializeToUtf8Bytes(new
            {
                format = 1, version = options.Version, notes = options.Notes, targets
            });
            var format = DSASignatureFormat.Rfc3279DerSequence;
            var signature = key.SignData(data,HashAlgorithmName.SHA256,format);
            if (!key.VerifyData(data,signature,HashAlgorithmName.SHA256,format))
                throw new CryptographicException("签名复核失败");
            byte[] manifest = JsonSerializer.SerializeToUtf8Bytes(new {data, signature});
            if (manifest.Length > 512*1024) throw new InvalidDataException("清单超过 512 KiB，请减少旧版本数量");
            using (var output = Create(Manifest)) output.Write(manifest);
            Console.WriteLine($"更新文件已生成 {options.Output}");
        }
        finally { foreach (var file in packages) file.Dispose(); }
    }
}
