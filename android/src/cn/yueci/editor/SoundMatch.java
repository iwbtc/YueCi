package cn.yueci.editor;

import android.content.Context;
import java.io.IOException;
import java.util.*;
import java.nio.*;

// Common mono, 12 kHz input for matching and importing a custom sample.
// Average over each output interval instead of taking only every fourth
// sample. Preserve fractional phase when the decoder returns 44.1 kHz.
abstract class Mono12k {
    int rate,phase;
    double sum;
    long next=Long.MIN_VALUE;
    void push(ByteBuffer buf,long pts,int hz,int channels,boolean floating)throws IOException{
        if(hz<1000||hz>768000||channels<1||channels>64)throw new IOException("音频参数无效");
        long now=Math.round(pts*.012);
        if(hz!=rate||Math.abs(now-next)>120){
            rate=hz;next=now;phase=0;sum=0;reset();
        }
        buf.order(ByteOrder.LITTLE_ENDIAN);
        int stride=channels*(floating?4:2);
        for(int at=buf.position();at+stride<=buf.limit();at+=stride){
            float value=0;
            for(int c=0;c<channels;c++)value+=floating?buf.getFloat(at+c*4)*32768:buf.getShort(at+c*2);
            value=Math.max(-32768,Math.min(32767,value/channels));
            int remainder=12000;
            while(remainder>0){
                int part=Math.min(remainder,rate-phase);
                sum+=part*(double)value;
                phase+=part;remainder-=part;
                if(phase==rate){
                    accept((float)(sum/rate),next++);
                    phase=0;sum=0;
                }
            }
        }
    }
    void reset(){}
    abstract void accept(float value,long time);
}

final class SoundMatch extends Mono12k {
    static final int WIDTH=15,BANDS=56,SIZE=WIDTH*BANDS;
    static final class Hit {
        final double time,score;
        Hit(double time,double score){this.time=time;this.score=score;}
    }
    static boolean valid(float[] shape){
        if(shape==null||shape.length!=SIZE)return false;
        double power=0;
        for(float v:shape){
            if(!Float.isFinite(v)||v<0||v>WIDTH/4f+.001f)return false;
            power+=(double)v*v;
        }
        return power>=WIDTH-.01&&power<=WIDTH*WIDTH/4d+.01;
    }
    static final class Sample extends Mono12k {
        final float[] audio=new float[120000+2400];
        int length;
        @Override void accept(float value,long time){
            if(length<120000)audio[length++]=value;
        }
        float[] template()throws IOException{
            if(length<960)throw new IOException("请提供至少 0.08 秒的单独存档音效。");
            float max=0;
            for(int i=0;i<length;i++)max=Math.max(max,Math.abs(audio[i]));
            if(!(max>=2))throw new IOException("自定义音效中未检测到声音。");
            int first=0;
            while(first<length&&Math.abs(audio[first])<max*.1)first++;
            float[] shape=new float[SIZE];
            Spectrum fft=new Spectrum();
            for(int i=0;i<WIDTH;i++)fft.compute(audio,first+i*120,shape,i*BANDS);
            double power=0;
            for(float v:shape)power+=(double)v*v;
            if(power<4)throw new IOException("音效过短，无法建立识别样本。");
            for(int i=0;i<SIZE;i++)shape[i]*=(float)(WIDTH/power);
            if(!valid(shape))throw new IOException("无法建立存档音效识别样本，请选择其他音效。");
            return shape;
        }
    }
    static final class Spectrum {
        final float[] x=new float[256],y=new float[256],win=new float[256],cs=new float[128],sn=new float[128];
        Spectrum(){
            for(int i=0;i<256;i++)win[i]=(float)(.5-.5*Math.cos(2*Math.PI*i/255));
            for(int i=0;i<128;i++){cs[i]=(float)Math.cos(Math.PI*i/128);sn[i]=(float)-Math.sin(Math.PI*i/128);}
        }
        void compute(float[] pcm,int start,float[] dest,int p){
            Arrays.fill(y,0);
            for(int i=0;i<256;i++)x[Integer.reverse(i)>>>24]=pcm[start+i]*win[i];
            for(int m=1;m<256;m*=2)for(int i=0;i<256;i+=2*m)for(int j=0;j<m;j++){
                int u=i+j,v=u+m,k=j*128/m;
                float r=cs[k]*x[v]-sn[k]*y[v],b=cs[k]*y[v]+sn[k]*x[v];
                x[v]=x[u]-r;y[v]=y[u]-b;x[u]+=r;y[u]+=b;
            }
            float power=0;
            for(int i=0;i<BANDS;i++){
                int k=4+2*i;
                float v=(float)(Math.sqrt(x[k]*x[k]+y[k]*y[k])+Math.sqrt(x[k+1]*x[k+1]+y[k+1]*y[k+1]))*Math.min(1,(i+2)/14f);
                power+=v*v;dest[p+i]=v;
            }
            float f=(float)(1/Math.sqrt(Math.max(1,power)));
            for(int i=0;i<BANDS;i++)dest[p+i]*=f;
        }
    }
    final float[] template,pcm=new float[256],ring=new float[SIZE*2];
    final Spectrum fft=new Spectrum();
    final List<Hit> hits;
    int used,frames;
    SoundMatch(Context ctx,List<Hit> out,float[] effect)throws IOException{
        hits=out;
        if(effect!=null&&!valid(effect))throw new IOException("存档音效识别样本无效，请重新选择。");
        template=effect==null?Detector.resource(ctx,"sound.bin",SIZE):effect;
    }
    @Override void reset(){used=frames=0;}
    @Override void accept(float value,long time){
        pcm[used++]=value;
        if(used<256)return;
        int p=frames%WIDTH*BANDS;
        fft.compute(pcm,0,ring,p);
        System.arraycopy(ring,p,ring,p+SIZE,BANDS);
        System.arraycopy(pcm,120,pcm,0,136);
        used=136;
        if(++frames<WIDTH)return;
        float s=0;
        for(int i=0;i<SIZE;i++)s+=template[i]*ring[p+BANDS+i];
        // Keep all local peaks above the desktop floor. The user's threshold
        // is applied after loading peaks, so changing it needs no re-decode.
        if(!(s>=.62f*WIDTH))return;
        double t=(time-255-120*(WIDTH-1))/12000d;
        if(!hits.isEmpty()){
            Hit last=hits.get(hits.size()-1);
            if(t-last.time<.14-1e-8){
                if(s/WIDTH<=last.score)return;
                hits.remove(hits.size()-1);
            }
        }
        hits.add(new Hit(t,s/WIDTH));
    }
}
