package cn.yueci.editor;

import cn.yueci.editor.Detector.Point;
import java.util.*;

// Mirror the noisy transitions in the desktop planner suite, with synthetic
// 30 Hz input only. No recording or device is required for these regressions.
final class PlannerParityChecks {
    static void check(boolean ok,String name){
        if(!ok)throw new AssertionError(name);
        System.out.println("PASS "+name);
    }
    static List<Point> approach(int count,int length){
        List<Point> a=new ArrayList<>();
        for(int i=0;i<length;i++)a.add(new Point(count,i/30d,12));
        return a;
    }
    static void hold(List<Point> a,int n,int count,double x,double y){
        a.addAll(Collections.nCopies(n,new Point(count,x,y)));
    }
    static List<Point> change(List<Point> a,int index,Point p){
        List<Point> b=new ArrayList<>(a);
        b.set(index,p);
        return b;
    }
    static List<Clip> plan(List<Point> a,Double... sounds){
        ScanRules cfg=new ScanRules();cfg.tail=false;
        List<Clip> out=new ArrayList<>();
        new Planner(a,Arrays.asList(sounds),0,cfg).build(true,out);
        return out;
    }
    static int deaths(List<Point> a){
        return new Planner(a,Collections.emptyList(),0,new ScanRules()).build(true,new ArrayList<>());
    }
    static boolean single(List<Point> a,String reason,double end){
        List<Clip> clips=plan(a);
        return clips.size()==1&&clips.get(0).why.equals(reason)&&clips.get(0).start==0&&
               (end<0||Math.abs(clips.get(0).end-end)<.04);
    }
    static List<Point> waitForFlag(int ticks){
        List<Point> path=new ArrayList<>();
        for(int i=0;i<90;i++)path.add(new Point(1,i*.04,6));
        for(int i=0;i<90;i++)path.add(new Point(1,9+i*.05,6));
        hold(path,ticks,2,13.5,6);
        hold(path,24,2,11,6);
        return path;
    }
    static boolean keptApproach(List<Point> path){
        List<Clip> clips=plan(path);
        return clips.size()==1&&clips.get(0).start==0&&clips.get(0).end==137/30d&&clips.get(0).why.equals("复活坐标");
    }
    static void walk(List<Point> path,int n,double x,double y,int len){
        for(int i=0;i<len;i++)path.add(new Point(n,x+(y-x)*i/len,4));
    }
    static List<Point> rewind(boolean back,boolean pause,boolean revisit,boolean pickup){
        List<Point> path=new ArrayList<>();
        walk(path,1,1,3,60);hold(path,15,2,1,4);walk(path,2,1,3,60);
        hold(path,12,3,1,4);walk(path,3,1,10,300);
        hold(path,12,4,9,4);walk(path,4,9,12,36);
        hold(path,12,5,9,4);walk(path,5,9,revisit?1:12,75);
        hold(path,pause?32:1,5,revisit?1:12,4);
        double dest=back?1:14;
        hold(path,12,6,dest,4);walk(path,6,dest,dest+2,45);
        hold(path,12,7,dest,4);walk(path,7,dest,dest+5,90);
        hold(path,40,8,dest+4,4);
        for(int i=0;i<path.size();i++){
            Point p=path.get(i);
            path.set(i,new Point(p.count,p.x,p.y,0,false,pickup&&i>=147+272?1:0,-1));
        }
        return path;
    }
    static void restarts(){
        for(int n:new int[]{5,10,35,36,37,130,1800,18000})
            check(keptApproach(waitForFlag(n)),"new flag without a later death after "+n+" frozen samples");
        List<Point> delayed=waitForFlag(37);
        for(int i=0;i<30;i++)delayed.add(new Point(2,11+i*.08,6));
        hold(delayed,9,3,8,4);hold(delayed,40,3,11,6);
        check(keptApproach(delayed),"a 1.23 second freeze keeps the portal approach");
        List<Point> stopped=waitForFlag(1800);
        stopped.subList(1980,stopped.size()).clear();
        List<Clip> clips=new ArrayList<>();
        new Planner(stopped,Collections.emptyList(),0,new ScanRules()).build(true,clips);
        check(clips.isEmpty(),"stop on a skull without inventing a final attempt");
        List<Point> crossed=approach(1,135);
        for(int i=0;i<45;i++)crossed.add(new Point(1,4.5-i/30d,12));
        hold(crossed,1800,2,3,12);
        check(plan(crossed).isEmpty(),"previously crossed impact point is not a flag");
        hold(crossed,30,3,0,12);
        check(plan(crossed).isEmpty(),"the next death bounds an unresolved restart");
        for(int n:new int[]{1,2,3,4,7,12,30}){
            List<Point> noisy=waitForFlag(900);
            Collections.fill(noisy.subList(410,410+n),new Point(2,10,6));
            noisy.set(300,new Point(2,-1,6));noisy.set(612,new Point(2,13.5,-1));
            noisy.set(760,new Point(2,111,6));noisy.set(879,new Point(2,13.5,60));
            check(keptApproach(noisy),"ignore a false plateau of "+n+" samples during a long freeze");
        }
        List<Point> axis=new ArrayList<>();
        for(int i=0;i<44;i++)axis.add(new Point(4,15.52+Math.min(i,24)*.1,i<17?1.2:-1));
        hold(axis,902,5,16.87,4.64);hold(axis,6,5,17.92,-1);
        for(int i=0;i<60;i++)axis.add(new Point(5,17.92+.05*i,2.53));
        check(single(axis,"复活坐标",-1),"one readable axis after a long wait");
        List<Point> portal=waitForFlag(180);
        hold(portal,900,2,11,6);hold(portal,60,2,1,6);
        check(keptApproach(portal),"a later portal cannot move a confirmed landing");
        List<Point> close=waitForFlag(130);
        Collections.fill(close.subList(180,310),new Point(2,11.54,5.88));
        check(keptApproach(close),"restart at a nearby flag after 4.33 seconds");
        List<Point> digits=waitForFlag(90);
        digits.set(180,new Point(2,11,6));digits.set(270,new Point(2,11.22,6));
        check(keptApproach(digits),"first-frame errors at impact and landing");
        List<Point> fake=waitForFlag(900);
        Collections.fill(fake.subList(370,400),new Point(2,10,6));
        fake.subList(1080,fake.size()).clear();
        check(plan(fake).isEmpty(),"a false plateau returning to the skull is not a flag");
        List<Clip> restored=plan(rewind(true,true,false,false));
        check(restored.size()==1&&restored.get(0).start>17,"drop a long wrong flag after a verified rollback");
        check(plan(rewind(false,true,false,false)).stream().anyMatch(c->c.start<6),"retain a distinct third flag");
        check(plan(rewind(true,false,false,false)).stream().anyMatch(c->c.start<6)&&
              plan(rewind(true,true,true,false)).stream().anyMatch(c->c.start<6),"walking back is not a rollback");
        check(plan(rewind(true,true,false,true)).stream().anyMatch(c->c.start<6),"protect a lasting pickup on a detour");
    }
    static void run(){
        restarts();
        List<Point> entrance=approach(6,180);
        hold(entrance,8,6,6,12);
        int[] levels={161,149,149,132,132,115,115,103,103,87,75,75,58,58,41,41,29,0,0,0,0,0,
                      23,23,39,39,55,55,67,67,84,96,96,112,112,130,130,140,140,158};
        for(int v:levels)entrance.add(new Point(-1,-1,-1,v));
        int[] blurry={77,77,78,78,74,74,7,7,7,7,7,78,7,7,7,7,74,7,7,7};
        for(int i=0;i<blurry.length;i++)entrance.add(new Point(blurry[i],i>=2&&i<=6?3:6,5.1));
        hold(entrance,34,7,6,5.1);
        double end=188/30d;
        check(single(entrance,"换房通过",end),"silent portal immediately followed by death");
        boolean survives=true;
        for(int i:new int[]{184,186,187,228,229,231}){
            Point p=entrance.get(i);
            for(Point loss:new Point[]{Detector.MISS,new Point(p.count,-1,p.y),new Point(p.count,p.x,-1)})
                survives&=single(change(entrance,i,loss),"换房通过",end);
        }
        check(survives,"silent portal with one lost axis or sample on either side");
        for(int i:new int[]{194,208,222})
            survives&=single(change(entrance,i,new Point(0,-1,-1)),"换房通过",end);
        check(survives,"a false digit does not split the fade");
        List<Point> wrong=new ArrayList<>(entrance);
        wrong.replaceAll(p->p.count==7?new Point(8,p.x,p.y):p);
        List<Point> blackout=new ArrayList<>(entrance);
        Collections.fill(blackout.subList(210,228),Detector.MISS);
        check(plan(wrong).isEmpty()&&plan(blackout).isEmpty(),"reject a count jump and a blackout without return");

        List<Point> warp=approach(1,180);
        for(int i=0;i<18;i++)warp.add(new Point(-1,-1,-1,161-8*i));
        warp.addAll(Collections.nCopies(22,Detector.MISS));
        List<Point> arrived=new ArrayList<>(warp);
        arrived.add(new Point(0,11.52,8.29));arrived.add(new Point(44,11.52,8.29));
        hold(arrived,55,2,11.52,8.29);
        List<Clip> viaSound=plan(arrived,7.1);
        check(viaSound.size()==1&&viaSound.get(0).end==6&&viaSound.get(0).why.equals("换房通过")&&
              plan(arrived).isEmpty(),"save during fade followed by one death");
        List<Point> blink=new ArrayList<>(warp);
        for(int i=0;i<56;i++)blink.add(new Point(i==0||i==4||i==5?0:1,11.52,8.29-.08*i));
        blink.set(221,new Point(-1,-1,-1,152));
        hold(blink,9,2,11.52,3.8);hold(blink,35,2,11.52,8.29);
        List<Clip> room=plan(blink);
        check(room.size()==1&&room.get(0).end==6,"ignore dim blink and two zeros on arrival");
        List<Point> flash=new ArrayList<>(warp);
        Point land=new Point(1,11.52,8.29),rating=new Point(-1,-1,-1,0,true);
        flash.set(179,new Point(1,-1,12));
        Collections.addAll(flash,land,Detector.MISS,land,land,new Point(16,11.52,8.29));
        flash.addAll(Collections.nCopies(9,rating));
        flash.addAll(Collections.nCopies(270,Detector.MISS));
        flash.addAll(Collections.nCopies(18,rating));
        List<Clip> finish=plan(flash);
        check(finish.size()==2&&finish.get(0).why.equals("通关界面")&&finish.get(0).end==233/30d&&
              finish.get(1).why.equals("通关结算")&&finish.get(1).start==505/30d,
              "fragmented trophy entry and a nine-second ranking popup");

        List<Point> comment=approach(1,180);
        comment.subList(30,130).replaceAll(p->new Point(0,p.x,p.y));
        comment.set(89,Detector.MISS);
        List<Point> raw=new ArrayList<>(comment);
        check(deaths(comment)==0&&plan(comment,5d).get(0).start==0&&raw.equals(comment),
              "clock-only occlusion never alters cached samples");
        List<Point> reset=approach(1,180);
        reset.subList(20,95).replaceAll(p->new Point(0,p.x+9,p.y));
        check(deaths(reset)==1,"real counter reset survives a position change");
        List<Point> rapid=approach(1,80);
        rapid.addAll(approach(2,5));rapid.addAll(approach(3,95));
        check(deaths(rapid)==2,"two rapid deaths stay distinct");

        List<Point> impact=approach(1,180);
        hold(impact,4,2,7,9);hold(impact,2,2,7,802);hold(impact,12,2,5,12);
        hold(impact,10,3,7,9);hold(impact,36,3,5,12);
        survives=single(impact,"复活坐标",-1);
        for(int i:new int[]{180,181,183,186,187,188,189})
            survives&=single(change(impact,i,new Point(2,impact.get(i).x,-1)),"复活坐标",-1);
        check(survives,"missing axis near an impact with two grossly misread Y values");
        check(single(change(impact,180,new Point(0,7,9)),"复活坐标",-1),
              "backdated death with an unreadable first count");
        List<Point> departure=approach(1,180);
        hold(departure,9,2,9,4);hold(departure,10,2,5,12);
        departure.add(new Point(2,4.94,120));departure.add(new Point(2,4.88,120));
        for(int i=0;i<35;i++)departure.add(new Point(2,4.8-.06*i,12));
        check(single(departure,"复活坐标",-1),"a repeated bad digit after landing cannot move the spawn");
        List<Point> route=approach(1,120);
        route.add(new Point(1,5,12));route.add(Detector.MISS);hold(route,45,1,4.7,12);
        route.add(new Point(1,5.05,12));route.add(new Point(1,5.16,12));hold(route,20,1,7,12);
        hold(route,9,2,9,4);hold(route,20,2,5,12);hold(route,9,3,8,5);hold(route,35,3,5,12);
        List<Clip> selected=plan(route);
        check(selected.size()==1&&selected.get(0).end>5.5&&selected.get(0).why.equals("复活坐标"),
              "a dropout at the flag does not outrank adjacent samples");
    }
}
