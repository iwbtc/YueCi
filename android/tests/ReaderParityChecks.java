package cn.yueci.editor;

import cn.yueci.editor.Detector.Point;
import java.nio.ByteBuffer;
import java.util.Arrays;
import java.util.Collections;

// Mirror the Windows CounterChecks and ResultPanelChecks without recording
// fixtures. Also exercise lazy pixel reads from Android's padded Y plane.
final class ReaderParityChecks {
    private final Detector d;
    private ReaderParityChecks(float[] model){d=new Detector(model);}

    private void box(int x,int y,int width,int height,int color){
        for(int row=y;row<y+height;row++)
            Arrays.fill(d.pixel,row*Detector.WIDTH+x,row*Detector.WIDTH+x+width,color);
    }
    private void one(int x,int ink){
        box(x+8,23,2,18,ink);
        box(x+4,26,4,2,ink);
        box(x+6,24,2,2,ink);
    }
    private void count(int expected,String message){
        int actual=d.read().count;
        DetectionChecks.check(actual==expected,message+" (expected "+expected+", got "+actual+")");
    }
    private void counters()throws Exception{
        box(26,20,24,28,255);
        box(29,33,4,4,0);
        box(44,33,4,4,0);
        one(66,255);
        box(88,23,9,18,255);
        count(1,"ignore a bright tile adjoining the last digit");

        box(66,20,98,24,180);
        one(66,255);
        one(82,255);
        count(11,"separate white strokes from light scenery");
        box(66,20,98,24,0);
        one(66,255);
        one(82,182);
        count(11,"retain a softened digit on a dark background");
        for(int x:new int[]{82,99,116,132,148})one(x,255);
        count(111111,"read through the sixth death digit");

        box(26,20,24,10,100);
        count(-1,"an obscured skull alone is insufficient");
        box(26,70,24,26,255);
        box(36,79,4,4,0);
        box(36,91,4,4,0);
        count(111111,"recover an obscured skull above the timer");
        int pitch=1280*2+17,origin=13;
        ByteBuffer data=ByteBuffer.allocate(origin+pitch*800);
        for(int i=0;i<d.pixel.length;i++)
            data.put(origin+i/Detector.WIDTH*pitch+i%Detector.WIDTH*2,(byte)(16+d.pixel[i]*219/255));
        Detector probe=new Detector(d.model);
        DetectionChecks.check(probe.readPlane(data,origin,pitch,2,1280,800,1).count==111111,
                "read the full chin and timer through the phone's Y plane");
        box(36,44,4,4,0);
        count(0,"a timer below an unrelated icon still means zero deaths");
        for(int y=44;y<48;y++)for(int x=36;x<40;x++)data.put(origin+y*pitch+2*x,(byte)16);
        DetectionChecks.check(probe.readPlane(data,origin,pitch,2,1280,800,1).count==0,
                "a previous skull must not leak into the next Y plane");

        box(26,20,24,10,255);
        box(66,20,98,24,0);
        one(66,255);
        for(int x:new int[]{82,99}){
            for(int i=3;i<=21;i++){
                int inset=Math.max(0,Math.abs(i-12)-5);
                box(x+3+inset/2,20+i,2,1,255);
                box(x+13-inset/2,20+i,2,1,255);
            }
            box(x+5,22,8,2,255);
            box(x+5,40,8,2,255);
        }
        box(120,23,8,5,255);
        count(100,"a zero is not the slash in a challenge counter");
    }

    private void leaderboard(){
        Point trophy=new Point(151,7.68,6.36);
        Point rating=Detector.MISS.withResult(true);
        for(int hits:new int[]{0,1,9,24}){
            Detector scan=new Detector(d.model);
            for(int i=0;i<190;i++)scan.frames.add(new Point(151,.1*i,8));
            scan.frames.add(new Point(151,-1,8));
            scan.frames.addAll(Collections.nCopies(40,Detector.MISS));
            scan.frames.add(trophy);
            int first=scan.frames.size();
            DetectionChecks.check(scan.probeRating(first),"single trophy-room frame after gameplay");
            scan.frames.addAll(Collections.nCopies(hits,rating));
            scan.frames.addAll(Collections.nCopies(279-hits,Detector.MISS));
            DetectionChecks.check(scan.probeRating(first+279)==(hits==9)&&
                    !scan.probeRating(first+12*Detector.HZ),"bounded leaderboard probe for "+hits+" hits");
        }
        Detector scan=new Detector(d.model);
        scan.frames.addAll(Collections.nCopies(2,Detector.MISS));
        scan.frames.add(trophy);
        DetectionChecks.check(!scan.probeRating(3),"an unrelated HUD flicker cannot trigger a result");
        scan.frames.clear();
        scan.frames.addAll(Collections.nCopies(60,new Point(0,6,3)));
        DetectionChecks.check(!scan.beforeRating(60),"stationary level browser is not gameplay");
        scan.frames.addAll(Collections.nCopies(6,rating));
        scan.frames.add(new Point(0,6,3));
        scan.discardMenuRatings();
        DetectionChecks.check(!scan.frames.get(60).result,"short pause returning to the same attempt");
    }

    static void run(String[] args)throws Exception{
        ReaderParityChecks suite=new ReaderParityChecks(DetectionChecks.floats(args[0]));
        suite.counters();
        suite.leaderboard();
    }
}
