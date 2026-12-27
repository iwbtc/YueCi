package cn.yueci.editor;
import java.util.*;
import cn.yueci.editor.Detector.Point;

// Same 30 Hz grid, confidence path, respawn rules and tail policy as windows/Planner.cs.
final class Planner {
    static final int H=Detector.HZ;
    final ScanRules cfg;
    final double R;
    final Point[] a;
    final int[] cues;
    final double min,pad;
    final int src;
    final ArrayList<int[]> gaps=new ArrayList<>();
    final ArrayList<Clip> cuts=new ArrayList<>();
    Planner(List<Point> frames,List<Double> sounds,int source,double minimum,double padding){
        this(frames,sounds,source,defaults(minimum,padding));
    }
    static ScanRules defaults(double minimum,double padding){
        ScanRules rules=new ScanRules();rules.minimum=minimum;rules.pad=padding;return rules;
    }
    Planner(List<Point> frames,List<Double> sounds,int source,ScanRules rules){
        a=frames.toArray(new Point[0]);src=source;cfg=rules;
        R=cfg.radius;min=cfg.minimum;pad=cfg.pad;
        cues=new int[cfg.useAudio?sounds.size():0];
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
            if(j+2<limit&&dist(d,j+2)<.12&&dist(d,j)>.6)continue;
            if(j+2<limit&&dist(j,j+1)>.55&&dist(j+1,j+2)<.4)continue;
            if(j+3<limit&&dist(j,j+1)>.55&&dist(j+1,j+2)>.55&&dist(j+2,j+3)<.4)continue;
            if(instant&&dist(d,j)<.48)return d;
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
    double coord(int i,int axis){return axis==0?a[i].x:a[i].y;}
    boolean jump(int death,int i,int axis){
        double from=coord(death,axis),to=coord(i,axis);
        if(from<0||to<0||Math.abs(from-to)<.75||Math.abs(coord(i-1,axis)-from)>.18||
           Math.abs(coord(i+1,axis)-to)>.36||Math.abs(coord(i+2,axis)-to)>.48||
           Math.abs(coord(i+3,axis)-to)>.62)return false;
        for(int j=death+1;j<i;j++)
            if(coord(j,axis)>=0&&Math.abs(coord(j,axis)-from)>.3)return false;
        return true;
    }
    // A bright tile can obscure one label. Trust a jump on the readable
    // axis only if it follows a freeze and the new position is stable.
    int checkAxes(int death,int guess,int limit){
        if(limit-death<6)return guess;
        for(int i=death+2;i<=Math.min(limit-4,death+12);i++){
            if(a[i].count!=a[death].count||a[i+1].count!=a[i].count)continue;
            if(a[i].valid()&&a[i+1].valid()&&a[death].valid()&&a[i-1].valid()&&a[guess].valid())continue;
            if(jump(death,i,0)||jump(death,i,1))return i;
        }
        return guess;
    }
    // OCR jitter on a frozen death marker can resemble a respawn. Only
    // revise it when the player lands at the known checkpoint afterwards.
    int checkRestart(int death,int guess,int limit,Point checkpoint){
        Point impact=a[death];
        if(!checkpoint.valid()||!impact.valid()||impact.dist(checkpoint)<1||a[guess].dist(checkpoint)<.5)return guess;
        int frozen=0;
        for(int i=death;i<Math.min(limit-2,death+H*3);i++){
            if(i>guess&&i-death>=6&&frozen>=(i-death)*.75&&a[i].count==impact.count&&a[i].dist(checkpoint)<.28&&
               a[i+1].dist(checkpoint)<.38&&a[i+2].dist(checkpoint)<.5)return i;
            if(a[i].dist(impact)<.6)frozen++;
        }
        return guess;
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
            r=checkAxes(d,r,next);
            r=checkRestart(d,r,next,result.isEmpty()?stable(start,end):result.get(result.size()-1).pos);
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
    // Compression at the instant a dialog appears can erase one axis. Only
    // trust the adjacent gameplay frame if it agrees with the remaining axis.
    Point menuEdge(int at,int adjacent){
        Point p=a[at],q=a[adjacent];
        if(p.valid()||!q.valid()||p.x<0&&p.y<0)return p;
        if(p.x>=0&&Math.abs(p.x-q.x)>.55||p.y>=0&&Math.abs(p.y-q.y)>.55)return p;
        return q;
    }
    // Menus leave the same dimmed labels, position and counter on both
    // sides. A fade, loading screen, or single readable exit frame does not.
    boolean menuBetween(int left,int right){
        int count=a[left].count;
        if(left<1||right+1>=a.length||count<0||a[left-1].count!=count||
           a[right].count!=count||a[right+1].count!=count||
           menuEdge(left,left-1).dist(menuEdge(right,right+1))>.55)return false;
        int seen=0,sum=0,squares=0;
        for(int i=left+1;i<right;i++){
            int v=a[i].dimLevel;
            if(v==0)continue;
            seen++;sum+=v;squares+=v*v;
        }
        if(seen<.8*(right-left-1))return false;
        double mean=sum/(double)seen;
        return squares/(double)seen-mean*mean<=100;
    }
    static Point firstPosition(List<Point> frames){
        for(int i=0;i+3<frames.size();i++){
            Point p=frames.get(i);
            if(p.count>=0&&p.valid()&&frames.get(i+1).count==p.count&&frames.get(i+2).count==p.count&&
               frames.get(i+3).count==p.count&&p.dist(frames.get(i+1))<.45&&p.dist(frames.get(i+3))<.75)return p;
        }
        return null;
    }
    // All ends are exclusive. A popup may temporarily cover the rating screen.
    static final class Ending {
        final int end,resume,until;
        Ending(int e,int r,int u){end=e;resume=r;until=u;}
    }
    Ending resultDuring(int from,int to){
        int end=0;
        for(int i=from;i<Math.min(to,from+5*H);){
            if(!a[i].result){i++;continue;}
            int start=i++;
            while(i<to&&a[i].result)i++;
            if(i-start<2)continue;
            int safe=i-(i-start>=4?1:0);
            if(end==0){
                end=Math.min(safe,start+H);
                if(end-start>=H/2)break;
            }else if(safe-start>=9)return new Ending(end,start+1,Math.min(safe,start+1+H));
        }
        return end>0?new Ending(end,0,0):null;
    }
    boolean settled(int from,int end){
        if(end-from<6)return false;
        Point last=a[end-1];
        if(!last.valid()||last.count<0)return false;
        int hits=0;
        for(int i=from;i<end;i++){
            if(a[i].count==last.count&&last.dist(a[i])<=.18)hits++;
            else if(a[i].count>=0&&a[i].count!=last.count&&i>from&&a[i-1].count==a[i].count)return false;
        }
        return hits>=(end-from)*.8;
    }
    // Match the surviving axis when an unreadable label masks a new flag.
    // Without an audio peak, require more frames near the landing.
    int partialCheckpoint(int start,int stop,int spawn,int end,int sound){
        if(stop-start<9||end-spawn<4)return -1;
        int match=-1;
        for(int axis=0;axis<2;axis++){
            double target=coord(spawn,axis),origin=coord(start,axis);
            if(target<0||origin<0||Math.abs(target-origin)<Math.max(1,R))continue;
            int stable=0,away=0,hidden=0;
            for(int j=0;j<Math.min(6,end-spawn);j++){
                if(Math.abs(coord(spawn+j,axis)-target)<.45)stable++;
                if(Math.abs(coord(start+j,axis)-origin)<.55)away++;
                if(!a[spawn+j].valid())hidden++;
            }
            if(stable<3||away<3)continue;
            int from=sound<0?start+7:Math.max(start+7,sound-5);
            int to=sound<0?stop:Math.min(stop,sound+6);
            for(int i=from;i<to;i++){
                if(Math.abs(coord(i,axis)-target)>.22||a[i].dimLevel!=0)continue;
                if(a[i].valid()&&a[spawn].valid()&&dist(i,spawn)>.75)continue;
                if(sound<0&&hidden<2&&a[i].valid())continue;
                int hits=0;
                for(int j=Math.max(start,i-3);j<Math.min(stop,i+4);j++)
                    if(Math.abs(coord(j,axis)-target)<.38&&a[j].dimLevel==0)hits++;
                if(hits>=(sound<0?5:3)){match=Math.max(match,i);break;}
            }
        }
        return match;
    }
    int item(int i,boolean second){return second?a[i].item2:a[i].item1;}
    // Counts must rise during the attempt and survive the next respawn.
    int pickup(int start,int stop,int spawn,int end,boolean second){
        int after=Math.min(end,spawn+18),candidate=-1,votes=0;
        for(int i=spawn;i<after;i++){
            int value=item(i,second);
            if(value<0)continue;
            if(votes==0)candidate=value;
            votes+=value==candidate?1:-1;
        }
        if(candidate<=0)return -1;
        int matches=0;
        for(int i=spawn;i<after;i++)if(item(i,second)==candidate)matches++;
        if(matches<7||matches*3<(after-spawn)*2)return -1;
        // For a short attempt the original count may be visible only during
        // the preceding respawn. Include that evidence in the rolling window.
        int earlier=0;
        for(int i=Math.max(0,start-12);i<start;i++)
            if(item(i,second)==candidate-1&&a[i].count==a[start].count)earlier++;
        for(int i=start;i<stop;i++){
            int value=item(i,second);
            if(value==candidate&&earlier>=7){
                int stable=0,before=0;
                for(int j=i;j<Math.min(i+9,end);j++){
                    if(item(j,second)!=candidate)continue;
                    if(j<stop)before++;
                    if(++stable<6||before<2)continue;
                    if(before>=6)return i;
                    // Two frames before impact can be enough, but only if
                    // the previous count belongs to the same life.
                    int count=a[i].count;
                    if(count<0)break;
                    int sameRun=0;
                    for(int k=Math.max(start,i-12);k<i;k++)
                        if(a[k].count==count&&item(k,second)==candidate-1)sameRun++;
                    if(sameRun>=4)return i;
                    break;
                }
            }
            if(value==candidate-1)earlier++;
            if(i>=12&&item(i-12,second)==candidate-1&&(i-12>=start||a[i-12].count==a[start].count))earlier--;
        }
        return -1;
    }
    static boolean moving(double x,double y,double u,double v){
        return x>=0&&y>=0&&u>=0&&v>=0&&Math.abs(x-y)>=.48&&Math.abs(x-y)<3&&
               Math.abs(y-u)<.38&&Math.abs(u-v)<.38;
    }
    // Allow a switch immediately beyond a coin to be pressed in the cut.
    int afterPickup(int at,int end,int stop){
        int limit=Math.min(stop-1,at+H);
        if(end>=limit||at+3>=limit)return end;
        Point p=a[at];
        for(int i=at+3;i<limit;i++){
            if(a[i].count<0||a[i].dimLevel>0)continue;
            if(moving(p.x,a[i].x,a[i-1].x,a[i-2].x)||moving(p.y,a[i].y,a[i-1].y,a[i-2].y))
                return Math.max(end,Math.min(limit,i+H/2));
            if(i>=at+9)break;
        }
        return end;
    }
    static boolean sameItems(Point p,Point q){return p.item1==q.item1&&p.item2==q.item2;}
    int repeatedApproach(int first,int end,int next,int limit){
        if(end-first<=H||limit-next<H||end>next)return next;
        Point landing=a[end-1];
        if(!landing.valid()||landing.count<0||Math.max(landing.item1,landing.item2)<1||
           a[next].dist(landing)<1||!near(first,first+8,a[next],.22))return next;
        int same=0;
        for(int j=next;j<next+18;j++)if(sameItems(a[j],landing))same++;
        if(same<12)return next;
        int until=Math.min(limit,next+end-first+H*2);
        for(int i=next;i<until;i++){
            if(a[i].count==-1)break;
            if(i<next+H||!sameItems(a[i],landing)||a[i].dist(landing)>.13)continue;
            int settled=0;
            for(int j=i;j<i+8;j++)if(sameItems(a[j],landing)&&a[j].dist(landing)<=.13)settled++;
            if(settled<6)continue;
            int matches=0;
            for(int j=1;j<=H;j++)
                if(a[end-1-j].dist(landing)>.5&&dist(end-1-j,i-j)<.68)matches++;
            if(matches>=7)return i;
        }
        return next;
    }
    boolean roomChange(int from,int to){
        if(from<3||to+2>=a.length||to-from<H/2||to-from>H*3)return false;
        Point before=a[from-1],after=a[to];
        if(before.count<0||before.count!=after.count||a[from-2].count!=before.count||
           a[to+1].count!=after.count||!before.valid()||!after.valid()||before.dist(after)<1)return false;
        // A transition dims progressively, unlike a fixed Esc or Tab overlay.
        int peak=0,fall=0,ticks=0;
        for(int i=from;i<Math.min(to,from+H);i++){
            int v=a[i].dimLevel;
            if(v==0)continue;
            peak=Math.max(peak,v);fall=Math.max(fall,peak-v);ticks++;
        }
        return ticks>=6&&fall>=64;
    }
    // Some portals have no fade. Check the frames on both sides of a
    // two-axis jump and require the next respawn to confirm the landing.
    int portal(int start,int stop,Point spawn){
        if(!spawn.valid()||stop-start<12)return -1;
        for(int i=stop-5;i>=start+6;i--){
            Point p=a[i];
            if(p.count<0||!p.valid()||p.dist(spawn)>.85||!a[i-1].valid()||dist(i,i-1)<6)continue;
            if(Math.abs(p.x-a[i-1].x)<.5||Math.abs(p.y-a[i-1].y)<.5)continue;
            if(a[i-1].dist(spawn)<6||a[start].dist(spawn)<1)continue;
            boolean stable=true;
            for(int j=i-4;j<=i+4;j++)
                if(a[j].count!=p.count||a[j].dimLevel!=0||(j<i?a[i-1]:p).dist(a[j])>1){stable=false;break;}
            if(stable)return Math.min(i+7,stop-1);
        }
        return -1;
    }
    final Map<Integer,Ending> wins=new HashMap<>();
    final Set<Integer> bridges=new HashSet<>();
    final List<Integer> exits=new ArrayList<>();
    // Detect a brief landing before filtering out sub-second HUD sessions.
    int endings(){
        int room=-1,roomStart=-1,landing=-1;
        for(int i=0;i<a.length;){
            while(i<a.length&&a[i].count==-1)i++;
            if(i==a.length)break;
            int start=i;
            while(i<a.length&&a[i].count!=-1)i++;
            int end=i;
            while(i<a.length&&a[i].count==-1)i++;
            if(end-start<3)continue;
            room=-1;
            Ending result=resultDuring(end,i);
            if(result!=null){
                wins.put(end,result);
                if(landing==start&&end-start<=H*4)bridges.add(start);
            }else if(landing==start&&settled(start,end)){
                room=end;roomStart=start;
            }
            landing=roomChange(end,i)?i:-1;
            if(landing>=0)exits.add(end);
        }
        if(room>=0)bridges.add(roomStart);
        return room;
    }
    List<int[]> sessions(){
        List<int[]> list=new ArrayList<>();
        int firstWin=wins.isEmpty()?Integer.MAX_VALUE:Collections.min(wins.keySet());
        int limit=(int)Math.rint(Math.max(0,Math.min(5,cfg.menuSeconds))*H);
        final int dropout=10;
        for(int i=0;i<a.length;){
            if(a[i].count==-1){i++;continue;}
            int s=i,e=i,valid=0,menus=0;
            i++;
            while(i<a.length){
                while(i<a.length&&a[i].count==-1)i++;
                if(i==a.length)break;
                int missing=i-e-1;
                if(missing>0&&wins.containsKey(e+1))break;
                if(missing>0&&bridges.contains(i))menus+=missing;
                else if(missing>Math.max(limit,dropout))break;
                else if(missing>0&&limit>0&&menuBetween(e,i)){
                    if(missing>limit)break;
                    menus+=missing;
                }else if(missing>dropout)break;
                if(a[e].valid())valid++;
                e=i++;
            }
            if(e-s>=H&&valid>Math.max(H,e-s-menus)*.36){
                // A stationary zero-death HUD can belong to the level list
                // after voting. A second clear or fresh gameplay still counts.
                if(s>firstWin&&!wins.containsKey(e+1)&&a[e].count==0&&settled(s,e+1))continue;
                list.add(new int[]{s,e+1});
            }
        }
        for(int i=list.size()-1;i>0;i--){
            int[] l=list.get(i-1),r=list.get(i);
            int before=mode(Math.max(l[0],l[1]-30),l[1]),after=mode(r[0],Math.min(r[1],r[0]+30));
            if(!wins.containsKey(l[1])&&before>0&&before==after&&r[0]-l[1]<H*60){
                gaps.add(new int[]{l[1],r[0]});l[1]=r[1];list.remove(i);
            }
        }
        Collections.reverse(gaps);return list;
    }
    void add(int sessionStart,int l,int r,String why,boolean keep){
        l=Math.max(sessionStart,l);
        if(r-l<8)return;
        // Skip a lingering death marker only when the player is still idle.
        int move=l;
        if(l>sessionStart&&r-l>H&&dist(l,l+7)<.5){
            boolean idle=true;
            for(int i=1;i<=6;i++)if(dist(l+i,l+7)>=.2){idle=false;break;}
            if(idle)move+=7;
        }
        Point rest=a[move];
        while(move<r-5&&(a[move].dist(rest)<.08||
              l>sessionStart&&a[move].dist(rest)<.2&&a[move+1].dist(rest)<.08))move++;
        if(move-l>(l>sessionStart?H:H*2)&&r-move+8>=min*H)l=move-8;
        if(r-l<min*H&&!why.equals("换房通过")&&!why.equals("收集进度")&&!why.equals("极限存档"))return;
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
        return build(lastFile,out,null);
    }
    int build(boolean lastFile,List<Clip> out,Point nextStart){
        gaps.clear();cuts.clear();wins.clear();bridges.clear();exits.clear();
        int cursor=0,deaths=0,room=endings(),exitIndex=0;
        List<int[]> sessions=sessions();
        for(int[] session:sessions){
            int s=session[0],e=session[1],start=s;
            List<Event> events=events(s,e);deaths+=events.size();
            Point origin=stable(start,e);
            for(int k=0;k<=events.size();k++){
                boolean last=k==events.size();
                Event ev=last?new Event(e,e,Detector.MISS):events.get(k);
                int stop=ev.death,at=-1;
                int until=k+1<events.size()?events.get(k+1).death:e;
                String reason="存档音";
                while(cursor<cues.length&&cues[cursor]<stop){
                    int f=cues[cursor++];
                    if(f<start+7||a[f].dimLevel>0)continue;
                    Point pos=stable(f,stop);
                    // Ignore a label briefly obscured by effects, but never
                    // use a position from another attempt to locate a cue.
                    for(int delta=1;delta<=4&&!pos.valid();delta++){
                        if(f-delta>=start&&a[f-delta].valid())pos=a[f-delta];
                        else if(f+delta<stop&&a[f+delta].valid())pos=a[f+delta];
                    }
                    if(!pos.valid()){
                        if(cfg.useCoords&&!last&&partialCheckpoint(start,stop,ev.spawn,until,f)>=0){
                            at=f;reason="存档音 + 坐标";
                        }
                        continue;
                    }
                    if(pos.dist(origin)<R)continue;
                    if(at>=0&&pos.dist(a[at])<R){
                        if(f-at<24&&a[start].count==0)at=f;
                        continue;
                    }
                    if(near(start,Math.min(start+6,f),pos,R*.8))continue;
                    if(at>=0&&f-at<21&&a[f-1].dist(pos)>.6)continue;
                    at=f;
                }
                if(cfg.useCoords&&!last&&ev.pos.valid()&&ev.pos.dist(origin)>R&&stop-start>=10){
                    boolean corroborated=k+1<events.size()&&ev.pos.dist(events.get(k+1).pos)<.52;
                    int match=-1;double best=.53;
                    for(int i=start+6;i<stop-1;i++){
                        double d=ev.pos.dist(a[i]);
                        if(d<best&&dist(i,i+1)<.52){match=i;best=d;}
                    }
                    if(match>0&&(best<.23||corroborated)){
                        if(at>=0&&Math.abs(match-at)<H){
                            if(match>at&&a[at].valid()&&ev.pos.dist(a[at])>R)at=match;
                            reason="存档音 + 坐标";
                        }else if(match>at&&match-start>=H*.55&&(corroborated||best<.13)&&!near(start,Math.min(start+8,match),ev.pos,R*.8)){
                            at=match;reason="复活坐标";
                        }
                    }
                }
                if(cfg.useCoords&&!last&&at<0&&stop-start>=H*.55){
                    int partial=partialCheckpoint(start,stop,ev.spawn,until,-1);
                    if(partial>=0){at=partial;reason="复活坐标";}
                }
                // A late audio peak belongs to the previous life only when
                // the approach and new respawn agree on the flag location.
                boolean immediate=!last&&cursor<cues.length&&cues[cursor]-stop<=5&&stop-start>=10&&
                        ev.pos.valid()&&origin.valid()&&ev.pos.dist(origin)>R&&
                        (near(stop-4,stop,ev.pos,.95)||k+1<events.size()&&ev.pos.dist(events.get(k+1).pos)<.35&&
                         near(stop-9,stop,ev.pos,1.8));
                if(immediate){cursor++;at=stop-1;reason="极限存档";}
                if(!last){
                    int item=Math.max(pickup(start,stop,ev.spawn,e,false),pickup(start,stop,ev.spawn,e,true));
                    if(item>=0&&item>=at-3){at=Math.max(at,item);reason="收集进度";}
                }
                boolean terminal=last&&session==sessions.get(sessions.size()-1);
                while(exitIndex<exits.size()&&exits.get(exitIndex)<=start)exitIndex++;
                int exit=-1;
                while(exitIndex<exits.size()&&exits.get(exitIndex)<=stop)exit=exits.get(exitIndex++);
                if(!last&&cfg.useCoords&&exit<0)exit=portal(start,stop,ev.pos);
                int finish=e;
                if(terminal){
                    while(finish>start+2&&dist(finish-1,e-1)<.05)finish--;
                    finish=e-finish>H*3?finish+H:e;
                }
                boolean continued=terminal&&nextStart!=null&&nextStart.count==a[e-1].count&&
                    nextStart.dist(a[e-1])<.18&&origin.valid()&&nextStart.dist(origin)>R&&settled(Math.max(start,e-9),e);
                Ending win=last?wins.get(e):null;
                if(win!=null){
                    int before=cuts.size();
                    add(s,start,win.end,"通关界面",true);
                    if(win.resume>0&&cuts.size()>before)
                        cuts.add(new Clip(src,win.resume/(double)H,win.until/(double)H,"通关结算",true));
                }else if(terminal&&(e==room||continued)){
                    add(s,start,finish,continued?"跨录屏接续":"换房通过",true);
                }else if(terminal&&cfg.tail&&(lastFile||at<0)&&e-start>=H*.6){
                    boolean moved=start==s;
                    for(int i=start;!moved&&i<finish;i++)moved=a[i].valid()&&a[i].dist(origin)>.65;
                    if(finish-start>H*.55&&moved)add(s,start,finish,lastFile?"末段 · 请确认":"收尾待确认",lastFile);
                }else if(exit>at){
                    add(s,start,exit,"换房通过",true);
                }else if(at>=0){
                    boolean atImpact=immediate||reason.equals("收集进度")&&stop-at<=6;
                    int end=Math.min(stop-(last?0:atImpact?1:2),at+(int)Math.rint(pad*H));
                    if(reason.equals("收集进度"))end=afterPickup(at,end,stop);
                    add(s,start,end,reason,true);
                }
                start=ev.spawn;origin=ev.pos;
            }
        }
        for(int i=cuts.size()-2;i>=0;i--){
            Clip c=cuts.get(i),n=cuts.get(i+1);
            if(!c.keep||!n.keep||c.why.equals("连续通过")||c.why.equals("通关界面")||c.why.equals("通关结算")||
               c.why.equals("收集进度")||c.why.equals("极限存档")||c.why.equals("换房通过")||c.why.equals("存档音 + 坐标")||
               n.why.equals("通关结算")||n.start-c.end<.25||c.end-c.start>=8)continue;
            int u=(int)Math.rint(c.start*H),v=(int)Math.rint(n.start*H),matches=0;
            for(int j=u;j<Math.min(u+6,a.length);j++){
                int votes=0;
                for(int m=v;m<Math.min(v+6,a.length);m++)if(dist(j,m)<R*.55)votes++;
                if(votes>=2&&++matches>=3){cuts.remove(i);break;}
            }
        }
        for(int i=1;i<cuts.size();i++){
            Clip prior=cuts.get(i-1),follow=cuts.get(i);
            if(!prior.why.equals("收集进度")||!follow.keep||follow.why.equals("通关结算")||follow.why.equals("连续通过"))continue;
            int start=(int)Math.rint(follow.start*H);
            int limit=(int)Math.floor((follow.end-Math.max(.65,min))*H);
            int join=repeatedApproach((int)Math.rint(prior.start*H),(int)Math.rint(prior.end*H),start,limit);
            if(join<=start)continue;
            int index=Arrays.binarySearch(cues,start);
            if(index<0)index=~index;
            // Replace the clip so the editor's restore operation also starts
            // at the automatically selected landing, not at the old spawn.
            if(index==cues.length||cues[index]>=join)
                cuts.set(i,new Clip(follow.source,join/(double)H,follow.end,follow.why,follow.keep));
        }
        out.addAll(cuts);return deaths;
    }
}
