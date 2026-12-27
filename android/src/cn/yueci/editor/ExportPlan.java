package cn.yueci.editor;

import java.util.*;

// Keep frame and sample positions absolute. Rounding every cut separately would
// accumulate an audible gap on timelines containing many short takes.
final class ExportPlan {
    static long frame(long us,double rate){return Math.round(us*rate/1_000_000d);}
    static long time(long frame,double rate){return Math.round(frame*1_000_000d/rate);}
    static int displayHeight(int w,int h,boolean stretched){
        return stretched?Math.max(2,2*(int)Math.rint(w/3.2)):h;
    }

    static int[] size(int width,int height,int limit,int alignW,int alignH){
        double scale=limit==0?1:Math.min(1,limit/(double)height);
        if(limit==800)scale=Math.min(scale,1280d/width);
        int x=Math.max(2,alignW),y=Math.max(2,alignH);
        return new int[]{Math.max(x,(int)Math.floor(width*scale/x+1e-8)*x),
                         Math.max(y,(int)Math.floor(height*scale/y+1e-8)*y)};
    }
    static int bitrate(int w,int h,double fps,int quality){
        double density=quality==0?.10:quality==2?.26:.17;
        return (int)Math.min(120_000_000,Math.max(200_000,Math.round(w*(double)h*fps*density)));
    }
    static String uniqueName(String name,Set<String> used){
        String stem=name.substring(0,name.length()-4);
        String candidate=name;
        for(int i=2;used.contains(candidate);i++)candidate=stem+" ("+i+").mp4";
        return candidate;
    }
}
