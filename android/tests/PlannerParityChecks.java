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
    static void run(){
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
