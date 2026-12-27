package cn.yueci.editor;

import java.util.*;

// Source time stays in the original file even while the concatenated preview plays.
final class EditSession {
    final ArrayList<Clip> clips=new ArrayList<>();
    int source,row=-1;
    double time;
    final Deque<State> undo=new ArrayDeque<>(),redo=new ArrayDeque<>();
    boolean changed;
    static Clip copy(Clip c,int source){
        Clip out=new Clip(source,c.originalStart,c.originalEnd,c.why,c.originalKeep);
        out.start=c.start;out.end=c.end;out.keep=c.keep;return out;
    }
    static final class State {
        final ArrayList<Clip> all=new ArrayList<>();
        final int source,row;
        final double time;
        final boolean changed;
        State(EditSession s){
            source=s.source;row=s.row;time=s.time;changed=s.changed;
            for(Clip c:s.clips)all.add(copy(c,c.source));
        }
    }
    void reset(List<Clip> fresh,boolean adjusted){
        undo.clear();redo.clear();changed=adjusted;
        clips.clear();clips.addAll(fresh);
        source=0;row=-1;time=0;
        if(!clips.isEmpty())select(Math.max(0,next(0)));
    }
    void remember(){
        undo.push(new State(this));redo.clear();changed=true;
        int limit=Math.max(2,Math.min(60,30000/Math.max(1,clips.size())));
        while(undo.size()>limit)undo.removeLast();
    }
    void history(boolean back){
        Deque<State> from=back?undo:redo;
        if(from.isEmpty())return;
        (back?redo:undo).push(new State(this));State s=from.pop();
        clips.clear();clips.addAll(s.all);source=s.source;time=s.time;row=s.row;changed=s.changed;
    }
    int next(int from){for(int i=from;i<clips.size();i++)if(clips.get(i).keep)return i;return -1;}
    void select(int i){Clip c=clips.get(i);row=i;source=c.source;time=c.start;}
    int at(){
        for(int i=0;i<clips.size();i++){
            Clip c=clips.get(i);
            if(source==c.source&&time>=c.start&&time<c.end)return i;
        }
        return -1;
    }
    int continuation(){
        for(int i=0;i<clips.size();i++){
            Clip c=clips.get(i);
            if(c.keep&&(c.source>source||c.source==source&&c.end>time+.001))return i;
        }
        return next(0);
    }
    double offset(int index){
        double t=0;
        for(int i=0;i<index;i++){Clip c=clips.get(i);if(c.keep)t+=c.end-c.start;}
        return t;
    }
    double filmTime(){
        int i=continuation();
        if(i<0)return 0;
        Clip c=clips.get(i);
        return offset(i)+(source==c.source&&time>=c.start&&time<c.end?time-c.start:0);
    }
    void fromFilm(double t){
        int last=-1;
        for(int i=0;i<clips.size();i++){
            Clip c=clips.get(i);if(!c.keep)continue;
            last=i;
            if(t<c.end-c.start-1e-7){select(i);time+=Math.max(0,t);return;}
            t-=c.end-c.start;
        }
        if(last>=0){select(last);time=clips.get(last).end;}
    }
    boolean split(){
        int i=at();if(i<0)return false;
        Clip c=clips.get(i);
        double t=Math.rint(time*30)/30;
        if(t-c.start<.09999||c.end-t<.09999)return false;
        remember();clips.set(i,new Clip(source,c.start,t,"手动分割",c.keep));
        clips.add(i+1,new Clip(source,t,c.end,"手动分割",c.keep));select(i+1);return true;
    }
    boolean insert(double duration){
        if(!Double.isFinite(time)||time<0||time>=duration||at()>=0)return false;
        int i=0;
        while(i<clips.size()&&(clips.get(i).source<source||clips.get(i).source==source&&clips.get(i).end<=time))i++;
        double end=Math.min(time+3,i<clips.size()&&clips.get(i).source==source?clips.get(i).start:duration);
        if(end-time<.09999)return false;
        remember();clips.add(i,new Clip(source,time,end,"手动补入",true));select(i);return true;
    }
    void remove(){
        if(row<0)return;
        remember();clips.remove(row);row=-1;
    }
    boolean trim(int index,double start,double end,double duration){
        if(index<0||index>=clips.size()||!Double.isFinite(start)||!Double.isFinite(end))return false;
        Clip c=clips.get(index);
        double lo=index>0&&clips.get(index-1).source==c.source?clips.get(index-1).end:0;
        double hi=index+1<clips.size()&&clips.get(index+1).source==c.source?clips.get(index+1).start:duration;
        if(start<lo-.00001||end>hi+.00001||end-start<.09999)return false;
        start=Math.max(lo,start);end=Math.min(hi,end);
        if(start==c.start&&end==c.end)return true;
        remember();source=c.source;row=index;
        time=c.start!=start?start:end-1/30d;
        c.start=start;c.end=end;return true;
    }
}
