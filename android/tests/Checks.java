package cn.yueci.editor;

import java.util.*;

// Pure JVM checks. android.jar supplies type references only, no device or game files are needed.
public final class Checks {
    static void check(boolean ok,String what){
        if(!ok)throw new AssertionError(what);
        System.out.println("PASS "+what);
    }
    static List<Clip> plan(List<Detector.Point> points,boolean last,Double...sounds){
        List<Clip> out=new ArrayList<>();
        new Planner(points,Arrays.asList(sounds),0,.65,.23).build(last,out);
        return out;
    }
    public static void main(String[] args)throws Exception{
        List<Detector.Point> run=new ArrayList<>();
        for(int i=0;i<180;i++)run.add(new Detector.Point(1,i/30d,12));
        List<Clip> a=plan(run,false,.1,2d,4d),b=plan(run,false,4d,.1,2d);
        check(a.size()==1&&b.size()==1&&a.get(0).end==b.get(0).end,"unordered saves");
        check(a.get(0).end==127/30d,"30 Hz padding");
        check(!plan(run,false,.1).get(0).keep,"same-position save and non-final tail");
        check(plan(run,true).get(0).keep,"final tail");
        check(plan(Collections.nCopies(250,Detector.MISS),true).isEmpty(),"empty HUD");
        if(args.length==1){
            try(java.io.FileInputStream input=new java.io.FileInputStream(args[0])){Effects.readSounds(input);}
            check(Effects.hasOriginals(),"local sound bank loaded");
        }
        for(int kind=0;kind<=4;kind++){
            float[] wave=Effects.sound(kind);
            check(Effects.hasOriginals()?wave.length>0:wave.length==(kind==4?16800:6000),"effect "+kind+" duration");
            double peak=0;for(float v:wave)peak=Math.max(peak,Math.abs(v));
            check(peak>0&&peak<=1.1,"effect "+kind+" amplitude");
        }
    }
}
