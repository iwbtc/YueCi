package cn.yueci.editor;

import java.nio.*;
import java.util.*;

public final class ExportChecks {
    static void check(boolean ok,String message){
        if(!ok)throw new AssertionError(message);
        System.out.println("PASS "+message);
    }
    static void size(int w,int h,int limit,int x,int y){
        int[] out=ExportPlan.size(w,h,limit,2,2);
        check(out[0]==x&&out[1]==y,w+"x"+h+" limit "+limit+" -> "+x+"x"+y);
    }
    static void timing(){
        long micros=0;
        for(int i=0;i<108000;i++){
            Clip c=new Clip(0,i/30d,(i+1)/30d,"",true);
            micros+=Mixer.length(c);
        }
        check(micros==3_600_000_000L,"one hour of adjacent 30 Hz cuts");
        for(int rate:new int[]{24,25,30,50,60,48000}){
            long frames=ExportPlan.frame(micros,rate);
            check(frames==rate*3600L&&ExportPlan.time(frames,rate)==micros,"one-hour clock at "+rate+" Hz");
        }
        long ticks=0;
        for(int i=0;i<30000;i++){
            long t=Math.round(i*1_001_000_000d/30000);
            long next=ExportPlan.frame(t,30000d/1001);
            if(next!=i)throw new AssertionError("fractional fps");
            ticks=next+1;
        }
        check(ticks==30000,"fractional frame rate");
    }
    static void audio()throws Exception{
        // Simulate short AAC decode buffers at 44.1 kHz. The clip
        // starts halfway through one buffer and ends halfway through another.
        long cursor=0;
        int[] seen={0};
        ByteBuffer mono=ByteBuffer.allocate(2052).order(ByteOrder.LITTLE_ENDIAN);
        for(int i=0;i<1024;i++)mono.putShort(4+i*2,(short)16384);
        for(int i=0;i<44100*2;i+=1024){
            long pts=Math.round(i*1_000_000d/44100)-50321;
            cursor=Mixer.originalBlock(mono,4,2048,44100,1,2,pts,cursor,48000,(l,r)->{
                int k=seen[0]++;
                if(l!=r||k>=240&&k<=47712&&l!=.5f||k==0&&l!=0)throw new AssertionError("mono sample "+k);
            });
        }
        check(cursor==48000&&seen[0]==48000,"44.1 kHz mono clipping, resampling and fade");
        ByteBuffer stereo=ByteBuffer.allocate(480*8).order(ByteOrder.LITTLE_ENDIAN);
        for(int i=0;i<480;i++)stereo.putFloat(.25f).putFloat(-.75f);
        seen[0]=0;
        Mixer.Stereo output=(l,r)->{
            if(seen[0]++<480){
                if(l!=0||r!=0)throw new AssertionError("gap");
            }else if(l!=.25f||r!=-.75f)throw new AssertionError("stereo");
        };
        cursor=Mixer.originalBlock(stereo,0,stereo.capacity(),48000,2,4,10000,0,4800,output);
        cursor=Mixer.originalBlock(stereo,0,stereo.capacity(),48000,2,4,15000,cursor,4800,output);
        check(cursor==1200&&seen[0]==1200,"float stereo gaps and overlaps");
    }
    public static void main(String[] args)throws Exception{
        size(1280,800,800,1280,800);size(1920,1080,800,1280,720);
        size(3840,2160,1080,1920,1080);size(1280,720,2160,1280,720);
        size(1440,900,0,1440,900);size(1919,1079,0,1918,1078);
        size(2560,1440,540,960,540);
        check(ExportPlan.displayHeight(2560,1440,false)==1440 &&
                ExportPlan.displayHeight(2560,1440,true)==1600,"only a compressed HUD restores 16:10");
        size(2560,ExportPlan.displayHeight(2560,1440,true),800,1280,800);
        int small=ExportPlan.bitrate(1280,800,30,0),mid=ExportPlan.bitrate(1280,800,30,1);
        check(small<mid&&mid<ExportPlan.bitrate(1280,800,30,2),"quality changes H.264 bitrate");
        Set<String> names=new TreeSet<>(String.CASE_INSENSITIVE_ORDER);
        names.add("越刺.MP4");names.add("越刺 (2).mp4");
        check("越刺 (3).mp4".equals(ExportPlan.uniqueName("越刺.mp4",names)),"existing names preserved");
        timing();audio();
    }
}
