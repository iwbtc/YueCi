using System.Runtime.InteropServices;
namespace SpikeCut;

// Overlap-save correlation with phase weighting. A common forward transform feeds all five detectors.
internal static class EffectFinder
{
    const int N=4096, Hop=N/2, Rate=12000;
    internal const int Save=4;
    internal record Hit(double Time,int Kind,float Score);
    readonly record struct C(float R,float I)
    {
        public static C operator *(C a,C b)=>new(a.R*b.R-a.I*b.I,a.R*b.I+a.I*b.R);
        public float Power=>R*R+I*I;
    }
    static readonly C[] roots=Enumerable.Range(0,Hop).Select(i=>new C((float)Math.Cos(2*Math.PI*i/N),(float)-Math.Sin(2*Math.PI*i/N))).ToArray();
    static void Transform(C[] v,bool inverse=false)
    {
        for(int i=1,j=0;i<N;i++){
            int bit=Hop;
            for(; (j&bit)!=0;bit>>=1)j^=bit;
            j|=bit;if(i<j)(v[i],v[j])=(v[j],v[i]);
        }
        for(int step=1;step<N;step*=2) {
            int stride=Hop/step;
            for(int i=0;i<N;i+=2*step)
                for(int j=i,k=0;j<i+step;j++,k+=stride){
                    var z=roots[k];if(inverse)z=new(z.R,-z.I);
                    var a=v[j];var b=v[j+step]*z;
                    v[j]=new(a.R+b.R,a.I+b.I);v[j+step]=new(a.R-b.R,a.I-b.I);
                }
        }
    }
    sealed record SampleSound(float[] Pcm,C[] Mask,float Threshold);
    static readonly float[][]? originals=ReadOriginals();
    internal static bool HasOriginals=>originals!=null;
    static float[][]? ReadOriginals()
    {
        using var stream=typeof(EffectFinder).Assembly.GetManifestResourceStream("SpikeCut.sounds.bin");
        if(stream==null)return null;
        using var r=new BinaryReader(stream);
        if(!r.ReadBytes(4).AsSpan().SequenceEqual("YCS1"u8))throw new InvalidDataException("音效包格式错误");
        float[][] sounds=new float[Save+1][];
        for(int i=0;i<sounds.Length;i++){
            int n=r.ReadInt32();
            if(n<1||n>480000)throw new InvalidDataException("音效长度无效");
            var wave=sounds[i]=new float[n];
            stream.ReadExactly(MemoryMarshal.AsBytes(wave.AsSpan()));
            if(!wave.All(float.IsFinite))throw new InvalidDataException("音效数据错误");
        }
        return sounds;
    }
    static readonly SampleSound[] bank=Load();
    internal static float[] Playback(int kind)=>bank[kind].Pcm;
    // Portable fallback for builds made without the local WAV pack.
    static float[] Chirp(int kind)
    {
        bool save=kind==Save;
        var pcm=new float[save?16800:6000];
        double phase=0;
        for(int i=0;i<pcm.Length;i++){
            double t=i/48000d,u=(double)i/pcm.Length;
            double envelope=Math.Min(t*350,1)*Math.Exp(-4*u)*Math.Min(1,30*(1-u));
            double hz=save?1240:320+kind*48+555*(1-Math.Exp(-4*u));
            phase+=2*Math.PI*hz/48000;
            pcm[i]=(float)(.4*envelope*(Math.Sin(phase)+(save?.32*Math.Sin(phase*2.12):.14*Math.Sin(phase*2))));
        }
        return pcm;
    }
    static SampleSound[] Load()
    {
        using var r=new BinaryReader(typeof(EffectFinder).Assembly.GetManifestResourceStream("SpikeCut.features.bin")!);
        var result=new List<SampleSound>();
        foreach(float threshold in new[]{.255f,.32f,.30f,.32f,.225f}){
            var mask=new C[N];float sum=0;
            for(int i=0;i<=Hop;i++){
                // Uniformly quantized spectral weights and phase classes.
                int bin=r.ReadByte();float w=bin>>4,phase=(bin&15)*MathF.PI/8;
                mask[i]=new(w*MathF.Cos(phase),-w*MathF.Sin(phase));sum+=w;
                if(i>0&&i<Hop){mask[N-i]=new(mask[i].R,-mask[i].I);sum+=w;}
            }
            for(int i=0;i<N;i++)mask[i]=new(mask[i].R/sum,mask[i].I/sum);
            result.Add(new(originals?[result.Count]??Chirp(result.Count),mask,threshold));
        }
        return result.ToArray();
    }
    internal static List<Hit> Find(Stream input,double seconds,CancellationToken token)
    {
        var samples=new float[N];var spec=new C[N];var work=new C[N];var candidates=new List<Hit>();
        for(int start=-Hop;start<seconds*Rate;start+=Hop){
            token.ThrowIfCancellationRequested();
            Array.Copy(samples,Hop,samples,0,Hop);
            var tail=MemoryMarshal.AsBytes(samples.AsSpan(Hop));
            int got=input.ReadAtLeast(tail,tail.Length,false);tail[got..].Clear();
            if(got==0 && start<0)break;
            float peak=0;
            for(int i=0;i<N;i++){spec[i]=new(samples[i],0);peak=Math.Max(peak,Math.Abs(samples[i]));}
            if(peak<.00025f)continue;
            Transform(spec);float power=0;
            for(int i=0;i<N;i++)power=Math.Max(power,spec[i].Power);
            float floor=.003f*MathF.Sqrt(power)+.0001f;
            for(int i=0;i<N;i++){
                var x=spec[i];float k=1/(MathF.Sqrt(x.Power)+floor);
                spec[i]=new(x.R*k,x.I*k);
            }
            for(int kind=0;kind<bank.Length;kind++){
                var fx=bank[kind];
                for(int i=0;i<N;i++)work[i]=spec[i]*fx.Mask[i];
                Transform(work,true);
                for(int i=Math.Max(-start,0);i<Hop;i++){
                    float score=work[i].R;
                    if(score<fx.Threshold || (i>0 && score<work[i-1].R) || score<work[i+1].R)continue;
                    double time=(start+i)/(double)Rate;
                    if(time>=seconds)break;
                    candidates.Add(new(time,kind,score));
                }
            }
            if(got==0)break;
        }
        input.CopyTo(Stream.Null);
        // Different jump templates share partial waveforms. A jump may coincide with a save.
        var result=new List<Hit>();
        foreach(var group in candidates.GroupBy(h=>h.Kind==Save)){
            var accepted=new List<Hit>();
            foreach(var h in group.OrderBy(h=>h.Time)){
                if(accepted.Count>0 && h.Time-accepted[^1].Time<(group.Key?.09:.105)){
                    if(h.Score>accepted[^1].Score)accepted[^1]=h;
                } else accepted.Add(h);
            }
            result.AddRange(accepted);
        }
        return result.OrderBy(h=>h.Time).ToList();
    }
}
