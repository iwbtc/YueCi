using System.Buffers.Binary;
using System.IO.Compression;
using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace SpikeCut;

internal sealed record UpdateAsset(string Asset, long Size, string Sha256, string? From = null);
internal sealed record UpdateFile(string Name, long Size, string Sha256, UpdateAsset Full, UpdateAsset[] Patches);
internal sealed record UpdateRelease(int Format, string Version, string Notes, Dictionary<string,UpdateFile[]> Targets);
internal sealed record UpdatePart(UpdateFile File, UpdateAsset Download);
internal sealed record UpdatePlan(UpdateRelease Release, byte[] Envelope, List<UpdatePart> Parts)
{
    public long Bytes => Parts.Sum(x=>x.Download.Size);
    public bool Incremental => Parts.Any(p=>p.Download.From != null);
}

// All paths and executable names come from the client. The network only
// supplies signed identities, content and the choice of a matching patch.
internal sealed class UpdateClient
{
    internal const string Feed = "https://github.com/iwbtc/YueCi/releases/";
    internal const string Proxy = "https://gh-proxy.com/";
    const string Index = "latest/download/YueCi-Update-v1.json";
    volatile bool allowProxy=true, usingProxy;
    internal bool AllowProxy {get=>allowProxy;set=>allowProxy=value;}
    internal bool UsingProxy => usingProxy;
    internal event Action? RouteChanged;
    internal const int ManifestLimit = 512*1024, FileLimit = 512*1024*1024;
    internal readonly string Root, Platform, Exe;
    internal readonly Version Current;
    internal readonly string[] Names;
    readonly byte[] key;
    readonly HttpClient http;
    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    sealed record Wrapper(string Data, string Signature);
    public UpdateClient(string root, bool live, Version current, byte[] key, HttpClient http)
    {
        Root = Path.GetFullPath(root);
        Platform = live ? "live" : "windows";
        Exe = live ? "YueCiLive.exe" : "YueCi.exe";
        Names = [Exe,"ffmpeg.exe","使用说明.txt","NOTICES.md","DotNet-LICENSE.txt","DotNet-ThirdPartyNotices.txt",
                 "FFmpeg-LICENSE.txt",..(live ? Array.Empty<string>() : new[]{"实时剪辑说明.txt"})];
        Current = new(current.Major,current.Minor,current.Build);
        this.key = key;
        this.http = http;
    }
    internal static UpdateClient Installed(string root, HttpClient http)
    {
        var assembly = typeof(UpdateClient).Assembly;
        using var resource = assembly.GetManifestResourceStream("SpikeCut.UpdateKey")!;
        byte[] k = new byte[resource.Length]; resource.ReadExactly(k);
        return new(root,assembly.GetName().Name=="YueCiLive",assembly.GetName().Version!,k,http);
    }
    static bool Digest(string? s) => s?.Length==64 && s.All(char.IsAsciiHexDigit);
    static bool AssetOk(UpdateAsset a) => a.Size is >0 and <=FileLimit && Digest(a.Sha256) &&
        a.Asset.Length<=120 && Regex.IsMatch(a.Asset,@"\A[A-Za-z0-9_-][A-Za-z0-9_.-]*\z");
    internal UpdateRelease Verify(byte[] bytes)
    {
        if(bytes.Length>ManifestLimit) throw new InvalidDataException("更新清单过大。");
        var wrapper = JsonSerializer.Deserialize<Wrapper>(bytes,Json);
        if(string.IsNullOrEmpty(wrapper?.Data) || string.IsNullOrEmpty(wrapper.Signature))
            throw new InvalidDataException("缺少发布签名。");
        var data = Convert.FromBase64String(wrapper.Data);
        using var signer = ECDsa.Create();
        signer.ImportSubjectPublicKeyInfo(key,out _);
        if(!signer.VerifyData(data,Convert.FromBase64String(wrapper.Signature),HashAlgorithmName.SHA256,
            DSASignatureFormat.Rfc3279DerSequence)) throw new CryptographicException("无法确认更新来源。");
        var r = JsonSerializer.Deserialize<UpdateRelease>(data,Json)!;
        if(r.Format!=1 || !Version.TryParse(r.Version,out var v) || v.Build<0 || v.Revision!=-1 ||
           v.ToString()!=r.Version || r.Notes.Length>4096 || !r.Targets.TryGetValue(Platform,out var files) ||
           files.Length!=Names.Length || !Names.ToHashSet(StringComparer.Ordinal).SetEquals(files.Select(f=>f.Name)))
            throw new InvalidDataException("更新版本或文件列表不匹配。");
        foreach(var f in files)
        {
            if(f.Size is <=0 or >FileLimit || !Digest(f.Sha256) || !AssetOk(f.Full) || f.Full.From!=null ||
               f.Patches.Any(p=>!AssetOk(p) || !Digest(p.From) || p.Size>=f.Full.Size))
                throw new InvalidDataException("更新文件信息不完整。");
        }
        return r;
    }
    // Always reconstruct a public release URL. Never forward a previous
    // response's redirect, query parameters or signed storage URL to a proxy.
    async Task<HttpResponseMessage> Open(string relative,bool proxy,CancellationToken ct)
    {
        var uri=new Uri((proxy ? Proxy : "")+Feed+relative);
        for(int i=0;i<6;i++)
        {
            ct.ThrowIfCancellationRequested();
            bool allowed=proxy ? uri.IdnHost=="gh-proxy.com" :
                uri.IdnHost is "github.com" or "release-assets.githubusercontent.com" or
                    "objects.githubusercontent.com" or "github-releases.githubusercontent.com";
            if(uri.Scheme!="https" || !uri.IsDefaultPort || uri.UserInfo.Length!=0 ||
               !allowed || proxy && !AllowProxy)
                throw new InvalidDataException("更新地址不正确。");
            var response=await http.GetAsync(uri,HttpCompletionOption.ResponseHeadersRead,ct).ConfigureAwait(false);
            if(response.StatusCode is not (HttpStatusCode.MovedPermanently or HttpStatusCode.Redirect or
                HttpStatusCode.SeeOther or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect))return response;
            using(response)
            {
                if(response.Headers.Location is not Uri location)throw new InvalidDataException("缺少更新地址。");
                uri=new Uri(uri,location);
            }
        }
        throw new InvalidDataException("更新地址跳转次数过多。");
    }
    // At most one retry, for this resource only. The index starts on GitHub.
    // Assets stay on the working route until a single file needs a retry.
    async Task<T> Fetch<T>(string relative,bool firstProxy,Func<HttpResponseMessage,CancellationTokenSource,Task<T>> read,
        CancellationToken ct)
    {
        bool proxy=firstProxy && AllowProxy;
        for(int attempt=0;;attempt++)
        {
            ct.ThrowIfCancellationRequested();
            if(usingProxy!=proxy){usingProxy=proxy;RouteChanged?.Invoke();}
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(proxy?13:8));
            try
            {
                using var response=await Open(relative,proxy,timeout.Token).ConfigureAwait(false);
                var result=await read(response,timeout).ConfigureAwait(false);
                ct.ThrowIfCancellationRequested();
                return result;
            }
            catch(Exception ex) when(attempt==0 && !ct.IsCancellationRequested && (proxy||AllowProxy) &&
                ex is HttpRequestException or IOException or InvalidDataException or OperationCanceledException or
                    TimeoutException or JsonException or CryptographicException or FormatException)
            {
                proxy=!proxy;
            }
        }
    }
    public Task<byte[]?> Check(CancellationToken ct) =>
        Fetch<byte[]?>(Index,false,async (response,timeout)=>{
            if(response.StatusCode==HttpStatusCode.NotFound && !UsingProxy)return null;
            using var stream=new MemoryStream();
            await Receive(response,stream,ManifestLimit,null,timeout).ConfigureAwait(false);
            byte[] bytes=stream.ToArray();
            return Version.Parse(Verify(bytes).Version)>Current ? bytes : null;
        },ct);
    static async Task Receive(HttpResponseMessage res,Stream output,long limit,Action<long>? progress,
        CancellationTokenSource timeout)
    {
        var ct=timeout.Token;
        res.EnsureSuccessStatusCode();
        if(res.StatusCode!=HttpStatusCode.OK || res.RequestMessage?.RequestUri?.Scheme!="https" ||
           res.Content.Headers.ContentLength>limit)
            throw new InvalidDataException("更新文件来源或长度异常。");
        using var input=await res.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        var buffer=new byte[65536]; long total=0;
        while(true)
        {
            // Only the download has a rolling no-progress deadline. Limit
            // the entire index check so both routes fit in the UI deadline.
            if(progress!=null)timeout.CancelAfter(TimeSpan.FromSeconds(12));
            int n=await input.ReadAsync(buffer,ct).ConfigureAwait(false);
            if(n==0)break;
            if((total+=n)>limit)throw new InvalidDataException("下载长度超出清单。");
            await output.WriteAsync(buffer.AsMemory(0,n),ct).ConfigureAwait(false);
            progress?.Invoke(total);
        }
    }
    internal static string Hash(string path)
    {
        using var input=File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(input)).ToLowerInvariant();
    }
    internal static bool Matches(string path,long size,string hash) =>
        File.Exists(path) && new FileInfo(path).Length==size && Hash(path)==hash;

    public UpdatePlan Plan(byte[] envelope,bool full=false)
    {
        var r=Verify(envelope);
        if(Version.Parse(r.Version)<=Current)throw new InvalidDataException("只允许升级到更新版本。");
        List<UpdatePart> parts=[];
        foreach(var f in r.Targets[Platform])
        {
            string path=Path.Combine(Root,f.Name);
            var hash=File.Exists(path)?Hash(path):null;
            if(hash==f.Sha256)continue;
            var patch=full ? null : f.Patches.FirstOrDefault(p=>p.From==hash);
            parts.Add(new(f,patch??f.Full));
        }
        if(!parts.Any(p=>p.File.Name==Exe))throw new InvalidDataException("主程序版本不匹配。");
        return new(r,envelope,parts);
    }
    // Gzip YCD1. A patch may only copy bounded ranges of this specific old
    // file or emit literal bytes. It cannot carry paths or shell commands.
    internal static void Rebuild(Stream compressed, Stream? source, Stream output,long length,CancellationToken ct)
    {
        using var zip=new GZipStream(compressed,CompressionMode.Decompress,true);
        byte[] block=new byte[65536];
        int ReadInt()
        {
            zip.ReadExactly(block,0,4);
            return BinaryPrimitives.ReadInt32BigEndian(block);
        }
        void Write(Stream src,long n)
        {
            if(n<=0 || n>length)throw new InvalidDataException("无效的更新长度。");
            length-=n;
            while(n>0)
            {
                ct.ThrowIfCancellationRequested();
                int take=(int)Math.Min(n,block.Length);
                src.ReadExactly(block,0,take);
                output.Write(block,0,take);
                n-=take;
            }
        }
        if(source==null) Write(zip,length);
        else
        {
            if(ReadInt()!=0x59434431)throw new InvalidDataException("无法识别的差量格式。");
            for(int count=0;;count++)
            {
                int op=zip.ReadByte();
                if(op==0)break;
                if(count>=100000)throw new InvalidDataException("差量操作过多。");
                if(op==2)Write(zip,ReadInt());
                else if(op==1)
                {
                    int offset=ReadInt(), n=ReadInt();
                    if(offset<0 || n<1 || (long)offset+n>source.Length)throw new InvalidDataException("差量范围错误。");
                    source.Position=offset;
                    Write(source,n);
                }
                else throw new InvalidDataException("差量指令错误。");
            }
        }
        if(length!=0 || zip.ReadByte()!=-1)throw new InvalidDataException("文件长度不一致。");
    }
    public async Task Download(UpdatePlan plan,string folder,Action<long>? progress,CancellationToken ct)
    {
        long done=0;
        foreach(var part in plan.Parts)
        {
            ct.ThrowIfCancellationRequested();
            var f=part.File; var asset=part.Download;
            string temp=Path.Combine(folder,"transfer.tmp");
            string path=Path.Combine(folder,f.Name+".next");
            using(var input=new FileStream(temp,FileMode.CreateNew,FileAccess.ReadWrite,FileShare.None,65536,true))
            {
                await Fetch("download/v"+plan.Release.Version+"/"+asset.Asset,UsingProxy,async (res,timeout)=>{
                    input.SetLength(0);
                    input.Position=0;
                    progress?.Invoke(done);
                    await Receive(res,input,asset.Size,n=>progress?.Invoke(done+n),timeout).ConfigureAwait(false);
                    input.Position=0;
                    if(input.Length!=asset.Size || Convert.ToHexString(await SHA256.HashDataAsync(input,ct)
                        .ConfigureAwait(false)).ToLowerInvariant()!=asset.Sha256)
                        throw new InvalidDataException("下载校验失败。");
                    return true;
                },ct).ConfigureAwait(false);
                input.Position=0;
                using var previous=asset.From==null ? null : File.OpenRead(Path.Combine(Root,f.Name));
                using var output=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None);
                Rebuild(input,previous,output,f.Size,ct);
                output.Flush(true);
            }
            File.Delete(temp);
            if(!Matches(path,f.Size,f.Sha256))throw new InvalidDataException("合成后的文件与发布版本不一致。");
            done+=asset.Size;
        }
        File.WriteAllBytes(Path.Combine(folder,"release.json"),plan.Envelope);
    }
}
