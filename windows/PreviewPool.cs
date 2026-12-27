namespace SpikeCut;

// One session owns only its temporary files. Published movies may be read, never pruned.
internal sealed class PreviewPool : IDisposable
{
    internal record Stamp(string File,long Changed,double Start,double End,int Width,int Height,double Fps,bool Stretched=false);
    internal record Take(string Path,List<EffectFinder.Hit> Hits);
    readonly Dictionary<Stamp,Take> parts=[];
    readonly string folder=Path.Combine(Path.GetTempPath(),"SpikeCut","preview",Guid.NewGuid().ToString("N"));
    readonly HashSet<string> owned=[];
    public string NewFile(string extension)
    {
        Directory.CreateDirectory(folder);
        string path=Path.Combine(folder,Guid.NewGuid().ToString("N")+extension);
        owned.Add(path);
        return path;
    }
    public void Read(Stamp key,out Take? result)
    {
        if(!parts.TryGetValue(key,out result) || !File.Exists(result.Path))result=null;
    }
    public Take Store(Stamp key,string source,List<EffectFinder.Hit> hits)
    {
        string path=NewFile(".mkv");File.Move(source,path);
        return parts[key]=new Take(path,hits);
    }
    public void Prune(HashSet<Stamp> keep)
    {
        foreach(var key in parts.Keys.Where(k=>!keep.Contains(k)).ToArray()){
            Remove(parts[key].Path);parts.Remove(key);
        }
    }
    void Remove(string path)
    {
        if(!owned.Contains(path))return;
        try {File.Delete(path);owned.Remove(path);} catch(IOException){}catch(UnauthorizedAccessException){}
    }
    public void Dispose()
    {
        parts.Clear();last=null;
        foreach(var path in owned.ToArray())Remove(path);
        try{if(Directory.Exists(folder))Directory.Delete(folder);}catch(IOException){}catch(UnauthorizedAccessException){}
    }
    internal sealed record MovieMix(string Path,long Modified,ExportPreferences Settings,long MusicDate,Stamp[] Cuts,Media.MixTrack Track);
    MovieMix? last;
    static long Changed(string path)=>string.IsNullOrEmpty(path)?0:File.GetLastWriteTimeUtc(path).Ticks;
    internal static Stamp[] Fingerprint(IReadOnlyList<Movie> movies,List<Cut> clips,ExportPreferences p)
    {
        var (w,h)=p.Size(movies[0]);
        double fps=p.Rate==0?movies[0].Fps:p.Rate;
        long[] dates=movies.Select(m=>Changed(m.File)).ToArray();
        return clips.Select(c=>new Stamp(movies[c.Source].File,dates[c.Source],c.Start,c.End,w,h,fps,movies[c.Source].Stretched)).ToArray();
    }
    internal MovieMix Remember(string path,ExportPreferences p,Stamp[] key,Media.MixTrack track)
    {
        if(last!=null && last.Path!=path)Remove(last.Path);
        last=new(path,Changed(path),p,Changed(p.Music),key,track);
        return last;
    }
    public MovieMix Prepare(Movie[] movies,List<Cut> cuts,ExportPreferences p,Action<double,string> progress,CancellationToken ct)
    {
        var key=Fingerprint(movies,cuts,p);
        if(last!=null && last.Cuts.SequenceEqual(key) && File.Exists(last.Path) && last.Modified==Changed(last.Path)){
            var b=last.Settings;
            if(b.Music==p.Music && last.MusicDate==Changed(p.Music) && b.MusicVolume==p.MusicVolume &&
               b.JumpVolume==p.JumpVolume && b.SaveVolume==p.SaveVolume && b.LoopMusic==p.LoopMusic && b.Kbps==p.Kbps)
                return last;
            progress(.3,"正在更新配乐与音效…");
            var output=NewFile(".mp4");
            try { Media.RemuxPreview(last.Path,output,last.Track,p,ct); }
            catch { Remove(output);throw; }
            return Remember(output,p,key,last.Track);
        }
        Media.MixTrack? mix=null;
        var file=Media.Render(movies,cuts,NewFile(".mp4"),p,progress,ct,null,this,m=>mix=m);
        return Remember(file,p,key,mix!);
    }
}
