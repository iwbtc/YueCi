package cn.yueci.editor;

import android.media.Image;
import android.graphics.Rect;
import android.content.Context;
import java.nio.*;
import java.io.*;
import java.util.*;

final class Detector {
    static final int HZ=15;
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
    int digit(int x,int y){
        for(int h=0;h<32;h++){
            float v=model[12288+h];int j=h*384;
            for(int r=0;r<24;r++){
                int p=(r+y)*200+x;
                for(int u=0;u<16;u++)v+=model[j++]*(pixel[p+u]/255f);
            }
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
        if(tick<frames.size())return;
        if(tick>HZ*3600*24)throw new IllegalArgumentException("录屏时间戳异常");
        while(frames.size()<tick)frames.add(MISS);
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
    Point read(Image image,int mode){
        Rect rect=image.getCropRect();int w=rect.width(),h=rect.height();
        int left=0,top=0;double scale=h/800d;
        if(mode==1)left=(w-(int)(h*1.6))/2;
        if(mode==2)left=(w-h*16/9)/2;
        if(mode>=3){scale=w/(mode==3?1280d:1422.2222);top=(h-(int)(800*scale))/2;}
        if(left<0 || top<0 || left+200*scale>w || top+208*scale>h)return MISS;
        Image.Plane plane=image.getPlanes()[0];ByteBuffer buf=plane.getBuffer();
        int stride=plane.getRowStride(),step=plane.getPixelStride(),base=buf.position()+(rect.top+top)*stride+(rect.left+left)*step;
        int first=0;
        // A few rows are enough to reject frames outside the game.
        for(int y=0;y<208;y++){
            int a=base+(int)((y+.25)*scale)*stride,b=base+(int)((y+.75)*scale)*stride;
            for(int x=0;x<200;x++){
                int i=(int)((x+.25)*scale)*step,j=(int)((x+.75)*scale)*step;
                int l=((buf.get(a+i)&255)+(buf.get(a+j)&255)+(buf.get(b+i)&255)+(buf.get(b+j)&255))/4;
                pixel[first++]=Math.min(255,Math.max(0,(l-16)*255/219));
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
    int deaths,saveIndex;
    void plan(int source,boolean lastSource,double min,double pad,List<Clip> out){
        int i=0;
        while(i<frames.size()){
            if(!frames.get(i).valid()){i++;continue;}
            int s=i,end=s;
            while(i<frames.size()&&i-end<7){if(frames.get(i).valid())end=i;i++;}
            if(end-s<HZ)continue;
            int start=s,prev=-1;
            for(int k=s;k<=end;){
                int a=k,n=frames.get(k).count;
                while(k<=end&&frames.get(k).count==n)k++;
                if(n<0||k-a<2)continue;
                if(prev>=0&&n>prev&&n-prev<=5){
                    int spawn=a;
                    Point hit=frames.get(a);
                    while(spawn+1<=end && spawn<a+18 && (!frames.get(spawn).valid()||frames.get(spawn).dist(hit)<.15))spawn++;
                    if(spawn+1<=end && frames.get(spawn).dist(frames.get(spawn+1))>.75)spawn++;
                    pick(source,start,a,frames.get(spawn),false,false,min,pad,out);
                    start=spawn;deaths++;
                }
                if(prev<0 || Math.abs(n-prev)<=5 || k-a>12)prev=n;
            }
            if(start<end)pick(source,start,end+1,MISS,true,lastSource&&i>=frames.size()-HZ*3,min,pad,out);
        }
    }
    void pick(int src,int start,int end,Point next,boolean tail,boolean keepTail,double min,double pad,List<Clip> clips){
        if(end-start<min*HZ)return;
        Point origin=frames.get(start);int at=-1;
        while(saveIndex<saves.size() && Math.round(saves.get(saveIndex)*HZ)<start+4)saveIndex++;
        for(int j=saveIndex;j<saves.size();j++){
            double s=saves.get(j);
            int f=(int)Math.round(s*HZ);
            if(f>=end)break;
            if(f<start+4)continue;
            Point p=frames.get(f);
            if(!p.valid()||p.dist(origin)<=.72)continue;
            if(at<0||frames.get(at).dist(p)>.72||f-at<=3)at=f;
        }
        boolean sound=at>=0;
        if(next.valid()&&next.dist(origin)>.72){
            double best=.19;int found=-1;
            for(int i=start+5;i<end-1;i++){
                Point p=frames.get(i);double dist=p.dist(next);
                if(dist<best&&p.dist(frames.get(i+1))<.55){best=dist;found=i;}
            }
            if(found>=0 && found-start>=HZ){
                if(at>=0&&Math.abs(found-at)<HZ){
                    // Retain a nearby save chime even when the respawn coordinates led to an earlier cut.
                    at=Math.max(found,at);
                }else if(found>at){at=found;sound=false;}
            }
        }
        if(at<0&&!tail)return;
        int stop=at<0?end:Math.min(end,at+(int)Math.round(pad*HZ));
        if(stop-start<min*HZ)return;
        int move=start;while(move+1<stop&&frames.get(move).dist(origin)<.08)move++;
        if(move-start>2*HZ)start=move-4;
        if(stop-start>=min*HZ)clips.add(new Clip(src,start/(double)HZ,stop/(double)HZ,sound?"存档音":at>=0?"复活坐标":"末轮待确认",at>=0||keepTail));
    }
}
