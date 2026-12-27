using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using SpikeCut;

internal static class RecognitionChecks
{
    const int Rate=12000;
    // One 170 ms test pulse, aligned to the detector's 10 ms grid. The second
    // frequency is a controlled interferer, independent of any game assets.
    static short[] Pulse(double first,double second)
    {
        var signal=new short[Rate/2];
        for(int i=0;i<2040;i++){
            double t=Math.Tau*i/Rate;
            signal[2400+i]=(short)Math.Round(10000*(first*Math.Cos(1500*t)+second*Math.Cos(3375*t)));
        }
        return signal;
    }
    static void Wave(string file,short[] signal)
    {
        using var w=new BinaryWriter(File.Create(file));
        int bytes=signal.Length*2;
        w.Write("RIFF"u8);w.Write(36+bytes);w.Write("WAVEfmt "u8);w.Write(16);
        w.Write((short)1);w.Write((short)1);w.Write(Rate);w.Write(2*Rate);w.Write((short)2);w.Write((short)16);
        w.Write("data"u8);w.Write(bytes);w.Write(MemoryMarshal.AsBytes(signal.AsSpan()));
    }
    // Feed the live downmixer the same waveform as the file reader. Four stereo
    // frames at 48 kHz collapse to one mono sample at 12 kHz.
    static byte[] Capture(short[] mono)
    {
        var data=new byte[mono.Length*16];
        var samples=MemoryMarshal.Cast<byte,short>(data);
        for(int i=0;i<mono.Length;i++)samples.Slice(i*8,8).Fill(mono[i]);
        return data;
    }
    public static void Run(string parent,Action<bool,string> check)
    {
        string dir=Directory.CreateDirectory(Path.Combine(parent,"recognition")).FullName;
        string live=Path.Combine(dir,"live.json"),sample=Path.Combine(dir,"存档.wav");
        string audio=Path.Combine(dir,"input.wav"),video=Path.Combine(dir,"input.mkv");
        Wave(sample,Pulse(1,0));
        var first=Media.LoadSaveSample(sample,default);
        Wave(sample,Pulse(0,1));
        var other=Media.LoadSaveSample(sample,default);
        check(first.IsValid&&other.IsValid&&first.Name==other.Name,"extract two different samples with the same filename");
        Wave(sample,Pulse(0,0));
        bool rejected=false;
        try{Media.LoadSaveSample(sample,default);}catch(InvalidDataException){rejected=true;}
        check(rejected,"reject a silent save sample");

        var rules=new Settings(Threshold:.72,Radius:.86,Pad:.42,Minimum:.95,Tail:false,UseAudio:true,UseCoords:false);
        var profile=new CutProfile(rules,Layout:3,Fast:false,Cache:false,Effect:first);
        profile.Save(live);
        File.Delete(sample);
        var restored=CutProfile.Load(live,out var warning);
        check(warning==null&&restored is {Layout:3,Fast:false,Cache:false,Effect:{IsValid:true}}&&
            restored.Rules==rules&&restored.Effect.Name==first.Name&&restored.Effect.Shape.SequenceEqual(first.Shape),
            "reload all rules and the exact recognition template after removing the source file");

        var noisy=Pulse(1,.75);
        Wave(audio,noisy);
        Media.Command(["-f","lavfi","-i","color=black:size=320x200:rate=50:duration=0.5","-i",audio,
            "-c:v","libx264","-preset","ultrafast","-c:a","copy",video],default);
        var movie=Media.Probe(video,default);
        var key=ScanCache.Key(movie,"sound",first);
        check(key!=null&&key==ScanCache.Key(movie,"sound",restored.Effect)&&
            key!=ScanCache.Key(movie,"sound",other)&&key!=ScanCache.Key(movie,"sound"),
            "audio cache fingerprints the spectrum, not a filename or path");
        var matches=Media.MatchAudio(movie,restored.Effect,default,false);
        check(matches.Count==1&&matches[0].Item2 is >.76 and <.85&&
            Media.MatchAudio(movie,null,default,false).Count==0&&Media.MatchAudio(movie,other,default,false).Count==0,
            "only the saved custom template recognizes the mixed signal on import");

        Session Start(CutProfile p)=>new(new Options(dir,Layout:1,Tail:true),_=>{},profile:p);
        var pcm=Capture(noisy);
        var recording=Start(restored);
        recording.ReadSound(pcm,0);
        check(recording.Rules==rules&&recording.LayoutMode==3&&recording.SoundHits==1,
            "live recording uses shared rules and the restored template over legacy defaults");
        var strict=Start(restored with{Rules=rules with{Threshold=.93}});
        strict.ReadSound(pcm,0);
        check(strict.SoundHits==0,"live matching honors a stricter custom threshold");
        var disabled=Start(restored with{Rules=rules with{UseAudio=false}});
        disabled.ReadSound(pcm,0);
        check(disabled.SoundHits==0&&File.ReadAllBytes(Path.Combine(disabled.Folder,"v000000.pcm")).SequenceEqual(pcm),
            "turning off save matching still records all original audio");
        var crossing=Start(restored);
        var block=new short[8*Rate];
        noisy.CopyTo(block,4*Rate-2400-960);
        crossing.ReadSound(Capture(block[..(4*Rate)]),0);
        crossing.ReadSound(Capture(block[(4*Rate)..]),1);
        check(crossing.SoundHits==1,"a custom save spanning two capture blocks is counted once");

        File.WriteAllBytes(CutProfile.FileFor(live),JsonSerializer.SerializeToUtf8Bytes(
            restored with{Effect=new SaveSample("invalid.wav",[1f,2f])}));
        var fallback=CutProfile.Load(live,out warning);
        check(warning!=null&&fallback.Effect==null&&fallback.Rules==rules,"bad template falls back without losing other settings");
        var builtin=Start(fallback);
        builtin.ReadSound(pcm,0);
        check(builtin.SoundHits==0,"built-in detector ignores the custom signal in live mode");
        if(EffectFinder.HasOriginals){
            // Playback returns the bundled PCM array only. No audio device or external file is used.
            var save=EffectFinder.Playback(EffectFinder.Save);
            var stereo=new short[save.Length*2];
            for(int i=0;i<save.Length;i++)stereo[2*i]=stereo[2*i+1]=(short)(save[i]*30000);
            builtin.ReadSound(MemoryMarshal.AsBytes(stereo.AsSpan()).ToArray(),1);
            check(builtin.SoundHits>0,"restored built-in detector recognizes the embedded save effect");
        }
    }
}
