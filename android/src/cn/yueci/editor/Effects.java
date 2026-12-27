package cn.yueci.editor;

import java.io.*;
import java.util.*;
import android.content.Context;

// Overlap-save phase correlation. Bank order and normalization match windows/EffectFinder.cs.
final class Effects {
    static final int H=2048,N=H*2,SAVE=4;
    static final float[] LIMIT={.255f,.32f,.30f,.32f,.225f};
    static final class Cue {
        final long frame;
        final int kind;
        final float score;
        Cue(long f,int k,float s){frame=f;kind=k;score=s;}
    }
    private static volatile float[][] originals;
    static boolean hasOriginals(){return originals!=null;}
    static void init(Context context){
        if(hasOriginals())return;
        try(InputStream input=context.getAssets().open("sounds.bin")){
            readSounds(input);
        }catch(FileNotFoundException e){
            // The public build can run without local WAV files.
        }catch(IOException e){throw new IllegalStateException("音效包无法读取，请重新安装",e);}
    }
    static void readSounds(InputStream input)throws IOException{
        DataInputStream in=new DataInputStream(new BufferedInputStream(input));
        if(in.readInt()!=0x59435331)throw new IOException("音效包格式错误");
        float[][] sounds=new float[SAVE+1][];
        for(int i=0;i<sounds.length;i++){
            int n=Integer.reverseBytes(in.readInt());
            if(n<1||n>480000)throw new IOException("音效长度无效");
            byte[] data=new byte[n*4];in.readFully(data);
            java.nio.ByteBuffer.wrap(data).order(java.nio.ByteOrder.LITTLE_ENDIAN).asFloatBuffer().get(sounds[i]=new float[n]);
            for(float v:sounds[i])if(!Float.isFinite(v))throw new IOException("音效数据错误");
        }
        originals=sounds;
    }
    static float[] sound(int kind){
        if(originals!=null)return originals[kind];
        boolean save=kind==SAVE;
        float[] pcm=new float[save?16800:6000];
        double phase=0;
        for(int i=0;i<pcm.length;i++){
            double t=i/48000d,u=(double)i/pcm.length;
            double envelope=Math.min(t*350,1)*Math.exp(-4*u)*Math.min(1,30*(1-u));
            double hz=save?1240:320+kind*48+555*(1-Math.exp(-4*u));
            phase+=2*Math.PI*hz/48000;
            pcm[i]=(float)(.4*envelope*(Math.sin(phase)+(save?.32*Math.sin(phase*2.12):.14*Math.sin(phase*2))));
        }
        return pcm;
    }
    final float[][] real=new float[5][N],imag=new float[5][N];
    final float[] cs=new float[H],sn=new float[H],samples=new float[N],x=new float[N],y=new float[N],r=new float[N],b=new float[N];
    final int[] reversed=new int[N];
    final ArrayList<Cue> candidates=new ArrayList<>();
    Effects(Context ctx)throws IOException{
        for(int i=0;i<N;i++)reversed[i]=Integer.reverse(i)>>>20;
        for(int i=0;i<H;i++){cs[i]=(float)Math.cos(Math.PI*i/H);sn[i]=(float)-Math.sin(Math.PI*i/H);}
        try(DataInputStream in=new DataInputStream(new BufferedInputStream(ctx.getAssets().open("features.bin")))){
            for(int k=0;k<5;k++){
                float sum=0;
                for(int i=0;i<=H;i++){
                    int v=in.readUnsignedByte();float w=v>>4;double phase=(v&15)*Math.PI/8;
                    real[k][i]=(float)(w*Math.cos(phase));imag[k][i]=(float)(-w*Math.sin(phase));sum+=w;
                    if(i>0&&i<H){real[k][N-i]=real[k][i];imag[k][N-i]=-imag[k][i];sum+=w;}
                }
                for(int i=0;i<N;i++){real[k][i]/=sum;imag[k][i]/=sum;}
            }
        }
    }
    void fft(float[] u,float[] v,boolean inverse){
        for(int m=1;m<N;m*=2)for(int i=0;i<N;i+=2*m){
            for(int j=i,k=0;j<i+m;j++,k+=H/m){
                int q=j+m;
                float a=cs[k],b=inverse?-sn[k]:sn[k];
                float re=a*u[q]-b*v[q],im=a*v[q]+b*u[q];
                u[q]=u[j]-re;v[q]=v[j]-im;u[j]+=re;v[j]+=im;
            }
        }
    }
    int used,base;
    void reset(){
        Arrays.fill(samples,0);used=0;base=-H;candidates.clear();
    }
    void push(float value){
        samples[H+used++]=value;
        if(used==H){
            analyze();System.arraycopy(samples,H,samples,0,H);
            used=0;base+=H;
        }
    }
    void analyze(){
        if(base<0)return;
        float peak=0;
        for(int i=0;i<N;i++){x[reversed[i]]=samples[i];peak=Math.max(peak,Math.abs(samples[i]));}
        if(peak<.00025f)return;
        Arrays.fill(y,0);fft(x,y,false);
        float max=0;
        for(int i=0;i<N;i++)max=Math.max(max,x[i]*x[i]+y[i]*y[i]);
        float floor=.003f*(float)Math.sqrt(max)+.0001f;
        for(int i=0;i<N;i++){
            float a=1/((float)Math.sqrt(x[i]*x[i]+y[i]*y[i])+floor);
            x[i]*=a;y[i]*=a;
        }
        for(int k=0;k<5;k++){
            for(int i=0;i<N;i++){
                int j=reversed[i];
                r[j]=x[i]*real[k][i]-y[i]*imag[k][i];
                b[j]=x[i]*imag[k][i]+y[i]*real[k][i];
            }
            fft(r,b,true);
            for(int i=0;i<H;i++)if(r[i]>=LIMIT[k]&&(i==0||r[i]>=r[i-1])&&r[i]>=r[i+1])
                candidates.add(new Cue((long)(base+i)*4,k,r[i]));
        }
    }
    void finish(long offset,long length,List<Cue> output){
        int need=H+(used==0?0:H-used);
        for(int i=0;i<need;i++)push(0);
        candidates.sort(Comparator.comparingLong(c->c.frame));
        Cue[] last=new Cue[2];
        for(Cue c:candidates){
            if(c.frame>=length)break;
            int j=c.kind==SAVE?1:0;
            Cue prev=last[j];
            if(prev!=null&&c.frame-prev.frame<(j==1?4320:5040)){
                if(c.score>prev.score)last[j]=c;
            }else{
                if(prev!=null)output.add(new Cue(prev.frame+offset,prev.kind,prev.score));
                last[j]=c;
            }
        }
        for(Cue c:last)if(c!=null)output.add(new Cue(c.frame+offset,c.kind,c.score));
    }
}
