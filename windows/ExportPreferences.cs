using System.Text.Json;
using System.Text.RegularExpressions;
namespace SpikeCut;

internal sealed record ExportPreferences
{
    public bool Automatic { get; init; } = true;
    public bool Reveal { get; init; }
    public bool CustomFolder { get; init; }
    public string Folder { get; init; } = "";
    public string Pattern { get; init; } = "{原名}_{类型}";
    public int Height { get; init; } = 1080;
    public int Rate { get; init; }
    public int Quality { get; init; } = 18;
    public bool Cpu { get; init; }
    public bool Audio { get; init; } = true;
    public bool Remix { get; init; }
    public string Music { get; init; } = "";
    public bool LoopMusic { get; init; } = true;
    public int MusicVolume { get; init; } = 26;
    public int JumpVolume { get; init; } = 85;
    public int SaveVolume { get; init; } = 85;
    public int Kbps { get; init; } = 192;
    public static readonly int[] Heights = [0,720,1080,1440,2160];
    public static readonly int[] Rates = [0,24,25,30,50,60,100,120];
    public static readonly int[] Qualities = [23,18,15];
    public static readonly int[] Bitrates = [128,192,256,320];
    public string SizeLabel => Height==0 ? "原尺寸" : Height+"p";
    public string RateLabel => Rate==0 ? "原帧率" : Rate+" fps";
    public (int Width, int Height) Size(Movie first) => Height==0
        ? ((first.W+1)/2*2,(first.DisplayHeight+1)/2*2) : (Height*16/9, Height);

    public string FileName(string source, bool multi, DateTime now)
    {
        var pattern=Pattern.Trim();
        if (pattern.EndsWith(".mp4",StringComparison.OrdinalIgnoreCase)) pattern=pattern[..^4].TrimEnd();
        if(pattern.Length==0 || pattern.IndexOfAny(Path.GetInvalidFileNameChars())>=0)
            throw new InvalidDataException("请输入文件名，不能包含斜杠、冒号、问号等特殊字符。");
        string name=Regex.Replace(pattern,@"\{[^{}]*\}|[{}]", m => m.Value switch {
            "{原名}" => Regex.Replace(Path.GetFileNameWithoutExtension(source),
                @"^(越刺_\d{8}_\d{6}_[a-fA-F0-9]+)_(未剪辑|待检查)$","$1"),
            "{类型}" => multi ? "越刺合剪" : "越刺",
            "{日期}" => now.ToString("yyyy-MM-dd"),
            "{时间}" => now.ToString("HH-mm-ss"),
            _ => throw new InvalidDataException("文件名里的占位符有误，请使用下方按钮插入。")
        }).Trim();
        if(name.Length==0 || name.EndsWith('.') || Regex.IsMatch(name,@"^(CON|PRN|AUX|NUL|CONIN\$|CONOUT\$|COM[0-9¹²³]|LPT[0-9¹²³]) *(?:\.|$)",RegexOptions.IgnoreCase))
            throw new InvalidDataException("这个文件名在 Windows 中不可用，请换一个名称。");
        if(name.Length>238) throw new InvalidDataException("成片名称过长，请缩短文件名或移除「原名」。");
        return name+".mp4";
    }
    public string DirectoryFor(string source) => CustomFolder ? Folder : Path.GetDirectoryName(Path.GetFullPath(source))!;
    public string Destination(Movie[] movies)
    {
        var folder=DirectoryFor(movies[0].File);
        if(!Directory.Exists(folder))
            throw new DirectoryNotFoundException("导出目录不可用，请在「设置」中重新选择，或点「导出 MP4」另存。\n"+folder);
        return Path.Combine(folder,FileName(movies[0].File,movies.Length>1,DateTime.Now));
    }
    public void CheckFolder()
    {
        if(!CustomFolder) return;
        if(!Path.IsPathFullyQualified(Folder) || !Directory.Exists(Folder))
            throw new DirectoryNotFoundException("请选择一个已存在的导出文件夹。");
        try {
            using var test=new FileStream(Path.Combine(Folder,".spikecut_"+Guid.NewGuid().ToString("N")),FileMode.CreateNew,FileAccess.Write,FileShare.None,1,FileOptions.DeleteOnClose);
        } catch(Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            throw new IOException("无法写入这个文件夹，请检查权限或选择其他位置。",ex);
        }
    }
    internal static readonly string Storage=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"SpikeCut","export.json");
    public static ExportPreferences Load(string? file=null)
    {
        file??=Storage;
        try {
            if(File.Exists(file) && JsonSerializer.Deserialize<ExportPreferences>(File.ReadAllText(file)) is {} p &&
               p.Pattern!=null && p.Folder!=null && p.Music!=null && p.MusicVolume is >=0 and <=100 && p.JumpVolume is >=0 and <=100 && p.SaveVolume is >=0 and <=100 && (!p.CustomFolder || Path.IsPathFullyQualified(p.Folder)) &&
               Heights.Contains(p.Height) && Rates.Contains(p.Rate) && Qualities.Contains(p.Quality) && Bitrates.Contains(p.Kbps))
                return p;
        } catch(Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or ArgumentException) {}
        return new();
    }
    public void Save(string? file=null)
    {
        file??=Storage;
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        string temp=file+"."+Guid.NewGuid().ToString("N")+".tmp";
        try {
            File.WriteAllText(temp,JsonSerializer.Serialize(this,new JsonSerializerOptions{WriteIndented=true, IgnoreReadOnlyProperties=true}));
            File.Move(temp,file,true);
        } finally { if(File.Exists(temp))File.Delete(temp); }
    }
}
