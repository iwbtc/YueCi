package cn.yueci.editor;

import cn.yueci.editor.Detector.Point;
import java.io.*;
import java.nio.*;
import java.nio.file.*;
import java.util.*;

// Run with the same model.bin and sound.bin packaged by android/build.ps1.
// Synthetic HUD and pause cases mirror the desktop suite in tests/Program.cs.
public final class DetectionChecks {
    static Detector detector;
    static void check(boolean ok,String name){
        if(!ok)throw new AssertionError(name);
        System.out.println("PASS "+name);
    }
    static float[] floats(String file)throws Exception{
        FloatBuffer b=ByteBuffer.wrap(Files.readAllBytes(Paths.get(file))).order(ByteOrder.LITTLE_ENDIAN).asFloatBuffer();
        float[] a=new float[b.remaining()];b.get(a);return a;
    }
    static void box(int x,int y,int w,int h,int color){
        for(int i=y;i<y+h;i++)Arrays.fill(detector.pixel,i*168+x,i*168+x+w,color);
    }
    static void one(int x,int y,int color){
        box(x+8,y+3,2,18,color);box(x+4,y+6,4,2,color);box(x+6,y+4,2,2,color);
    }
    static Point hud(int counters,boolean dead,int level,boolean labels,boolean scenery){
        Arrays.fill(detector.pixel,0);
        int top=50*counters;
        for(int i=0;i<counters;i++)box(24,i*50+18,28,28,220);
        box(26,top+20,24,26,255);
        if(dead){
            box(29,top+33,4,4,0);box(44,top+33,4,4,0);
            one(66,top+20,255);one(82,top+20,255);
            if(scenery)one(99,top+20,140);
            top+=50;
        }else{
            box(36,top+29,4,4,0);box(36,top+41,4,4,0);
        }
        one(44,top+71,255);one(44,top+121,255);one(60,top+121,255);
        if(labels){
            for(int i=0;i<13;i++){
                int dx=(7*i+5)/10;
                box(22+dx,top+76+i,1,1,255);box(33-dx,top+76+i,1,1,255);
            }
            box(27,top+134,1,6,255);
        }
        for(int i=0;i<detector.pixel.length;i++)detector.pixel[i]=detector.pixel[i]*level/255;
        return detector.read();
    }
    static boolean expected(Point q,int n){return q.count==n&&q.x==1&&q.y==11&&q.dimLevel==0;}
    static Point plane(int width,int height,int left,int mode)throws IOException{
        int pitch=width+32;
        ByteBuffer data=ByteBuffer.allocate(pitch*height+12);
        for(int i=0;i<detector.pixel.length;i++)
            data.put(12+i/168*pitch+left+i%168,(byte)(16+detector.pixel[i]*219/255));
        return detector.readPlane(data,12,pitch,1,width,height,mode);
    }
    static List<Point> pause(int frames,Point menu){
        List<Point> result=new ArrayList<>();
        for(int i=0;i<180;i++){
            if(i==90)result.addAll(Collections.nCopies(frames,menu));
            result.add(new Point(1,i/30d,12));
        }
        return result;
    }
    static List<Clip> plan(List<Point> points,ScanRules rules,Double... sounds){
        List<Clip> result=new ArrayList<>();
        new Planner(points,Arrays.asList(sounds),0,rules).build(true,result);
        return result;
    }
    static boolean continuous(List<Point> points,double seconds){
        ScanRules rules=new ScanRules();rules.menuSeconds=seconds;
        List<Clip> clips=plan(points,rules);
        return clips.size()==1&&clips.get(0).start==0&&Math.abs(clips.get(0).end-points.size()/30d)<.001;
    }
    static void menus(){
        Point esc=hud(1,true,36,true,false),tab=hud(1,true,123,true,false);
        List<Point> trick=pause(60,esc);
        check(continuous(trick,2)&&!continuous(trick,0)&&continuous(trick,2),"menu duration inclusive and re-plannable");
        check(!continuous(pause(61,esc),2)&&continuous(pause(61,esc),2.1),"long pause limit");
        check(continuous(pause(150,tab),5)&&!continuous(pause(151,tab),5),"maximum duration");
        List<Point> zero=pause(20,tab);
        zero.replaceAll(q->q.valid()?new Point(0,q.x,q.y):q);
        check(continuous(zero,2),"zero deaths with a clock");
        check(!continuous(pause(20,Detector.MISS),2)&&continuous(pause(8,Detector.MISS),0),"black screen vs dropout");
        List<Point> sequence=pause(12,tab);
        sequence.addAll(120,Collections.nCopies(24,esc));
        check(continuous(sequence,2),"brief motion between two menus");
        List<Point> compressed=pause(20,tab);
        compressed.set(89,new Point(1,2.97,-1));
        compressed.set(110,new Point(1,3,-1));
        check(continuous(compressed,2),"missing Y on entry and exit, adjacent frames agree");
        compressed.set(110,new Point(1,7,-1));
        check(!continuous(compressed,2),"reject a jump on the surviving axis");
        compressed.set(110,new Point(1,-1,-1));
        check(!continuous(compressed,2),"do not invent both coordinates");
        List<Point> fade=pause(40,esc);
        for(int i=0;i<40;i++)fade.set(90+i,new Point(-1,-1,-1,20+7*Math.abs(i-20)));
        check(!continuous(fade,2),"scene fades");
        List<Point> partial=pause(24,esc);
        partial.set(98,Detector.MISS);partial.set(99,Detector.MISS);
        check(continuous(partial,2),"minor OCR losses");
        List<Point> changed=new ArrayList<>(trick);
        changed.subList(150,changed.size()).replaceAll(q->new Point(2,q.x,q.y));
        check(!continuous(changed,2),"counter changed after pause");
        changed.subList(150,changed.size()).replaceAll(q->new Point(1,q.x+5,q.y));
        check(!continuous(changed,2),"position changed after pause");
        List<Point> exit=new ArrayList<>(trick.subList(0,151));
        exit.addAll(Collections.nCopies(60,Detector.MISS));
        List<Clip> clips=plan(exit,new ScanRules());
        check(clips.size()==1&&clips.get(0).end==3,"single visible exit frame");
        ScanRules rules=new ScanRules();rules.tail=false;
        check(plan(trick,rules,4d,149/30d).isEmpty(),"ignore menu audio");
        check(plan(trick.subList(88,152),new ScanRules()).isEmpty(),"menu alone cannot create a session");
        check(plan(trick,rules,2d).size()==1,"match checkpoint");
        rules.useAudio=false;
        check(plan(trick,rules,2d).isEmpty(),"audio disabled");
        rules.useAudio=true;rules.radius=3;
        check(plan(trick,rules,2d).isEmpty(),"custom radius");
        rules.radius=.72;rules.minimum=3;
        check(plan(trick,rules,2d).isEmpty(),"custom minimum");
        List<Point> death=new ArrayList<>();
        for(int i=0;i<180;i++)death.add(new Point(i<100?0:1,i<100?i/30d:2,12));
        rules.minimum=.65;
        check(plan(death,rules).size()==1,"respawn coordinate match");
        rules.useCoords=false;
        check(plan(death,rules).isEmpty(),"coordinates disabled");
    }
    static List<Clip> earlier(List<Point> frames,Point next,Double... audio){
        List<Clip> clips=new ArrayList<>();
        ScanRules rules=new ScanRules();rules.tail=false;
        new Planner(frames,Arrays.asList(audio),2,rules).build(false,clips,next);
        return clips;
    }
    static void endings(){
        List<Point> run=pause(0,Detector.MISS);
        Point landing=new Point(1,11.52,8.29),win=new Point(-1,-1,-1,0,true);
        List<Point> next=new ArrayList<>(Collections.nCopies(14,Detector.MISS));
        next.add(new Point(2,1,2));next.addAll(Collections.nCopies(4,landing));
        check(Planner.firstPosition(next)==landing&&Planner.firstPosition(next.subList(0,17))==null,
                "next recording begins at first stable HUD");
        List<Point> resumed=new ArrayList<>(run);
        resumed.addAll(Collections.nCopies(10,landing));
        resumed.addAll(Collections.nCopies(60,Detector.MISS));
        List<Clip> clips=earlier(resumed,Planner.firstPosition(next),2d);
        check(clips.size()==1&&clips.get(0).keep&&clips.get(0).source==2&&clips.get(0).why.equals("跨录屏接续")&&
                clips.get(0).end==190/30d,"continue past earlier save through matching start");
        check(earlier(resumed,new Point(2,landing.x,landing.y)).isEmpty()&&earlier(resumed,new Point(1,4,7)).isEmpty(),
                "different counter or coordinates cannot confirm continuation");
        List<Point> warp=new ArrayList<>(run);
        for(int i=0;i<18;i++)warp.add(new Point(-1,-1,-1,161-8*i));
        warp.addAll(Collections.nCopies(22,Detector.MISS));
        List<Point> room=new ArrayList<>(warp);
        room.addAll(Collections.nCopies(25,landing));
        room.addAll(Collections.nCopies(99,Detector.MISS));
        clips=earlier(room,null,2d);
        check(clips.size()==1&&clips.get(0).keep&&clips.get(0).why.equals("换房通过")&&
                clips.get(0).end==245/30d,"short landing survives one-second session filter");
        room.subList(220,245).replaceAll(q->new Point(2,q.x,q.y));
        check(earlier(room,null).isEmpty(),"death during fade cannot confirm a room transition");
        room.subList(220,245).replaceAll(q->landing);
        room.subList(180,220).replaceAll(q->new Point(-1,-1,-1,80));
        check(earlier(room,null).isEmpty(),"a dim menu alone is not a room transition");
        List<Point> finish=new ArrayList<>(warp);
        for(int i=0;i<7;i++)finish.add(new Point(1,7.68,5.01+.08*i));
        finish.addAll(Collections.nCopies(5,win));
        finish.addAll(Collections.nCopies(78,Detector.MISS));
        finish.addAll(Collections.nCopies(33,win));
        finish.addAll(Collections.nCopies(31,Detector.MISS));
        clips=earlier(finish,null);
        check(clips.size()==2&&clips.get(0).why.equals("通关界面")&&clips.get(0).start==0&&clips.get(0).end==231/30d&&
                clips.get(1).why.equals("通关结算")&&clips.get(1).start==311/30d&&clips.get(1).end==341/30d,
                "include first clear and skip intervening ranking popup");
        List<Point> direct=new ArrayList<>(run);
        direct.add(win);
        check(earlier(direct,null).isEmpty(),"single result frame ignored");
        direct.addAll(Collections.nCopies(65,win));
        clips=earlier(direct,null);
        check(clips.size()==1&&clips.get(0).keep&&clips.get(0).end==7,"direct clear holds at most one second");
        direct.addAll(Collections.nCopies(55,new Point(0,6,3)));
        clips=plan(direct,new ScanRules());
        check(clips.size()==1&&clips.get(0).end==7,"ignore stationary zero-death HUD in level list after voting");
        for(int i=1;i<=90;i++)direct.add(new Point(0,6+i/30d,3));
        clips=plan(direct,new ScanRules());
        check(clips.size()==2&&clips.get(1).end==direct.size()/30d,"keep real gameplay after voting");
        direct.addAll(Collections.nCopies(25,win));
        clips=earlier(direct,null);
        check(clips.size()==2&&clips.get(1).why.equals("通关界面"),"keep a second clear in the same recording");
        List<Point> waiting=new ArrayList<>(run);
        waiting.addAll(Collections.nCopies(9,new Point(2,6,12)));
        waiting.addAll(Collections.nCopies(4,new Point(2,52,227)));
        waiting.addAll(Collections.nCopies(30,new Point(2,6,12)));
        waiting.addAll(Collections.nCopies(36,new Point(2,0,12)));
        check(plan(waiting,new ScanRules()).isEmpty(),"OCR jump inside a frozen death does not invent a respawn");
        List<Point> delayed=new ArrayList<>(run);
        delayed.addAll(Collections.nCopies(144,new Point(2,6,12)));
        List<Point> walking=new ArrayList<>(delayed);
        delayed.addAll(Collections.nCopies(36,new Point(2,0,12)));
        check(plan(delayed,new ScanRules()).isEmpty(),"a 4.8 second wait before restarting is not a flag");
        for(int i=0;i<18;i++)walking.add(new Point(2,2-i*.1,12));
        walking.addAll(Collections.nCopies(36,new Point(2,0,12)));
        check(!plan(walking,new ScanRules()).isEmpty(),"passing the previous flag after moving is not a delayed restart");
    }
    static void audio(String path)throws Exception{
        float[] builtin=floats(path);
        check(SoundMatch.valid(builtin),"bundled save spectrum");
        List<SoundMatch.Hit> silent=new ArrayList<>();
        new SoundMatch(null,silent,builtin).push(ByteBuffer.allocate(24000),0,12000,1,false);
        check(silent.isEmpty(),"no saves in silence");
        SoundMatch.Sample sample=new SoundMatch.Sample();
        ByteBuffer pcm=ByteBuffer.allocate(48000*4).order(ByteOrder.LITTLE_ENDIAN);
        for(int i=0;i<48000;i++){
            short v=(short)(i<4800||i>13200?0:Math.sin(.000017*i*i)*21000);
            pcm.putShort(v).putShort(v);
        }
        pcm.flip();sample.push(pcm,0,48000,2,false);
        float[] shape=sample.template();
        check(SoundMatch.valid(shape)&&!SoundMatch.valid(new float[840]),"sample validation");
        List<SoundMatch.Hit> hits=new ArrayList<>();
        SoundMatch matcher=new SoundMatch(null,hits,shape);
        matcher.push(pcm,0,48000,2,false);
        check(hits.size()==1&&Math.abs(hits.get(0).time-.1)<.011&&hits.get(0).score>.98,"custom sample self-match");
        sample=new SoundMatch.Sample();
        sample.push(ByteBuffer.allocate(24000),0,12000,1,false);
        try{sample.template();throw new AssertionError("silence accepted");}
        catch(IOException expected){System.out.println("PASS silent sample rejected");}
        sample=new SoundMatch.Sample();
        sample.push(ByteBuffer.allocate(1800),0,12000,1,false);
        try{sample.template();throw new AssertionError("short sample accepted");}
        catch(IOException expected){System.out.println("PASS short sample rejected");}
        shape[1]=Float.NaN;
        check(!SoundMatch.valid(shape),"invalid sample rejection");
    }
    static void cache()throws Exception{
        File dir=Files.createTempDirectory("YueCi-Detection-").toFile();
        try{
            Detector d=new Detector(detector.model);
            d.frames.addAll(pause(60,hud(2,true,36,true,false)));
            d.hits.add(new SoundMatch.Hit(2,.761));
            ScanRules rules=new ScanRules();
            ScanStore store=new ScanStore(dir,new byte[]{1},240,rules);
            check(!store.visual.equals(store.path("frames-progress-v4-"+rules.layout+"-"+rules.fast,null)) &&
                    store.audio.equals(store.path("sound",rules.effect)),"rescan pre-2.4.11 video without discarding matching audio");
            store.store(d,false);store.store(d,true);
            d.frames.clear();d.hits.clear();
            check(store.load(d,false)&&continuous(d.frames,2)&&store.load(d,true),"cache preserves menus and audio");
            d.frames.set(239,new Point(-1,-1,-1,0,true));
            d.frames.set(238,new Point(1,5.9,12,0,false,11,1));
            d.stretched=true;
            ScanStore withResult=new ScanStore(dir,new byte[]{2},240,rules);
            withResult.store(d,false);d.frames.clear();d.stretched=false;
            check(withResult.load(d,false)&&d.frames.get(239).result&&!d.frames.get(238).result,"cache preserves result evidence");
            check(d.stretched&&d.frames.get(238).item1==11&&d.frames.get(238).item2==1,"cache preserves aspect and both item counts");
            d.selectSaves(rules);
            check(d.saves.size()==1,"default threshold");
            rules.threshold=.8;rules.menuSeconds=0;
            d.selectSaves(rules);
            ScanStore alt=new ScanStore(dir,new byte[]{1},240,rules);
            check(d.saves.isEmpty()&&store.audio.equals(alt.audio)&&store.visual.equals(alt.visual),"threshold and menu changes reuse raw detections");
            rules.layout=2;alt=new ScanStore(dir,new byte[]{1},240,rules);
            check(store.audio.equals(alt.audio)&&!store.visual.equals(alt.visual),"layout only invalidates video");
            rules.layout=0;rules.effect=new float[840];alt=new ScanStore(dir,new byte[]{1},240,rules);
            check(!store.audio.equals(alt.audio)&&store.visual.equals(alt.visual),"sample only invalidates audio");
            try(RandomAccessFile file=new RandomAccessFile(store.visual,"rw")){file.seek(30);file.write(4);}
            check(!store.load(d,false)&&d.frames.isEmpty()&&!d.stretched,"corrupt record discarded");
        }finally{
            File[] files=dir.listFiles();if(files!=null)for(File file:files)Files.delete(file.toPath());
            Files.delete(dir.toPath());
        }
    }
    static void progress(){
        ScanRules cfg=new ScanRules();cfg.tail=false;
        List<Point> flag=new ArrayList<>();
        for(int i=0;i<44;i++)flag.add(new Point(4,15.52+Math.min(i,24)*.1,i<17?1.2:-1));
        flag.addAll(Collections.nCopies(2,new Point(5,16.87,4.64)));
        flag.addAll(Collections.nCopies(6,new Point(5,17.92,-1)));
        for(int i=0;i<60;i++)flag.add(new Point(5,17.92+.05*i,2.53));
        List<Clip> c=plan(flag,cfg,.8,2.7);
        check(c.size()==2&&c.get(0).why.equals("存档音 + 坐标")&&c.get(1).start==46/30d,
                "middle flag survives a hidden Y coordinate and a short impact freeze");
        check(plan(flag,cfg).size()==1,"new spawn confirms the readable axis");
        cfg.useCoords=false;
        check(plan(flag,cfg).isEmpty(),"single-axis recovery respects the coordinate switch");
        cfg.useCoords=true;
        List<Point> button=new ArrayList<>();
        for(int i=0;i<90;i++)button.add(new Point(9,19+i*.11,4,0,false,i<65?2:3,0));
        List<Point> portal=new ArrayList<>(button);
        button.addAll(Collections.nCopies(10,new Point(10,29,4,0,false,3,0)));
        button.addAll(Collections.nCopies(30,new Point(10,19,4,0,false,3,0)));
        c=plan(button,cfg);
        check(c.size()==1&&c.get(0).why.equals("收集进度")&&c.get(0).end>2.7&&c.get(0).end<3,
                "keep movement through the switch after a pickup");
        for(int i=0;i<30;i++)portal.add(new Point(9,1.28,i*.13,0,false,3,0));
        portal.addAll(Collections.nCopies(9,new Point(10,1.28,4,0,false,3,0)));
        portal.addAll(Collections.nCopies(45,new Point(10,1.28,0,0,false,3,0)));
        c=plan(portal,cfg);
        check(c.size()==1&&c.get(0).why.equals("换房通过")&&c.get(0).end>3&&c.get(0).end<4,
                "confirm portal on new spawn without fade");
        for(int i=78;i<90;i++)portal.set(i,new Point(9,1.2,90.69,0,false,3,0));
        for(Clip clip:plan(portal,cfg))check(!clip.why.equals("换房通过"),"a single misplaced decimal is not a portal");
        List<Point> coin=new ArrayList<>();
        for(int i=0;i<18;i++)coin.add(new Point(16,1+i*.1,3,0,false,i<13?6:7,0));
        coin.addAll(Collections.nCopies(9,new Point(17,3,3,0,false,7,0)));
        coin.addAll(Collections.nCopies(30,new Point(17,1,3,0,false,7,0)));
        c=plan(coin,cfg);
        check(c.size()==1&&c.get(0).end<.65&&c.get(0).why.equals("收集进度"),"preserve short confirmed pickup");
        List<Point> last=pause(0,Detector.MISS);
        last.addAll(Collections.nCopies(9,new Point(2,6,12)));
        last.addAll(Collections.nCopies(32,new Point(2,6.7,12)));
        c=plan(last,cfg,6.1);
        check(c.size()==1&&c.get(0).why.equals("极限存档")&&c.get(0).end==179/30d&&plan(last,cfg,6.3).isEmpty(),
                "late save sound only confirms a nearby flag");
    }
    static void challenge(){
        hud(2,true,255,true,false);
        for(int y:new int[]{20,120}){
            box(66,y,101,24,0);
            int ink=y==20?255:150;
            one(66,y,ink);one(82,y,ink);one(128,y,ink);
            for(int r=3;r<=22;r++)box(99+(1630-27*r)/100,y+r,2,1,ink);
        }
        Point q=detector.read();
        check(expected(q,11)&&q.item1==11,"read the numerator of coloured challenge and collectible counters");
        ArrayList<Point> tail=new ArrayList<>();
        for(int i=0;i<116;i++)tail.add(new Point(2,i*.1,8));
        Point still=new Point(2,13,8,0,false,3,1);
        tail.addAll(Collections.nCopies(12,still));
        for(int i:new int[]{116,117,119,120,121,122})tail.set(i,still.withResult(true));
        Detector.confirmStatistics(tail);
        check(tail.get(116).item1==3&&!tail.get(117).result&&tail.get(122).result&&tail.get(122).count==-1,
                "confirm a challenge result only after three stationary matches");
        Detector.confirmStatistics(tail);
        check(tail.get(122).result,"result evidence survives cached revalidation");
    }
    static void card(int spacing,boolean menu,int w,int h,double wide,int step){
        int pitch=w*step+17;
        int origin=21;
        HudLayout hud=new HudLayout(w,h,0);
        if(!hud.set(0,0,h/800d,100,wide))throw new IllegalArgumentException();
        int width=HudLayout.even(h/2d*wide),height=h/2;
        ByteBuffer buf=ByteBuffer.allocateDirect(origin+pitch*h);
        int[] picture=new int[22500];
        Arrays.fill(picture,236);
        for(int row=0;row<6;row++){
            int mid=76+(row-3)*spacing;
            for(int y=mid-spacing/3;y<=mid+spacing/3;y++)
                Arrays.fill(picture,y*150+75-3*spacing,y*150+75+3*spacing,118);
            for(int y=mid-2;y<=mid+2;y++)for(int x=68;x<=82;x+=3)picture[y*150+x]=(row>=4||menu)?228:144;
        }
        for(int j=0;j<height;j++)for(int i=0;i<width;i++){
            int c=picture[(int)((j+.5)*150/height)*150+(int)((i+.5)*150/width)];
            buf.put(origin+((h-height)/2+j)*pitch+((w-width)/2+i)*step,(byte)(16+Math.round(c*219/255f)));
        }
        Detector.ResultScreen screen=new Detector.ResultScreen(buf,origin,pitch,step,hud);
        check(screen.matchStatistics()!=menu&&screen.match()!=menu,"card "+spacing+",menu "+menu+" "+w+"x"+h);
    }
    static void sampling(){
        for(int fps:new int[]{50,60,100,120}){
            int[] expected=new int[30],fast=new int[30];
            Arrays.fill(fast,-1);
            long prev=-1,interval=-1;
            for(int i=0;i<fps;i++){
                long pts=Math.round(i*1e6/fps),dt=prev<0?-1:pts-prev;
                int slot=VideoEngine.sampleTick(pts);
                int ref=(60*i+fps)/(2*fps);
                if(ref<30)expected[ref]=i;
                if(slot<30&&!VideoEngine.skipEarly(pts,dt,interval,1000000))fast[slot]=i;
                prev=pts;interval=dt;
            }
            check(Arrays.equals(fast,expected),"last frame in each desktop sample slot at "+fps+" fps");
        }
        check(!VideoEngine.skipEarly(60000,20000,15000,1000000)
                &&!VideoEngine.skipEarly(60000,20000,20000,80000),"scan variable and final frames");
    }
    public static void main(String[] args)throws Exception{
        detector=new Detector(floats(args[0]));
        for(int i=0;i<=2;i++){
            check(expected(hud(i,true,255,true,false),11),"death below "+i+" counters");
            check(expected(hud(i,false,255,true,false),0),"clock below "+i+" counters");
            check(hud(i,true,36,true,false).dimLevel==36&&hud(i,false,123,true,false).dimLevel==123,"dim labels below "+i+" counters");
        }
        check(hud(1,true,36,false,false).dimLevel==0,"dim icon alone");
        check(expected(hud(2,true,255,true,true),11),"dim scenery after death number");
        check(expected(plane(1280,800,0,1),11),"manual upper left");
        check(expected(plane(1600,800,160,2),11),"manual pillarbox");
        check(expected(plane(1280,960,0,3),11),"manual width fit");
        check(expected(plane(1600,800,160,0),11),"automatic pillarbox");
        for(boolean menu:new boolean[]{false,true}){
            card(16,menu,1280,800,1,1);
            card(16,menu,1280,720,10d/9,2);
            card(16,menu,1920,1080,1,1);
        }
        sampling();menus();endings();progress();challenge();audio(args[1]);cache();
        ReaderParityChecks.run(args);
        PlannerParityChecks.run();
    }
}
