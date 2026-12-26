package cn.yueci.editor;
import java.util.*;
import cn.yueci.editor.Detector.Point;

// Same 30 Hz grid, confidence path, respawn rules and tail policy as windows/Planner.cs.
final class Planner {
    static final int H=Detector.HZ;
    static final double R=.72;
    final Point[] a;
    final int[] cues;
    final double min,pad;
    final int src;
    final ArrayList<int[]> gaps=new ArrayList<>();
    final ArrayList<Clip> cuts=new ArrayList<>();
    Planner(List<Point> frames,List<Double> sounds,int source,double minimum,double padding){
        a=frames.toArray(new Point[0]);src=source;min=minimum;pad=padding;
        cues=new int[sounds.size()];
        for(int i=0;i<cues.length;i++)cues[i]=(int)Math.rint(sounds.get(i)*H);
        Arrays.sort(cues);
    }
    static final class Node {
        final int start,n,score;
        int end;final Node prev;
        Node(int s,int e,int n,int v,Node p){start=s;end=e;this.n=n;score=v;prev=p;}
    }
    List<Node> track(int start,int end){
        HashMap<Integer,Node> states=new HashMap<>();
        Node top=null;
        for(int i=start,j;i<end;i=j){
            int n=a[i].count;
            for(j=i+1;j<end&&a[j].count==n;j++);
            if(n<0||j-i<2)continue;
            int score=top==null?0:Math.max(0,top.score-70);
            Node prev=score>0?top:null;
            for(int gap=0;gap<=5;gap++){
                Node v=states.get(n-gap);if(v==null)continue;
                int s=v.score-(gap==0?0:gap==1?2:6+gap);
                if(s>=score){score=s;prev=v;}
            }
            Node cur=new Node(i,j,n,score+Math.min(j-i,24),prev);
            states.put(n,cur);if(top==null||cur.score>top.score)top=cur;
        }
        ArrayList<Node> path=new ArrayList<>(),merged=new ArrayList<>();
        for(;top!=null;top=top.prev)path.add(top);
        Collections.reverse(path);
        for(Node n:path){
            Node last=merged.isEmpty()?null:merged.get(merged.size()-1);
            if(last!=null&&last.n==n.n)last.end=n.end;else merged.add(n);
        }
        return merged;
    }
    double dist(int i,int j){return a[i].dist(a[j]);}
    int respawn(int d,int limit){
        int bound=Math.min(limit-1,d+36);
        if(bound<=d)return d;
        boolean instant=d>0&&a[d-1].valid()&&dist(d,d-1)>.50&&dist(d,d+1)<.32&&(d<2||dist(d-2,d-1)<.46);
        for(int j=d+1;j<=bound;j++){
            if(!a[j].valid()||dist(d,j)<.15)continue;
            if(j+1<limit&&dist(d,j+1)<.12)continue;
            if(j+2<limit&&dist(j,j+1)>.55&&dist(j+1,j+2)<.4)continue;
            if(j+3<limit&&dist(j,j+1)>.55&&dist(j+1,j+2)>.55&&dist(j+2,j+3)<.4)continue;
            if(instant&&(dist(d,j)<.48||j-d<3))return d;
            if(j+2<limit&&dist(j,j+1)<.02){
                int k=j+2;
                while(k<bound&&dist(j,k)<.02)k++;
                if(k-j>=4&&k<bound&&dist(k,j)>.6&&dist(k+1,j)>.6){
                    if(dist(k,k+1)>.6&&k+2<limit&&dist(k+1,k+2)<.4)return k+1;
                    return k;
                }
            }
            return j;
        }
        return instant?d:Math.min(bound,d+10);
    }
    Point stable(int i,int end){
        if(i+2<end&&(!a[i].valid()||dist(i,i+1)>1&&dist(i+1,i+2)<.5))return a[i+1];
        return a[i];
    }
    static final class Event {
        final int death,spawn;final Point pos;
        Event(int d,int s,Point p){death=d;spawn=s;pos=p;}
    }
    List<Event> events(int start,int end){
        List<Node> nodes=track(start,end);
        ArrayList<Event> result=new ArrayList<>();
        for(int j=1;j<nodes.size();j++){
            Node old=nodes.get(j-1),cur=nodes.get(j);
            int d=cur.start;
            if(cur.n<=old.n||cur.n-old.n>5)continue;
            for(int k=old.n+1;k<cur.n;k++){
                int best=-1;double score=-1;
                for(int i=old.end;i<d-4;i++){
                    if(!a[i].valid()||i>start&&dist(i,i-1)<.01)continue;
                    int z=respawn(i,d);
                    if(z-i<3||dist(z,i)<.32)continue;
                    double s=Math.min(z-i,9)+Math.min(4,dist(z,i));
                    if(s>score){best=i;score=s;}
                }
                if(best<0)break;
                int f=respawn(best,d);result.add(new Event(best,f,stable(f,end)));old.end=f+1;
            }
            int low=Math.max(old.end,d-26);
            while(d>low&&dist(d-1,d)<.012)d--;
            int next=j+1<nodes.size()?nodes.get(j+1).start:end;
            int r=respawn(d,next);
            result.add(new Event(d,r,stable(r,end)));
        }
        return result;
    }
    int mode(int s,int e){
        int best=0,n=-1;
        for(int i=s;i<e;i++){
            int k=0;for(int j=i;j<e;j++)if(a[j].count==a[i].count)k++;
            if(k>best){best=k;n=a[i].count;}
        }
        return n;
    }
    List<int[]> sessions(){
        List<int[]> list=new ArrayList<>();
        for(int i=0;i<a.length;){
            if(a[i].count==-1){i++;continue;}
            int s=i,e=i,valid=0;
            while(i<a.length&&i-e<12){if(a[i].count!=-1)e=i;i++;}
            for(int j=s;j<e;j++)if(a[j].valid())valid++;
            if(e-s>=H&&valid>(e-s)*.36)list.add(new int[]{s,e+1});
        }
        for(int i=list.size()-1;i>0;i--){
            int[] l=list.get(i-1),r=list.get(i);
            int before=mode(Math.max(l[0],l[1]-30),l[1]),after=mode(r[0],Math.min(r[1],r[0]+30));
            if(before>0&&before==after&&r[0]-l[1]<H*60){
                gaps.add(new int[]{l[1],r[0]});l[1]=r[1];list.remove(i);
            }
        }
        Collections.reverse(gaps);return list;
    }
    void add(int l,int r,String why,boolean keep){
        if(r-l<8)return;
        int move=l;while(move<r-5&&dist(move,l)<.08)move++;
        if(move-l>H*2)l=move-8;
        if(r-l<min*H)return;
        for(int[] g:gaps){
            if(g[0]>=r)break;if(g[1]<=l)continue;
            if(g[0]-l>=8)cuts.add(new Clip(src,l/(double)H,g[0]/(double)H,"连续通过",keep));
            l=g[1];
        }
        if(r-l>=8)cuts.add(new Clip(src,l/(double)H,r/(double)H,why,keep));
    }
    boolean near(int s,int end,Point p,double rad){
        for(int i=s;i<end;i++)if(a[i].dist(p)<rad)return true;
        return false;
    }
    int build(boolean lastFile,List<Clip> out){
        int cursor=0,deaths=0;
        List<int[]> sessions=sessions();
        for(int[] session:sessions){
            int s=session[0],e=session[1],start=s;
            List<Event> events=events(s,e);deaths+=events.size();
            Point origin=stable(start,e);
            for(int k=0;k<=events.size();k++){
                boolean last=k==events.size();
                Event ev=last?new Event(e,e,Detector.MISS):events.get(k);
                int stop=ev.death,at=-1;
                String reason="存档音";
                while(cursor<cues.length&&cues[cursor]<stop){
                    int f=cues[cursor++];
                    if(f<start+7)continue;
                    Point pos=stable(f,e);
                    if(!pos.valid()||pos.dist(origin)<R)continue;
                    if(at>=0&&pos.dist(a[at])<R){
                        if(f-at<24&&a[start].count==0)at=f;
                        continue;
                    }
                    if(near(start,Math.min(start+6,f),pos,R*.8))continue;
                    if(at>=0&&f-at<21&&a[f-1].dist(pos)>.6)continue;
                    at=f;
                }
                if(!last&&ev.pos.valid()&&ev.pos.dist(origin)>R&&stop-start>=10){
                    boolean corroborated=k+1<events.size()&&ev.pos.dist(events.get(k+1).pos)<.52;
                    int match=-1;double best=.53;
                    for(int i=start+6;i<stop-1;i++){
                        double d=ev.pos.dist(a[i]);
                        if(d<best&&dist(i,i+1)<.52){match=i;best=d;}
                    }
                    if(match>0&&(best<.23||corroborated)){
                        if(at>=0&&Math.abs(match-at)<H)reason="存档音 + 坐标";
                        else if(match>at&&match-start>=H*.95&&(corroborated||best<.13)&&!near(start,Math.min(start+8,match),ev.pos,R*.8)){
                            at=match;reason="复活坐标";
                        }
                    }
                }
                if(last&&(lastFile||at<0)&&session==sessions.get(sessions.size()-1)&&e-start>=H*.6){
                    int finish=e;
                    while(finish>start+2&&dist(finish-1,e-1)<.05)finish--;
                    if(e-finish>H*3)finish+=H;else finish=e;
                    boolean moved=start==s;
                    for(int i=start;!moved&&i<finish;i++)moved=a[i].valid()&&a[i].dist(origin)>.65;
                    if(finish-start>H*.55&&moved)add(start,finish,"末轮待确认",lastFile);
                }else if(at>=0)add(start,Math.min(stop-(last?0:2),at+(int)Math.rint(pad*H)),reason,true);
                start=ev.spawn;origin=ev.pos;
            }
        }
        for(int i=cuts.size()-2;i>=0;i--){
            Clip c=cuts.get(i),n=cuts.get(i+1);
            if(!c.keep||!n.keep||c.why.equals("连续通过")||n.start-c.end<.25||c.end-c.start>=8)continue;
            int u=(int)Math.rint(c.start*H),v=(int)Math.rint(n.start*H);
            for(int j=u;j<Math.min(u+6,a.length);j++)
                if(near(v,Math.min(v+6,a.length),a[j],R*.55)){cuts.remove(i);break;}
        }
        out.addAll(cuts);return deaths;
    }
}
