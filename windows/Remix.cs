using System.Runtime.InteropServices;
namespace SpikeCut;
static partial class Media
{
    internal static double TakeLength(Cut c,double fps)=>Math.Max(1,Math.Round(c.Length*fps))/fps;
    static void Tap(List<string> args,double seconds)
    {
        // Reuse the input and read a little past the cut so the final save is recognizable.
        args.AddRange(["-map","0:a:0","-vn","-t",Num(seconds+.22),"-af","aresample=12000:async=1:first_pts=0","-ac","1","-ar","12000","-f","f32le","pipe:1"]);
    }
    internal static void CheckSong(ExportPreferences p,CancellationToken ct)
    {
        if(!p.Remix || p.Music.Length==0 || p.MusicVolume==0)return;
        if(!File.Exists(p.Music))throw new InvalidDataException("选定的配乐文件已移动或不存在，请在「设置 → 声音与配乐」中重新选择。");
        try {
            int bytes=Pipe(["-i",p.Music,"-map","0:a:0","-vn","-t","0.25","-ac","1","-ar","12000","-f","s16le","-"],s=>{using var b=new MemoryStream();s.CopyTo(b);return (int)b.Length;},ct);
            if(bytes<2400)throw new InvalidDataException();
        } catch(InvalidDataException ex){throw new InvalidDataException("配乐无法解码或短于 0.1 秒，请换一个本地音频文件。",ex);}
    }

    internal sealed class MixTrack(ExportPreferences p)
    {
        const int Rate=48000;
        readonly List<EffectFinder.Hit> cues=[];
        public IReadOnlyList<EffectFinder.Hit> Events=>cues;
        public double Seconds { get; private set; }
        public string Counts=>$"跳跃 {cues.Count(c=>c.Kind!=EffectFinder.Save)} 次　·　存档 {cues.Count(c=>c.Kind==EffectFinder.Save)} 次";
        public void Append(double duration,List<EffectFinder.Hit> events)
        {
            foreach(var hit in events)
                if(hit.Time<duration)cues.Add(hit with { Time=Seconds+hit.Time });
            Seconds+=duration;
        }
        // Write only the clean effects bus. Never send decoded recording audio into the final mix.
        public void Write(string path,CancellationToken token)
        {
            if(!cues.Any(c=>c.Kind==EffectFinder.Save?p.SaveVolume>0:p.JumpVolume>0)
                && (p.Music.Length==0 || p.MusicVolume==0))
                throw new InvalidDataException("没有可播放的音效或配乐。请检查录屏音轨、音量或选择背景音乐。");
            using var file=File.Create(path);
            float[] block=new float[Rate];
            int first=0;
            long End(EffectFinder.Hit hit)=>(long)Math.Round(hit.Time*Rate)+EffectFinder.Playback(hit.Kind).Length;
            long total=(long)Math.Round(Seconds*Rate);
            for(long pos=0;pos<total;pos+=Rate){
                token.ThrowIfCancellationRequested();
                int count=(int)Math.Min(Rate,total-pos); Array.Clear(block);
                while(first<cues.Count && End(cues[first])<=pos)first++;
                for(int i=first;i<cues.Count;i++){
                    var hit=cues[i]; long offset=(long)Math.Round(hit.Time*Rate)-pos;
                    if(offset>=count)break;
                    var wave=EffectFinder.Playback(hit.Kind);
                    float gain=(hit.Kind==EffectFinder.Save?p.SaveVolume:p.JumpVolume)*.01f;
                    for(int k=(int)Math.Max(0,-offset);k<wave.Length && k+offset<count;k++)
                        block[k+(int)offset]+=gain*wave[k];
                }
                file.Write(MemoryMarshal.AsBytes(block.AsSpan(0,count)));
            }
        }
        public void Route(List<string> args,string path,bool video,bool preview)
        {
            var fx=video?1:0;string length=Num(Seconds);
            args.AddRange(["-f","f32le","-ar","48000","-ac","1","-i",path]);
            bool song=p.Music.Length>0 && p.MusicVolume>0;
            string graph=$"[{fx}:a:0]pan=stereo|c0=c0|c1=c0[fx];";
            if(song){
                if(p.LoopMusic)args.AddRange(["-stream_loop","-1"]);
                args.AddRange(["-i",p.Music]);
                double fade=Math.Min(preview?.18:1.2,Seconds*.35);
                graph+=$"[{fx+1}:a:0]aresample=48000,aformat=channel_layouts=stereo,asetpts=N/SR/TB,apad,atrim=duration={length},volume={Num(p.MusicVolume*.01)},afade=t=in:d={Num(Math.Min(.08,Seconds*.08))},afade=t=out:st={Num(Seconds-fade)}:d={Num(fade)}[music];[fx][music]amix=inputs=2:duration=first:normalize=0,";
            }else graph+="[fx]";
            graph+=$"alimiter=limit=0.94:attack=5:release=60:level=0:latency=1,afade=t=out:st={Num(Math.Max(0,Seconds-.012))}:d=0.012[mix]";
            args.AddRange(["-filter_complex",graph]);
            if(video)args.AddRange(["-map","0:v:0"]);
            args.AddRange(["-map","[mix]","-t",length]);
        }
    }
    internal static void RemuxPreview(string video,string destination,MixTrack previous,ExportPreferences p,CancellationToken ct)
    {
        CheckSong(p,ct);
        string bus=destination+".f32";
        try{
            var track=new MixTrack(p);
            track.Append(previous.Seconds,previous.Events.ToList());
            track.Write(bus,ct);
            List<string> args=["-i",video];
            track.Route(args,bus,true,false);
            args.AddRange(["-c:v","copy","-c:a","aac","-b:a",p.Kbps+"k","-movflags","+faststart",destination]);
            Run(args,ct);
        } finally {File.Delete(bus);}
    }
    internal static (byte[] Wav,string Counts,double Seconds) PreviewRemix(Movie[] videos,List<Cut> cuts,ExportPreferences p,CancellationToken ct)
    {
        CheckSong(p,ct);
        double fps=p.Rate==0?videos[0].Fps:p.Rate;
        var track=new MixTrack(p);
        foreach(var cut in cuts){
            if(track.Seconds>=11.99999)break;
            var movie=videos[cut.Source];
            double length=Math.Min(12-track.Seconds,TakeLength(cut,fps));
            List<EffectFinder.Hit> found=[];
            if(movie.Audio){
                List<string> input=["-ss",Num(cut.Start),"-i",movie.File];
                Tap(input,length);
                found=Pipe(input,s=>EffectFinder.Find(s,Math.Min(length,cut.Length),ct),ct);
            }
            track.Append(length,found);
        }
        string path=Path.Combine(Path.GetTempPath(),"spikecut_"+Guid.NewGuid().ToString("N")+".f32");
        try {
            track.Write(path,ct);
            List<string> args=[];track.Route(args,path,false,true);
            args.AddRange(["-f","s16le","-ar","48000","-ac","2","-"]);
            var wav=Pipe(args,s=>{
                using var m=new MemoryStream();m.Position=44;s.CopyTo(m);int size=(int)m.Length;m.Position=0;
                using var w=new BinaryWriter(m);
                w.Write("RIFF"u8);w.Write(size-8);w.Write("WAVEfmt "u8);w.Write(16);w.Write((short)1);w.Write((short)2);
                w.Write(48000);w.Write(192000);w.Write((short)4);w.Write((short)16);w.Write("data"u8);w.Write(size-44);return m.ToArray();
            },ct);
            return (wav,track.Counts,track.Seconds);
        }finally{File.Delete(path);}
    }
}
