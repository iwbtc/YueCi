package cn.yueci.editor;

import android.media.Image;
import android.graphics.Rect;
import android.content.Context;
import java.nio.*;
import java.io.*;
import java.util.*;

final class Detector {
    static final int HZ=30;
    final float[] model;
    final int[] pixel=new int[200*208];
    final float[] hidden=new float[32];
    static final class Point {
        final int count; final double x,y;
        Point(int n,double x,double y){this.count=n;this.x=x;this.y=y;}
        boolean valid(){return x>=0 && y>=0;}
        double dist(Point b){return valid()&&b.valid()?Math.hypot(x-b.x,y-b.y):1e4;}
    }
    static final Point MISS=new Point(-1,-1,-1);
    final ArrayList<Point> frames=new ArrayList<>();
    final ArrayList<Double> saves=new ArrayList<>();
    static float[] resource(Context context,String name,int length)throws IOException{
        byte[] bytes=new byte[length*4];
        try(DataInputStream in=new DataInputStream(context.getAssets().open(name))){in.readFully(bytes);}
        float[] a=new float[length];ByteBuffer.wrap(bytes).order(ByteOrder.LITTLE_ENDIAN).asFloatBuffer().get(a);return a;
    }
    Detector(Context ctx)throws IOException{model=resource(ctx,"model.bin",12716);}
    final float[] input=new float[384];
    int digit(int x,int y){
        int z=0;
        for(int r=0;r<24;r++)for(int u=0;u<16;u++)input[z++]=pixel[(y+r)*200+x+u]*(1f/255);
        for(int h=0;h<32;h++){
            float v=model[12288+h];int j=h*384;
            for(int i=0;i<384;i++)v+=model[j++]*input[i];
            hidden[h]=Math.max(0,v);
        }
        float top=-Float.MAX_VALUE;int best=11;
        for(int n=0;n<12;n++){
            float v=model[12704+n];for(int h=0;h<32;h++)v+=model[12320+n*32+h]*hidden[h];
            if(v>top){top=v;best=n;}
        }
        return best;
    }
    double coord(int y){
        int whole=0;
        for(int i=0;i<=3;i++){
            int n=digit((int)Math.rint(44+16.5*i),y);
            if(n==11)return i==0?-1:whole;
            if(n==10){
                if(i==0)return -1;
                double out=whole,f=.1;
                for(int j=0;j<2;j++){
                    int v=digit((int)Math.rint(52.25+16.5*(i+j)),y);
                    if(v>=10)break;
                    out+=v*f;f*=.1;
                }return out;
            }
            whole=whole*10+n;
        }
        return -1;
    }
    int mean(int x,int y){
        int v=0;for(int i=y;i<y+4;i++)for(int j=x;j<x+4;j++)v+=pixel[i*200+j];return v/16;
    }
    int bestMode=-1,confidence;
    int sampleIndex;
    void frame(Image image,long timeUs){
        int tick=(int)Math.round(timeUs*HZ/1e6);
        if(tick<frames.size()-1)return;
        if(tick==frames.size()-1){
            Point old=frames.remove(tick);
            if(old.count>=0&&old.valid())confidence--;
        }
        if(tick>HZ*3600*24)throw new IllegalArgumentException("录屏时间戳异常");
        Point previous=frames.size()>0 && tick-frames.size()<12?frames.get(frames.size()-1):MISS;
        while(frames.size()<tick)frames.add(previous);
        Point v=MISS;
        if(bestMode>=0)v=read(image,bestMode);
        if(!v.valid() && (bestMode<0 || ++sampleIndex%10==0)){
            for(int i=0;i<5;i++){
                if(bestMode==i)continue;
                Point other=read(image,i);
                if(other.count>=0&&other.valid()){bestMode=i;v=other;break;}
            }
        }
        if(v.count>=0&&v.valid())confidence++;
        frames.add(v);
    }
    static final int[] gray=new int[256];
    static {for(int i=0;i<256;i++)gray[i]=Math.min(255,Math.max(0,Math.round((i-16)*255f/219)));}
    static final class Axis {
        final int[] off;int size;
        int[] index;float[] weight;
        Axis(int count){off=new int[count+1];}
        void prepare(int input){
            size=input;
            int n=off.length-1,at=0;
            if(index==null||index.length<input+2*n){index=new int[input+2*n];weight=new float[index.length];}
            double ratio=input/(double)n;
            for(int i=0;i<n;i++){
                off[i]=at;
                if(ratio<=1){
                    double center=Math.min(input-1,Math.max(0,(i+.5)*ratio-.5));
                    int p=(int)center;
                    index[at]=p;weight[at++]=(float)(1-(center-p));
                    if(center>p){index[at]=p+1;weight[at++]=(float)(center-p);}
                }else{
                    double left=i*ratio,right=(i+1)*ratio;
                    for(int j=(int)left;j<right&&j<input;j++){
                        index[at]=j;weight[at++]=(float)((Math.min(j+1,right)-Math.max(j,left))/ratio);
                    }
                }
            }
            off[n]=at;
        }
    }
    final Axis cols=new Axis(200),rows=new Axis(208);
    Point read(Image image,int mode){
        Rect rect=image.getCropRect();int w=rect.width(),h=rect.height();
        int left=0,top=0;double scale=h/800d;
        if(mode==1)left=(w-(int)(h*1.6))/2;
        if(mode==2)left=(w-h*16/9)/2;
        if(mode>=3){scale=w/(mode==3?1280d:1422.2222);top=(h-(int)(800*scale))/2;}
        if(left<0 || top<0 || left+200*scale>w || top+208*scale>h)return MISS;
        int cw=2*(int)Math.rint(100*scale),ch=2*(int)Math.rint(104*scale);
        if(left+cw>w||top+ch>h||cw<2||ch<2)return MISS;
        Image.Plane plane=image.getPlanes()[0];ByteBuffer buf=plane.getBuffer();
        int stride=plane.getRowStride(),step=plane.getPixelStride(),base=buf.position()+(rect.top+top)*stride+(rect.left+left)*step;
        boolean identity=cw==200&&ch==208;
        if(!identity&&(cw!=cols.size||ch!=rows.size)){cols.prepare(cw);rows.prepare(ch);}
        // Decode only the rows actually used by the HUD. Match the even crop and
        // resampling centers of the desktop area filter, including small recordings.
        for(int y=20;y<195;y++){
            if(y>44&&y<71||y>94&&y<121||y>144&&y<171)continue;
            int first=y*200;
            if(identity){
                int p=base+y*stride;
                for(int x=0;x<164;x++)pixel[first+x]=gray[buf.get(p+x*step)&255];
            }else{
                for(int x=0;x<164;x++){
                    float l=0;
                    for(int j=rows.off[y];j<rows.off[y+1];j++){
                        int p=base+rows.index[j]*stride;
                        float r=0;
                        for(int i=cols.off[x];i<cols.off[x+1];i++)
                            r+=cols.weight[i]*(buf.get(p+cols.index[i]*step)&255);
                        l+=rows.weight[j]*r;
                    }
                    pixel[first+x]=gray[Math.round(l)];
                }
            }
            if(y==24 && mean(30,21)+mean(40,21)<335)return MISS;
        }
        int lr=mean(29,33)+mean(44,33);
        if(lr>365 && mean(36,29)<199 && mean(36,41)<210 && mean(35,35)>185 && mean(27,25)>120)
            return new Point(0,coord(71),coord(121));
        if(lr>185 || mean(30,21)+mean(40,21)-lr<270)return MISS;
        int n=0;for(int i=0;i<6;i++){int d=digit((int)Math.rint(66+16.5*i),20);if(d>=10)break;n=n*10+d;}
        return new Point(n==0?-2:n,coord(121),coord(171));
    }
    int deaths;
    void plan(int source,boolean last,double min,double pad,List<Clip> out){
        deaths=new Planner(frames,saves,source,min,pad).build(last,out);
    }
}
