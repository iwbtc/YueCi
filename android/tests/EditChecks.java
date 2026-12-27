package cn.yueci.editor;

import java.util.Arrays;
import java.util.Collections;

// Run with Clip.java and EditSession.java only. All times in the fixtures are seconds.
public final class EditChecks {
    private static void check(boolean ok,String what){
        if(!ok)throw new AssertionError(what);
        System.out.println("PASS "+what);
    }
    private static boolean near(double a,double b){return Math.abs(a-b)<1e-7;}
    private static boolean range(Clip c,double start,double end){return near(c.start,start)&&near(c.end,end);}
    private static boolean position(EditSession s,int source,int row,double time){
        return s.source==source&&s.row==row&&near(s.time,time);
    }
    private static EditSession session(){
        EditSession s=new EditSession();
        s.reset(Arrays.asList(
            new Clip(0,.5,1.5,"skip",false),
            new Clip(0,2,5,"one",true),
            new Clip(0,5,7,"skip",false),
            new Clip(0,9,10.5,"two",true),
            new Clip(1,0,1,"skip",false),
            new Clip(1,3,5,"three",true),
            new Clip(2,2,4.5,"four",true)
        ),false);
        return s;
    }
    private static void playback(){
        EditSession s=session();
        check(position(s,0,1,2)&&!s.changed&&s.next(2)==3,"import selects the first kept clip");
        check(near(s.offset(3),3)&&near(s.offset(5),4.5)&&near(s.offset(s.clips.size()),9),
            "film offsets exclude gaps and skipped clips");
        s.time=1;
        check(s.at()==0&&s.continuation()==1&&near(s.filmTime(),0),"skip before first clip");
        s.time=5;
        check(s.at()==2&&s.continuation()==3&&near(s.filmTime(),3),"right-open boundary into skipped clip");
        s.time=8;
        check(s.at()==-1&&s.continuation()==3&&near(s.filmTime(),3),"jump over empty source time");
        s.time=11;
        check(s.continuation()==5&&near(s.filmTime(),4.5),"jump to next recording past its skipped intro");
        s.source=1;s.time=4.25;
        check(s.at()==5&&s.continuation()==5&&near(s.filmTime(),5.75),"source position inside second recording");
        s.source=2;s.time=4.5;
        check(s.continuation()==1&&near(s.filmTime(),0),"wrap to first kept clip at film end");

        s.fromFilm(-1);check(position(s,0,1,2),"clamp before film start");
        s.fromFilm(3);check(position(s,0,3,9),"film seam skips disabled clips and gaps");
        s.fromFilm(4.5);check(position(s,1,5,3),"film seam across recordings");
        s.fromFilm(6.5);check(position(s,2,6,2),"film seam into final recording");
        for(int frame=0;frame<270;frame++){
            double t=frame/30d;
            s.fromFilm(t);
            if(s.at()!=s.row||!s.clips.get(s.row).keep||!near(s.filmTime(),t))
                throw new AssertionError("film round trip at frame "+frame);
        }
        check(s.undo.isEmpty()&&!s.changed,"all 270 frames round trip without editing");
        s.fromFilm(10);
        check(position(s,2,6,4.5)&&s.at()==-1,"clamp beyond film end");
    }
    private static void edges(){
        EditSession s=session();
        check(!s.trim(1,1.4,5,12)&&!s.trim(1,2,5.1,12)&&!s.trim(1,2,2.09,12),
            "both neighbours constrain edits including skipped neighbours");
        check(!s.trim(0,-.1,1.5,12)&&!s.trim(3,9,12.1,12)&&s.trim(1,2,5,12)
            &&s.undo.isEmpty()&&!s.changed,"invalid and unchanged trims do not enter history");
        check(s.trim(5,1,6,6)&&position(s,1,5,1)&&s.changed,"trim start and end at recording boundaries");
        check(s.trim(5,1,1.1,6)&&position(s,1,5,1.1-1/30d),"minimum duration and last preview frame");
        Clip adjusted=s.clips.get(5);
        s.remember();adjusted.keep=false;
        Clip copied=EditSession.copy(adjusted,7);
        check(copied!=adjusted&&copied.source==7&&range(copied,1,1.1)&&!copied.keep&&copied.originalKeep
            &&near(copied.originalStart,3)&&near(copied.originalEnd,5)&&"three".equals(copied.why),
            "append preserves original and edited fields independently");
        s.history(true);
        check(s.clips.get(5).keep&&range(s.clips.get(5),1,1.1),"undo keep uses an independent snapshot");
        s.history(true);s.history(true);
        check(!s.changed&&position(s,0,1,2)&&range(s.clips.get(5),3,5),"undo restores recording, selection and playhead");
        s.history(false);s.history(false);s.history(false);
        check(s.changed&&!s.clips.get(5).keep&&range(s.clips.get(5),1,1.1),"redo replays trims and keep changes");
    }
    private static void splitAndInsert(){
        EditSession s=session();
        for(double t:new double[]{2.05,4.95,8}){
            s.time=t;
            if(s.split())throw new AssertionError("invalid split at "+t);
        }
        check(s.undo.isEmpty()&&s.clips.size()==7,"reject short sides and gaps without history");
        s.time=3.018;
        double cut=91/30d;
        check(s.split()&&position(s,0,2,cut)&&range(s.clips.get(1),2,cut)&&range(s.clips.get(2),cut,5)
            &&near(s.offset(s.clips.size()),9),"split snaps to 30 Hz and preserves film length");
        s.history(true);
        check(position(s,0,1,3.018)&&s.clips.size()==7&&!s.changed,"undo split preserves unsnapped playhead");
        s.history(false);s.remove();
        check(position(s,0,-1,cut)&&s.at()==-1&&s.clips.size()==7,"delete selected side keeps source time");
        s.history(true);
        check(position(s,0,2,cut)&&s.clips.size()==8,"undo delete restores selection");
        s.history(true);s.time=1;
        check(s.split()&&!s.clips.get(0).keep&&!s.clips.get(1).keep&&s.redo.isEmpty(),
            "split skipped clip preserves flags and branches history");

        s=session();s.time=5.5;
        check(!s.insert(12),"cannot insert inside skipped clip");
        s.time=8.95;
        check(!s.insert(12)&&s.undo.isEmpty(),"reject gap shorter than 0.1 s");
        s.time=7;
        check(s.insert(12)&&position(s,0,3,7)&&range(s.clips.get(3),7,9)&&s.clips.get(3).keep,
            "fill gap exactly up to next clip");
        s.source=1;s.time=5;
        check(s.insert(15)&&position(s,1,7,5)&&range(s.clips.get(7),5,8)&&s.clips.get(8).source==2,
            "insert at most three seconds before a different recording");
        s.time=14.9;
        check(s.insert(15)&&range(s.clips.get(8),14.9,15),"fill final tenth of a second");
        s.history(true);s.history(false);
        check(position(s,1,8,14.9)&&range(s.clips.get(8),14.9,15),"redo insertion restores location");
    }
    private static void emptyAndReset(){
        EditSession s=session();s.remove();
        s.reset(Collections.singletonList(new Clip(1,3,5,"skip",false)),true);
        s.fromFilm(1);
        check(position(s,1,0,3)&&s.continuation()==-1&&s.filmTime()==0&&s.changed&&s.undo.isEmpty(),
            "import all skipped retains a selectable source");
        s.remove();s.remove();
        check(position(s,1,-1,3)&&s.clips.isEmpty()&&s.undo.size()==1,"delete final clip once");
        check(s.insert(4)&&position(s,1,0,3)&&range(s.clips.get(0),3,4),"rebuild an empty recording from the playhead");
        s.history(true);s.history(true);
        check(position(s,1,0,3)&&!s.clips.get(0).keep&&s.changed,"undo back to adjusted import");
        s.reset(Collections.emptyList(),false);
        s.history(true);s.history(false);s.fromFilm(4);
        check(position(s,0,-1,0)&&s.at()==-1&&s.continuation()==-1&&s.undo.isEmpty()&&s.redo.isEmpty()
            &&!s.changed,"empty reset clears both history stacks");
    }
    public static void main(String[] args){
        playback();edges();splitAndInsert();emptyAndReset();
    }
}
