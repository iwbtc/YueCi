package cn.yueci.editor;
import android.content.Context;
import java.io.IOException;
import java.util.*;
import java.nio.*;

final class SoundMatch {
    final float[] template;
    final float[] x=new float[256],y=new float[256],win=new float[256],cs=new float[128],sn=new float[128],pcm=new float[256],ring=new float[1680];
    final List<Double> hits;
    int used,frames;long step;
    double base,peak;
    SoundMatch(Context ctx,List<Double> out)throws IOException{
        hits=out;template=Detector.resource(ctx,"sound.bin",840);
        for(int i=0;i<256;i++)win[i]=(float)(.5-.5*Math.cos(2*Math.PI*i/255));
        for(int i=0;i<128;i++){cs[i]=(float)Math.cos(Math.PI*i/128);sn[i]=(float)-Math.sin(Math.PI*i/128);}
    }
    void push(ByteBuffer buf,long pts,int rate,int channels,boolean floating){
        buf.order(ByteOrder.LITTLE_ENDIAN);
        if(used==0&&frames==0)base=pts/1e6;
        int stride=channels*(floating?4:2);
        for(int at=buf.position();at+stride<=buf.limit();at+=stride){
            step+=12000;
            if(step<rate)continue;
            step-=rate;
            float value=0;
            for(int c=0;c<channels;c++)value+=floating?buf.getFloat(at+c*4)*32768:buf.getShort(at+c*2);
            pcm[used++]=value/channels;
            if(used==256){score();System.arraycopy(pcm,120,pcm,0,136);used=136;}
        }
    }
    void score(){
        Arrays.fill(y,0);
        for(int i=0;i<256;i++)x[Integer.reverse(i)>>>24]=pcm[i]*win[i];
        for(int m=1;m<256;m*=2)for(int i=0;i<256;i+=2*m)for(int j=0;j<m;j++){
            int u=i+j,v=u+m,k=j*128/m;
            float r=cs[k]*x[v]-sn[k]*y[v],b=cs[k]*y[v]+sn[k]*x[v];
            x[v]=x[u]-r;y[v]=y[u]-b;x[u]+=r;y[u]+=b;
        }
        int p=frames%15*56;float power=0;
        for(int i=0;i<56;i++){
            int k=4+2*i;
            float v=(float)(Math.sqrt(x[k]*x[k]+y[k]*y[k])+Math.sqrt(x[k+1]*x[k+1]+y[k+1]*y[k+1]))*Math.min(1,(i+2)/14f);
            power+=v*v;ring[p+i]=v;
        }
        float f=(float)(1/Math.sqrt(Math.max(1,power)));
        for(int i=0;i<56;i++)ring[p+i+840]=ring[p+i]*=f;
        if(++frames<15)return;
        float s=0;for(int i=0;i<840;i++)s+=template[i]*ring[p+56+i];
        if(s<.75*15)return;
        double t=base+(frames-15)*.01;
        if(!hits.isEmpty() && t-hits.get(hits.size()-1)<.14){
            if(s<=peak)return;hits.remove(hits.size()-1);
        }
        hits.add(t);peak=s;
    }
}
