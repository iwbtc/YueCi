global using System.Globalization;
global using System.IO;
global using System.Net.Http;
using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text.Json;

namespace SpikeCut;

// Link the actual downloader and transaction code, without launching either app.
internal static class UpdateUi
{
    internal static HttpClient Http => throw new NotSupportedException();
    internal static UpdateInstall? Prepared => null;
    internal static void SetClient(UpdateClient client, UpdateInstall install) => throw new NotSupportedException();
}

internal static class Checks
{
    const string Manifest = "YueCi-Update-v1.json";
    static int passed;

    static void Check(bool ok, string label)
    {
        if (!ok) throw new InvalidOperationException(label);
        Console.WriteLine("PASS " + label);
        passed++;
    }
    static void Reject<T>(Action action, string label) where T : Exception
    {
        try { action(); }
        catch (T) { Check(true, label); return; }
        throw new InvalidOperationException("Accepted: " + label);
    }

    // All writes and replacements are confined to our fresh, disposable directory.
    sealed class Scratch : IDisposable
    {
        readonly DirectoryInfo dir = Directory.CreateTempSubdirectory("YueCiChecks-");
        public string Root => dir.FullName;
        public string PathOf(string name) => Path.Combine(Root, name);
        public void Dispose() => dir.Delete(true);
    }

    // Simulate either route using local release files. No real network requests.
    sealed class Mirror(Func<string, byte[]?> get, bool outage=false) : HttpMessageHandler
    {
        public string Version = "";
        public int DirectFailures;
        public readonly List<string> Requests = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            ct.ThrowIfCancellationRequested();
            string url = request.RequestUri!.AbsoluteUri;
            string name = request.RequestUri.Segments.Last();
            string path = name == Manifest ? "latest/download/" : "download/v" + Version + "/";
            if(outage && name==Manifest && url==UpdateClient.Feed+path+name && DirectFailures==0)
            {
                DirectFailures++;
                throw new HttpRequestException("Simulated GitHub outage");
            }
            if (url != (outage?UpdateClient.Proxy:"") + UpdateClient.Feed + path + name || request.Method != HttpMethod.Get)
                throw new InvalidOperationException("Unexpected request " + url);
            Requests.Add(name);
            byte[]? data = get(name);
            return Task.FromResult(new HttpResponseMessage(data == null ? HttpStatusCode.NotFound : HttpStatusCode.OK)
                { RequestMessage = request, Content = new ByteArrayContent(data ?? []) });
        }
    }

    static string Hash(byte[] data) => Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant();
    static byte[] Gzip(byte[] data)
    {
        using var buffer = new MemoryStream();
        using (var zip = new GZipStream(buffer, CompressionMode.Compress, true)) zip.Write(data);
        return buffer.ToArray();
    }

    // Match complete URLs in order, including retry and redirect requests.
    // Unexpected requests are test failures, even if the client catches them.
    sealed class Routes : HttpMessageHandler
    {
        readonly Queue<(string Url, Func<HttpResponseMessage> Respond)> steps = [];
        bool unexpected;
        public bool Complete => !unexpected && steps.Count == 0;
        public void Expect(string url, Func<HttpResponseMessage> respond) => steps.Enqueue((url,respond));
        public void Ok(string url, byte[] data) => Expect(url, () => new(HttpStatusCode.OK)
            { Content = new ByteArrayContent(data) });
        public void Redirect(string url, string target) => Expect(url, () => new(HttpStatusCode.Redirect)
            { Headers = { Location = new Uri(target) } });
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            if (!steps.TryDequeue(out var step) || request.RequestUri!.AbsoluteUri != step.Url ||
                request.Method != HttpMethod.Get || request.Content != null || request.Headers.Authorization != null ||
                request.Headers.Contains("Cookie") || request.Headers.Referrer != null || ct.IsCancellationRequested)
            {
                unexpected = true;
                throw new InvalidOperationException("Unexpected update request: " + request.RequestUri);
            }
            var result = step.Respond();
            result.RequestMessage = request;
            return Task.FromResult(result);
        }
    }

    sealed class BrokenStream(byte[] bytes) : MemoryStream(bytes)
    {
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default) =>
            Position == 0 ? base.ReadAsync(buffer[..1],ct) : throw new IOException("connection reset mid-transfer");
    }

    static async Task RouteChecks(string root, byte[] key, Dictionary<string,byte[]> blobs, UpdatePlan plan,
        byte[] invalid, byte[] obsolete)
    {
        var wire = new Routes();
        using var http = new HttpClient(wire);
        var client = new UpdateClient(root,false,new Version(1,0,0),key,http);
        const string index = UpdateClient.Feed + "latest/download/" + Manifest;
        const string proxy = UpdateClient.Proxy;
        string[] urls = plan.Parts.Select(p => UpdateClient.Feed + "download/v" + plan.Release.Version + "/" +
            p.Download.Asset).ToArray();
        byte[][] resources = plan.Parts.Select(p => blobs[p.Download.Asset]).ToArray();
        var ct = CancellationToken.None;
        static HttpResponseMessage Offline() => throw new HttpRequestException("offline");
        static HttpResponseMessage Timeout() => throw new TaskCanceledException("connection timeout");
        static HttpResponseMessage Missing() => new(HttpStatusCode.NotFound);
        static HttpResponseMessage Corrupt(byte[] bytes) => new(HttpStatusCode.OK)
            { Content = new ByteArrayContent(bytes) };
        async Task CheckIndex(bool backup, string label)
        {
            var envelope = await client.Check(ct);
            Check(wire.Complete && client.UsingProxy == backup && envelope != null &&
                envelope.SequenceEqual(plan.Envelope), label);
        }
        async Task Download(bool backup, string label)
        {
            using var temp = new Scratch();
            long last = 0;
            await client.Download(plan, temp.Root, n => last = n, ct);
            Check(wire.Complete && client.UsingProxy == backup && last == plan.Bytes &&
                !File.Exists(temp.PathOf("transfer.tmp")) &&
                plan.Parts.All(p => UpdateClient.Matches(temp.PathOf(p.File.Name+".next"),p.File.Size,p.File.Sha256)),
                label);
        }

        wire.Expect(index, Missing);
        Check(await client.Check(ct) == null && wire.Complete, "missing feed does not contact a proxy");
        foreach (var (label, fail) in new (string,Func<HttpResponseMessage>)[]
        {
            ("offline", Offline), ("timeout", Timeout), ("rate limited", () => new(HttpStatusCode.TooManyRequests)),
            ("unavailable", () => new(HttpStatusCode.ServiceUnavailable)),
            ("HTML", () => Corrupt("<html>error</html>"u8.ToArray())), ("missing signature", () => Corrupt("{}"u8.ToArray())),
            ("invalid signature", () => Corrupt(invalid))
        })
        {
            wire.Expect(index, fail);
            wire.Ok(proxy + index, plan.Envelope);
            await CheckIndex(true, "fresh check starts direct and recovers from " + label);
        }
        const string redirect = "https://release-assets.githubusercontent.com/object?token=local-test";
        wire.Redirect(index, redirect);
        wire.Expect(redirect, Offline);
        wire.Ok(proxy + index, plan.Envelope);
        await CheckIndex(true, "proxy receives original public URL only");

        wire.Ok(proxy + urls[0], resources[0]);
        wire.Ok(proxy + urls[1], resources[1][..^1]);
        wire.Ok(urls[1], resources[1]);
        wire.Ok(urls[2], resources[2]);
        await Download(false, "reuse proxy then retry truncated file only and stay direct");
        var wrong = resources[0].ToArray();
        wrong[0] ^= 1;
        foreach (var (label, fail) in new (string,Func<HttpResponseMessage>)[]
        {
            ("404", Missing), ("timeout", Timeout), ("wrong patch hash", () => Corrupt(wrong)),
            ("connection reset", () => new(HttpStatusCode.OK) { Content = new StreamContent(new BrokenStream(resources[0])) })
        })
        {
            wire.Ok(index, plan.Envelope);
            await CheckIndex(false, "direct feed resets preferred route before " + label);
            wire.Expect(urls[0], fail);
            for (int i = 0; i < urls.Length; i++) wire.Ok(proxy + urls[i], resources[i]);
            await Download(true, "same patch retried via proxy after " + label);
        }

        wire.Expect(index, Offline);
        wire.Ok(proxy + index, obsolete);
        Check(await client.Check(ct) == null && wire.Complete, "proxy cannot downgrade");
        wire.Expect(index, Offline);
        wire.Ok(proxy + index, invalid);
        Reject<CryptographicException>(() => client.Check(ct).GetAwaiter().GetResult(), "reject invalid proxy signature");
        wire.Expect(index, Offline);
        wire.Redirect(proxy + index, "https://untrusted.invalid/asset");
        Reject<InvalidDataException>(() => client.Check(ct).GetAwaiter().GetResult(), "reject unknown proxy redirect");
        wire.Expect(index, Offline);
        wire.Redirect(proxy + index, proxy.Replace("https://","http://") + index);
        Reject<InvalidDataException>(() => client.Check(ct).GetAwaiter().GetResult(), "reject proxy HTTPS downgrade");
        wire.Ok(index, plan.Envelope);
        await CheckIndex(false, "verified direct feed after rejected proxy requests");
        using (var temp = new Scratch())
        {
            wire.Ok(urls[0], wrong);
            wire.Ok(proxy + urls[0], wrong);
            Reject<InvalidDataException>(() => client.Download(plan,temp.Root,null,ct).GetAwaiter().GetResult(),
                "reject corrupted patches on both routes");
            Check(wire.Complete && !File.Exists(temp.PathOf("release.json")), "no silent full download or staged update");
        }
        using (var temp = new Scratch())
        using (var stop = new CancellationTokenSource())
        {
            wire.Ok(index, plan.Envelope);
            await CheckIndex(false, "direct before user cancellation");
            wire.Ok(urls[0], resources[0]);
            Reject<OperationCanceledException>(() => client.Download(plan,temp.Root,n => { if(n>0)stop.Cancel(); },stop.Token)
                .GetAwaiter().GetResult(), "cancellation stops transfer");
            Check(wire.Complete, "cancel does not retry via proxy");
        }
        using (var stop = new CancellationTokenSource())
        {
            wire.Expect(index, () => { stop.Cancel(); throw new OperationCanceledException(stop.Token); });
            Reject<OperationCanceledException>(() => client.Check(stop.Token).GetAwaiter().GetResult(),
                "cancelled feed check does not use fallback");
        }
        wire.Expect(index, Offline);
        wire.Ok(proxy + index, plan.Envelope);
        await CheckIndex(true, "proxy preferred before disabling");
        client.AllowProxy = false;
        using (var temp = new Scratch())
        {
            wire.Expect(urls[0], Offline);
            Reject<HttpRequestException>(() => client.Download(plan,temp.Root,null,ct).GetAwaiter().GetResult(),
                "disabled proxy does not download even after proxy feed");
        }
        wire.Expect(index, Offline);
        Reject<HttpRequestException>(() => client.Check(ct).GetAwaiter().GetResult(), "disabled proxy on manual check");
        wire.Redirect(index, proxy + index);
        Reject<InvalidDataException>(() => client.Check(ct).GetAwaiter().GetResult(), "disabled proxy cannot be redirected to");
        Check(wire.Complete, "disabled proxy made direct requests only");
    }

    static async Task Simulate()
    {
        using var temp = new Scratch();
        using var signer = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var blobs = new Dictionary<string, byte[]>();
        var mirror = new Mirror(blobs.GetValueOrDefault) { Version = "1.1.0" };
        using var http = new HttpClient(mirror);
        var client = new UpdateClient(temp.Root, false, new Version(1,0,0), signer.ExportSubjectPublicKeyInfo(), http);
        var setup = new UpdateInstall(client);
        string exe = temp.PathOf(client.Exe);
        const string Doc = "使用说明.txt", Missing = "NOTICES.md";
        var old = new byte[4096];
        new Random(74).NextBytes(old);
        byte[] changed = [.. old, 4, 5];
        byte[] delta = Gzip([.. "YCD1"u8, 1, 0,0,0,0, 0,0,16,0, 2, 0,0,0,2, 4,5, 0]);

        UpdateAsset Asset(string name, byte[] bytes, string? from = null)
        {
            blobs.Add(name, bytes);
            return new UpdateAsset(name, bytes.Length, Hash(bytes), from);
        }
        var files = client.Names.Select((name, index) =>
        {
            if (name != Missing) File.WriteAllBytes(temp.PathOf(name), old);
            bool app = name == client.Exe;
            var contents = (app || name is Doc or Missing) ? changed : old;
            return new UpdateFile(name, contents.Length, Hash(contents), Asset(index + ".gz", Gzip(contents)),
                app ? [Asset("test.ycd", delta, Hash(old))] : []);
        }).ToArray();
        File.WriteAllText(temp.PathOf("my-recording.mp4"), "untouched");
        var release = new UpdateRelease(1, mirror.Version, "测试", new() { [client.Platform] = files });
        byte[] Sign(UpdateRelease r, bool tamper = false)
        {
            var data = JsonSerializer.SerializeToUtf8Bytes(r, new JsonSerializerOptions(JsonSerializerDefaults.Web));
            var signature = signer.SignData(data, HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);
            if (tamper) data[4] ^= 1;
            return JsonSerializer.SerializeToUtf8Bytes(new { data, signature });
        }
        byte[] SignedWith(UpdateFile replacement) => Sign(release with
            { Targets = new() { [client.Platform] = [replacement, .. files.Skip(1)] } });

        var ct = CancellationToken.None;
        Check(await client.Check(ct) == null, "HTTP 404, no update");
        blobs[Manifest] = Sign(release with { Version = "1.0.0" });
        Check(await client.Check(ct) == null, "same version ignored");
        Reject<InvalidDataException>(() => client.Plan(Sign(release with { Version = "0.9.9" })), "downgrade blocked");
        Reject<CryptographicException>(() => client.Verify(Sign(release, true)), "changed signed payload");
        Reject<InvalidDataException>(() => client.Verify(new byte[UpdateClient.ManifestLimit + 1]), "oversize manifest");
        Reject<InvalidDataException>(() => client.Verify(SignedWith(files[0] with { Name = "../other" })), "unlisted destination");
        Reject<InvalidDataException>(() => client.Verify(SignedWith(files[0] with
            { Full = files[0].Full with { Asset = "../outside.gz" } })), "invalid asset path");
        Reject<InvalidDataException>(() => client.Verify(SignedWith(files[0] with { Name = files[1].Name })), "duplicate names");
        Reject<InvalidDataException>(() => client.Verify(SignedWith(files[0] with { Size = UpdateClient.FileLimit + 1 })), "oversize target");
        void BadPatch(byte[] instructions, string what)
        {
            Reject<InvalidDataException>(() => UpdateClient.Rebuild(new MemoryStream(Gzip([.. "YCD1"u8, .. instructions])),
                new MemoryStream(old), Stream.Null, 1, ct), what);
        }
        BadPatch([1, 0,0,16,0, 0,0,0,1, 0], "copy past end");
        BadPatch([2, 0,0,0,2, 1,2, 0], "literal past output");
        BadPatch([0], "premature end");
        BadPatch([2, 0,0,0,1, 4, 0, 1], "trailing data");
        BadPatch([99], "unknown operation");

        blobs[Manifest] = Sign(release);
        var envelope = (await client.Check(ct))!;
        var plan = client.Plan(envelope);
        Check(plan.Parts.Count == 3 && plan.Incremental && plan.Parts.Single(p => p.File.Name == client.Exe).Download.From == Hash(old),
            "patch + changed document + missing file only");
        await RouteChecks(temp.Root, signer.ExportSubjectPublicKeyInfo(), blobs, plan, Sign(release, true),
            Sign(release with { Version = "0.9.9" }));
        Check(!client.Plan(envelope, true).Incremental, "explicit full fallback");
        File.WriteAllBytes(exe, [7]);
        Check(!client.Plan(envelope).Incremental, "no patch on a different base");
        File.WriteAllBytes(exe, old);

        async Task Prepare()
        {
            setup.Begin();
            await client.Download(plan, setup.Stage, null, ct);
        }
        void Unchanged(string label) => Check(UpdateClient.Hash(exe) == Hash(old) &&
            UpdateClient.Hash(temp.PathOf(Doc)) == Hash(old) && !File.Exists(temp.PathOf(Missing)), label);

        setup.Begin();
        using (var stop = new CancellationTokenSource())
        {
            Reject<OperationCanceledException>(() => client.Download(plan, setup.Stage, _ => stop.Cancel(), stop.Token)
                .GetAwaiter().GetResult(), "cancel while downloading");
        }
        setup.Recover();
        Unchanged("cancel preserves installation");
        blobs["test.ycd"] = [.. delta];
        blobs["test.ycd"][1] ^= 1;
        client.AllowProxy = false;
        Reject<InvalidDataException>(() => Prepare().GetAwaiter().GetResult(), "download hash mismatch");
        client.AllowProxy = true;
        setup.Recover();
        blobs["test.ycd"] = delta;
        await Prepare();
        File.WriteAllBytes(setup.InStage(client.Exe + ".next"), [1]);
        Reject<InvalidDataException>(setup.Commit, "recheck staged files before commit");
        Unchanged("corrupted stage causes no writes");
        setup.Recover();
        await Prepare();
        using (File.Open(exe, FileMode.Open, FileAccess.Read, FileShare.Read))
            Reject<IOException>(setup.Commit, "locked executable triggers rollback");
        Unchanged("rollback restores replaced and removes newly added files");
        setup.Recover();

        await Prepare();
        File.WriteAllText(setup.InStage("committing"), "");
        File.Replace(setup.InStage(Doc + ".next"), temp.PathOf(Doc), setup.InStage(Doc + ".old"));
        setup.Recover();
        Unchanged("interruption before executable swap rolls back");
        await Prepare();
        setup.Commit();
        File.WriteAllText(setup.InStage("committing"), "");
        var updated = new UpdateClient(temp.Root, false, Version.Parse(release.Version), signer.ExportSubjectPublicKeyInfo(), http);
        new UpdateInstall(updated).Recover();
        Check(files.All(f => UpdateClient.Matches(temp.PathOf(f.Name), f.Size, f.Sha256)), "interruption after executable swap keeps complete update");
        Check(!Directory.Exists(setup.Stage), "cleanup after recovery");
        Check(File.ReadAllText(temp.PathOf("my-recording.mp4")) == "untouched", "unrelated files preserved");
    }

    static async Task VerifyRelease(byte[] key, string folder, Version previous, string source, bool outage)
    {
        using var temp = new Scratch();
        var mirror = new Mirror(name => File.ReadAllBytes(Path.Combine(folder, name)),outage);
        using var http = new HttpClient(mirror);
        bool live = Path.GetFileName(Path.TrimEndingDirectorySeparator(source)).Contains("Live", StringComparison.OrdinalIgnoreCase);
        var client = new UpdateClient(temp.Root, live, previous, key, http);
        var setup = new UpdateInstall(client);
        if (Directory.Exists(source))
        {
            foreach (var name in client.Names)
                if (File.Exists(Path.Combine(source, name))) File.Copy(Path.Combine(source, name), temp.PathOf(name));
        }
        else
        {
            using var zip = ZipFile.OpenRead(source);
            foreach (var name in client.Names)
                zip.Entries.SingleOrDefault(entry => entry.Name == name)?.ExtractToFile(temp.PathOf(name));
        }
        Check(File.Exists(temp.PathOf(client.Exe)), $"found {client.Exe} in {source}");
        var ct = CancellationToken.None;
        var envelope = await client.Check(ct) ?? throw new InvalidOperationException("Expected a newer release");
        var plan = client.Plan(envelope);
        mirror.Version = plan.Release.Version;
        Console.WriteLine($"{client.Platform} {previous} -> {mirror.Version}, manifest {envelope.Length:N0} B, assets {plan.Bytes:N0} B");
        foreach (var part in plan.Parts)
            Console.WriteLine($"  {part.File.Name} {(part.Download.From == null ? "full" : "patch")} {part.Download.Size:N0} B");
        setup.Begin();
        long downloaded = 0;
        await client.Download(plan, setup.Stage, n => downloaded = n, ct);
        Check(outage==client.UsingProxy && mirror.DirectFailures==(outage?1:0),
            outage?"verified release via fallback after failed direct check":"verified direct release");
        Check(downloaded == plan.Bytes && mirror.Requests.Count == plan.Parts.Count + 1, "downloaded only planned assets");
        setup.Commit();
        Check(plan.Release.Targets[client.Platform].All(f => UpdateClient.Matches(temp.PathOf(f.Name), f.Size, f.Sha256)),
            "all files match signed release");
        setup.Clean();
        Check(!Directory.Exists(setup.Stage), "no staging leftovers");
    }

    static async Task Main(string[] args)
    {
        if (args.Length == 0) await Simulate();
        else if (args is ["--release" or "--release-fallback", var key, var folder, var version, .. var sources] && sources.Length > 0)
        {
            foreach (var source in sources) await VerifyRelease(File.ReadAllBytes(key), folder, Version.Parse(version), source, args[0]=="--release-fallback");
        }
        else throw new ArgumentException("--release|--release-fallback public-key.der assets-dir old-version old-folder-or-zip [...]");
        Console.WriteLine($"{passed} checks passed.");
    }
}
