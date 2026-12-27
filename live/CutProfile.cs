using System.Text.Json;

namespace SpikeCut;

// One immutable snapshot for an entire import or capture, including the derived save sound.
internal sealed record CutProfile(Settings Rules,int Layout=0,bool Fast=true,bool Cache=true,SaveSample? Effect=null)
{
    public static string FileFor(string liveFile)=>Path.Combine(Path.GetDirectoryName(Path.GetFullPath(liveFile))!,"cuts.json");

    public static CutProfile Load(string liveFile,out string? warning)
    {
        warning=null;
        var path=FileFor(liveFile);
        try{
            if(!File.Exists(path)){
                // The old recorder defaulted to left-aligned. Auto also covers that layout.
                if(File.Exists(liveFile)&&JsonSerializer.Deserialize<Options>(File.ReadAllText(liveFile)) is {} legacy)
                    return new(new Settings(Tail:legacy.Tail),legacy.Layout is 2 or 3?legacy.Layout:0);
                return new(new Settings());
            }
            if(new FileInfo(path).Length>128*1024)throw new InvalidDataException();
            var p=JsonSerializer.Deserialize<CutProfile>(File.ReadAllBytes(path));
            if(p?.Rules is not {Threshold:>=.62 and <=.98,Radius:>=.1 and <=2,Pad:>=0 and <=1.5,Minimum:>=.3 and <=4,MenuSeconds:>=0 and <=5}
                ||p.Layout is <0 or >3)throw new InvalidDataException();
            if(p.Effect is {IsValid:false}){
                warning="自定义存档音效数据无效，已暂用内置音效。请重新选择样本。";
                return p with{Effect=null};
            }
            return p;
        }catch(Exception e)when(e is IOException or UnauthorizedAccessException or JsonException or InvalidDataException){
            warning="无法读取剪辑参数，暂用默认值。修改后可重新保存。";
            return new(new Settings());
        }
    }
    public void Save(string liveFile)
    {
        string path=FileFor(liveFile),temp=path+"."+Guid.NewGuid().ToString("N")+".tmp";
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        try{
            File.WriteAllBytes(temp,JsonSerializer.SerializeToUtf8Bytes(this));
            File.Move(temp,path,true);
        }finally{if(File.Exists(temp))File.Delete(temp);}
    }
}
