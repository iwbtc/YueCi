package cn.yueci.editor;

import android.media.Image;
import android.graphics.Rect;
import android.content.Context;
import java.nio.*;
import java.io.*;
import java.util.*;

final class Detector {
    static final int HZ=30,WIDTH=168,ROW=50,EXTRA_ROWS=2,MAX_SHIFT=EXTRA_ROWS+2;
    static final int HEIGHT=(4+MAX_SHIFT)*ROW;
    final float[] model;
    final int[] pixel=new int[WIDTH*HEIGHT];
    final float[] hidden=new float[32];
    static final class Point {
        final int count,dimLevel,item1,item2; final double x,y;
        final boolean result;
        Point(int n,double x,double y){this(n,x,y,0);}
        Point(int n,double x,double y,int dim){this(n,x,y,dim,false);}
        Point(int n,double x,double y,int dim,boolean result){
            this(n,x,y,dim,result,-1,-1);
        }
        Point(int n,double x,double y,int dim,boolean result,int item1,int item2){
            count=n;this.x=x;this.y=y;dimLevel=dim;this.result=result;
            this.item1=item1;this.item2=item2;
        }
        Point withResult(boolean value){return new Point(count,x,y,dimLevel,value,item1,item2);}
        boolean valid(){return x>=0 && y>=0;}
        double dist(Point b){
            if(!valid()||!b.valid())return 1e4;
            double dx=x-b.x,dy=y-b.y;
            return Math.sqrt(dx*dx+dy*dy);
        }
    }
    static final Point MISS=new Point(-1,-1,-1);
    final ArrayList<Point> frames=new ArrayList<>();
    final ArrayList<Double> saves=new ArrayList<>();
    final ArrayList<SoundMatch.Hit> hits=new ArrayList<>();
    static float[] resource(Context context,String name,int length)throws IOException{
        byte[] bytes=new byte[length*4];
        try(DataInputStream in=new DataInputStream(context.getAssets().open(name))){in.readFully(bytes);}
        float[] a=new float[length];ByteBuffer.wrap(bytes).order(ByteOrder.LITTLE_ENDIAN).asFloatBuffer().get(a);return a;
    }
    Detector(Context ctx)throws IOException{this(resource(ctx,"model.bin",12716));}
    Detector(float[] net){model=net;}
    final float[] input=new float[384];
    int digit(int x,int y){return digit(x,y,255,0);}
    int digit(int x,int y,int ink,int floor){
        if(ink<255)floor=ink/3;
        float gain=1f/(ink-floor);
        int z=0;
        for(int r=0;r<24;r++)for(int u=0;u<16;u++)
            input[z++]=Math.min(1f,Math.max(0f,(pixel[(y+r)*WIDTH+x+u]-floor)*gain));
        for(int h=0;h<32;h++){
            float v=model[12288+h];int j=h*384;
            for(int i=0;i<384;i++)v+=model[j++]*input[i];
            hidden[h]=Math.max(0,v);
        }
        float top=-Float.MAX_VALUE;int best=11;
        for(int n=0;n<12;n++){
            float v=model[12704+n];for(int h=0;h<32;h++)v+=model[12320+n*32+h]*hidden[h];
            if(v>top){top=v;best=n;}
        }
        return best;
    }
    // Match Reader.cs: white labels over bright bricks need a higher cutoff
    // than dark HUDs. Softened strokes must still survive resampling.
    int coordinateFloor(int y){
        int visible=0,bright=0;
        boolean glare=false;
        for(int x=44;x<105;x+=3){
            int above=pixel[(y-1)*WIDTH+x],below=pixel[(y+25)*WIDTH+x];
            if(above>60)visible++;
            if(below>60)visible++;
            if(above>120)bright++;
            if(below>120)bright++;
            if(above>=170||below>=170)glare=true;
        }
        if(visible<3)return 0;
        if(bright<3)return 145;
        int white=0,peak=0;
        for(int row=y;row<y+24;row+=2)for(int x=44;x<102;x+=2){
            int v=pixel[row*WIDTH+x];
            if(v>=240&&++white>=10&&!glare)return 215;
            if(v>=252&&++peak>=25)return 225;
        }
        return white>=10?215:0;
    }
    double coord(int y){return coord(y,0);}
    double coord(int y,int floor){
        int level=coordinateFloor(y);
        if(level>floor){
            double value=readNumber(y,level);
            if(value>=0)return value;
        }
        return readNumber(y,floor);
    }
    double readNumber(int y,int floor){
        int whole=0;
        for(int i=0;i<=3;i++){
            int n=digit((int)Math.rint(44+16.5*i),y,255,floor);
            if(n==11)return i==0?-1:whole;
            if(n==10){
                if(i==0)return -1;
                double out=whole,f=.1;
                for(int j=0;j<2;j++){
                    int v=digit((int)Math.rint(52.25+16.5*(i+j)),y,255,floor);
                    if(v>=10)break;
                    out+=v*f;f*=.1;
                }return out;
            }
            whole=whole*10+n;
        }
        return -1;
    }
    // The diagonal divider in e.g. "26 / 120" tells us both the number
    // of digits and the brightness of the coloured challenge counter.
    int counterInk;
    int limit(int y,boolean item){
        int best=13,length=-1,ink=255;
        for(int n=item?0:1;n<=(item?3:5);n++){
            int hits=0,total=0;
            for(int row=3;row<=22;row++){
                int x=66+(1650*n+1630-27*row)/100;
                int i=(y+row)*WIDTH+x;
                int center=Math.max(pixel[i],Math.max(pixel[i-1],pixel[i+1]));
                int left=Math.min(pixel[i-2],pixel[i-3]),right=Math.min(pixel[i+2],pixel[i+3]);
                if(center<88||center-left<19||center-right<19||2*center-left-right<65||
                        hits>0&&Math.abs(center-total/hits)>32)continue;
                total+=center;hits++;
            }
            if(hits<=best)continue;
            // The right side of a zero can resemble a challenge slash.
            // Check for the matching left side of the loop.
            int leftStroke=0,cell=(int)Math.rint(66+16.5*n);
            for(int row=7;row<=17;row++){
                int offset=(y+row)*WIDTH+cell,peak=0;
                for(int j=1;j<=6;j++)peak=Math.max(peak,pixel[offset+j]);
                if(peak>=total/hits-35&&peak-pixel[offset+8]>38)leftStroke++;
            }
            if(leftStroke>=8)continue;
            length=n;ink=total/hits;best=hits;
        }
        counterInk=ink>210?255:ink;
        return length;
    }
    int item(int y){
        load(66,134,y,y+24);
        int digits=limit(y,true);
        if(digits<=0)return digits; // 0 is an empty numerator, -1 an unreadable row.
        int count=0;
        for(int i=0;i<digits;i++){
            int d=digit((int)Math.rint(66+16.5*i),y,counterInk,0);
            if(d>=10)return -1;
            count=count*10+d;
        }
        return count;
    }
    int mean(int x,int y){
        int v=0;for(int i=y;i<y+4;i++)for(int j=x;j<x+4;j++)v+=pixel[i*WIDTH+j];return v/16;
    }

    boolean hasStroke(int x,int y,int white){
        // Require contrast on both sides of the stroke, below the area
        // where a scrolling comment can overlap an otherwise empty cell.
        int rows=0,threshold=2*white/3,contrast=white/10;
        for(int i=6;i<22;i++){
            int start=(y+i)*WIDTH+x;
            for(int j=start+2;j<start+14;j++){
                int v=pixel[j];
                if(v<threshold||v-pixel[j-2]<contrast||v-pixel[j+2]<contrast)continue;
                if(v*4<3*white&&Math.max(pixel[j-2],pixel[j+2])>white/2)continue;
                if(++rows>=8)return true;
                break;
            }
        }
        return false;
    }
    // Only reject light scenery if the digit itself is bright throughout.
    int counterFloor(int x,int y){
        int margins=0;
        for(int row=y+7;row<=y+17;row+=5){
            if(pixel[row*WIDTH+x]>=90)margins++;
            if(pixel[row*WIDTH+x+15]>=90)margins++;
        }
        if(margins<2)return 0;
        int ink=255;
        for(int row=y+7;row<=y+17;row+=5){
            int peak=0;
            for(int j=1;j<15;j++)peak=Math.max(peak,pixel[row*WIDTH+x+j]);
            if(peak<175)return 0;
            ink=Math.min(peak,ink);
        }
        return ink-105;
    }
    // A crop under evaluation must not teach the active one a different row.
    // Keep only the extra space between the clock and the coordinate labels.
    static final class RowTracker {int extra,remaining;}
    static final int NO_ROW=Integer.MIN_VALUE;
    int findLabels(int offset,RowTracker tracker,int level){
        boolean recent=tracker!=null&&tracker.remaining>0;
        int expected=offset+(recent?tracker.extra:0);
        if(expected< -ROW||expected>MAX_SHIFT*ROW)expected=offset;
        int best=NO_ROW,score=0;
        boolean partial=false;
        // Try the expected pair first. Only load the label strokes, then
        // pass a single pair of numbers to the classifier.
        for(int k=-2;k<=MAX_SHIFT;k++){
            int shift=k==-2?expected:k*ROW;
            if(k!=-2&&shift==expected)continue;
            load(20,35,126+shift,140+shift);
            load(25,30,184+shift,190+shift);
            int cross=0,stem=0;
            for(int i=0;i<14;i++){
                int left=22+(7*Math.min(i,13-i)+5)/10,right=54-left;
                int row=(126+i+shift)*WIDTH;
                cross+=pixel[row+left]+pixel[row+right]-pixel[row+left-2]-pixel[row+right+2];
            }
            for(int i=184;i<=189;i++){
                int row=(i+shift)*WIDTH;
                stem+=2*pixel[row+27]-pixel[row+25]-pixel[row+29];
            }
            if(k==-2&&recent&&(cross>=5*level||stem>=3*level))partial=true;
            if(cross<5*level||2*stem<5*level)continue;
            int strength=Math.min(cross,2*stem);
            if(strength>score){score=strength;best=shift;}
            if(k==-2&&strength>=8*level)break;
        }
        if(best!=NO_ROW&&tracker!=null){
            tracker.extra=best-offset;
            tracker.remaining=HZ/2;
        }
        return best==NO_ROW&&partial?expected:best;
    }
    Point read(){return read(null);}
    Point read(RowTracker tracker){
        if(tracker!=null&&tracker.remaining>0)tracker.remaining--;
        int clock=-1;
        for(int y=0;y<=EXTRA_ROWS*ROW;y+=ROW){
            load(27,48,y+21,y+45);
            int head=mean(30,y+21)+mean(40,y+21);
            if(head<335){
                // An obscured skull still needs the eye sockets, bright
                // bridge and chin and a matching clock just below it.
                if(mean(36,y+33)<196||mean(29,y+33)>60||mean(44,y+33)>60)continue;
                load(36,40,y+44,y+48);
                if(mean(36,y+44)<196)continue;
                load(29,48,y+ROW+29,y+ROW+45);
                if(mean(29,y+ROW+33)+mean(44,y+ROW+33)<380||
                        mean(36,y+ROW+29)>=199||mean(36,y+ROW+41)>=210||
                        mean(35,y+ROW+35)<=185)continue;
                head=2*mean(36,y+44);
            }
            int eyes=mean(29,y+33)+mean(44,y+33);
            if(eyes>365&&mean(36,y+29)<199&&mean(36,y+41)<210&&mean(35,y+35)>185&&mean(27,y+25)>120)clock=y;
            if(eyes>185||head-eyes<270)continue;
            int count=0;
            load(66,WIDTH,y+20,y+44);
            int digits=limit(y+20,false);
            for(int i=0;i<(digits>0?digits:6);i++){
                int x=(int)Math.rint(66+16.5*i);
                if(digits<0&&i>0&&!hasStroke(x,y+20,head/2))break;
                int d=digit(x,y+20,counterInk,digits<0?counterFloor(x,y+20):0);
                if(d>=10){if(digits>0)count=0;break;}
                count=count*10+d;
            }
            return position(count>0?count:-2,y,y,digits>0?145:0,tracker);
        }
        if(clock>=0)return position(0,clock-ROW,clock,0,tracker);
        for(int y=0;y<=EXTRA_ROWS*ROW;y+=ROW){
            int level=(mean(30,y+21)+mean(40,y+21))/2;
            if(level<20||level>167)continue;
            int eyes=(mean(29,y+33)+mean(44,y+33))/2;
            boolean skull=eyes*3<level;
            boolean timer=eyes>=level&&mean(36,y+29)*10<eyes*9&&mean(36,y+41)*10<eyes*9&&mean(35,y+35)*5>=eyes*4;
            if((skull||timer)&&findLabels(skull?y:y-ROW,null,level)!=NO_ROW)
                return new Point(-1,-1,-1,level);
        }
        return MISS;
    }
    Point position(int count,int offset,int counters,int floor,RowTracker tracker){
        int y=findLabels(offset,tracker,220);
        double xCoord=-1,yCoord=-1;
        if(y!=NO_ROW){
            load(44,135,y+120,y+147);
            load(44,135,y+170,y+197);
            xCoord=coord(y+121,floor);yCoord=coord(y+171,floor);
        }
        return new Point(count,xCoord,yCoord,0,false,
                counters>=ROW?item(20):-1,counters>=2*ROW?item(20+ROW):-1);
    }
    static final int[] gray=new int[256];
    static {for(int i=0;i<256;i++)gray[i]=Math.min(255,Math.max(0,Math.round((i-16)*255f/219)));}
    static final class Axis {
        final int[] off;int size;
        int[] index;float[] weight;
        Axis(int count){off=new int[count+1];}
        void prepare(int input){
            size=input;
            int n=off.length-1,at=0;
            if(index==null||index.length<input+2*n){index=new int[input+2*n];weight=new float[index.length];}
            double ratio=input/(double)n;
            for(int i=0;i<n;i++){
                off[i]=at;
                if(ratio<=1){
                    double center=Math.min(input-1,Math.max(0,(i+.5)*ratio-.5));
                    int p=(int)center;
                    index[at]=p;weight[at++]=(float)(1-(center-p));
                    if(center>p){index[at]=p+1;weight[at++]=(float)(center-p);}
                }else{
                    double left=i*ratio,right=(i+1)*ratio;
                    for(int j=(int)left;j<right&&j<input;j++){
                        index[at]=j;weight[at++]=(float)((Math.min(j+1,right)-Math.max(j,left))/ratio);
                    }
                }
            }
            off[n]=at;
        }
    }
    final Axis cols=new Axis(WIDTH),rows=new Axis(HEIGHT);
    ByteBuffer plane;
    int stride,step,base;
    boolean direct;
    void load(int x0,int x1,int y0,int y1){
        if(plane==null)return; // Already-normalized test input.
        for(int y=y0;y<y1;y++){
            int first=y*WIDTH;
            if(direct){
                int p=base+y*stride;
                for(int x=x0;x<x1;x++)pixel[first+x]=gray[plane.get(p+x*step)&255];
            }else{
                for(int x=x0;x<x1;x++){
                    float l=0;
                    for(int j=rows.off[y];j<rows.off[y+1];j++){
                        int p=base+rows.index[j]*stride;
                        float r=0;
                        for(int i=cols.off[x];i<cols.off[x+1];i++)
                            r+=cols.weight[i]*(plane.get(p+cols.index[i]*step)&255);
                        l+=rows.weight[j]*r;
                    }
                    pixel[first+x]=Math.max(0,Math.min(255,Math.round((l-16)*255f/219)));
                }
            }
        }
    }
    HudLayout layout,trial;
    boolean stretched;
    int totalTicks,missed,confirmed,probeTick,trialFrames,oldScore,newScore;
    Point lastOld,lastNew;
    Point decode(HudLayout area,int origin){
        base=origin+area.y*stride+area.x*step;
        direct=area.cw==WIDTH&&area.ch==HEIGHT;
        if(!direct&&(area.cw!=cols.size||area.ch!=rows.size)){cols.prepare(area.cw);rows.prepare(area.ch);}
        return read(area.tracker);
    }
    static int quality(Point q,Point previous){
        if(!q.valid()||q.count<0)return 0;
        return previous!=null&&previous.count==q.count&&q.dist(previous)<.8?3:1;
    }
    Point readPlane(ByteBuffer data,int origin,int pitch,int increment,int w,int h,int mode)throws IOException{
        boolean changed=layout==null||layout.w!=w||layout.h!=h||layout.mode!=mode;
        int tick=probeTick++;
        // A recording may start in a 16:9 lobby and then switch to a
        // stretched 16:10 level. Check again even after a confident start.
        boolean periodic=tick>0&&(tick%(5*HZ)==0||tick==Math.round(totalTicks*.61));
        if(changed||mode==0&&trial==null&&(missed>=10||periodic)){
            HudLayout candidate=HudLayout.find(data,origin,pitch,increment,w,h,mode);
            if(changed||candidate.score>=45&&confirmed<25){
                layout=candidate;trial=null;confirmed=0;
            }else if(candidate.score>=45&&(layout.cw!=candidate.cw||layout.ch!=candidate.ch||
                    layout.x!=candidate.x||layout.y!=candidate.y)){
                trial=candidate;lastOld=lastNew=null;trialFrames=oldScore=newScore=0;
            }
            missed=0;
        }
        plane=data;stride=pitch;step=increment;
        try{
            Point q=decode(layout,origin);
            // A single bright menu or an overlay should not replace the
            // active layout. Compare short trajectories on both crops.
            if(trial!=null){
                Point alternative=decode(trial,origin);
                oldScore+=quality(q,lastOld);newScore+=quality(alternative,lastNew);
                lastOld=q;lastNew=alternative;
                if(++trialFrames>=6){
                    if(newScore>=8&&newScore>=oldScore+3){
                        layout=trial;q=alternative;confirmed=0;
                    }
                    trial=null;
                }
            }
            stretched=layout.wide!=1;
            if(q.valid()&&q.count>=0){missed=0;confirmed++;}
            else if(q.dimLevel>0)missed=0;else missed++;
            return q;
        }finally{plane=null;}
    }
    // Mirror Reader.cs ResultScreen on the Y plane. Only fetch the points
    // needed by each test instead of scaling the whole frame on the phone.
    static final class ResultScreen {
        final ByteBuffer data;
        final int origin,pitch,step,width,height;
        final boolean fits;
        int scale;
        ResultScreen(ByteBuffer data,int origin,int pitch,int step,HudLayout hud){
            this.data=data;this.pitch=pitch;this.step=step;
            // The normalized HUD and the statistics patch both span half
            // the game height. Retain the same crop rounding as the scanner.
            height=hud.ch;
            width=HudLayout.even(height*hud.wide);
            fits=height>=2&&width>=2&&height<=hud.h&&width<=hud.w;
            this.origin=origin+(hud.h-height)/2*pitch+(hud.w-width)/2*step;
        }
        // The same 150 x 150 area-resampled patch as Scanner.cs. Compute only
        // requested pixels so matching the overlay never copies a video frame.
        int at(int x,int y){
            int left=x*width,right=left+width,top=y*height,bottom=top+height;
            long sum=0;
            for(int j=top/150;j*150<bottom;j++){
                int v=0,base=origin+pitch*j;
                for(int i=left/150;i*150<right;i++){
                    int weight=Math.min(right,(i+1)*150)-Math.max(left,i*150);
                    v+=weight*(data.get(base+i*step)&255);
                }
                sum+=(long)v*(Math.min(bottom,(j+1)*150)-Math.max(top,j*150));
            }
            return Math.max(0,Math.min(255,Math.round((sum/(float)width/height-16)*255f/219)));
        }
        int p(int x,int y){
            return at((7500+x*scale)/100,(7500+y*scale)/100);
        }
        boolean match(){return matchRating()||matchStatistics();}
        boolean matchRating(){
            if(!fits)return false;
            for(scale=80;scale<=165;scale+=5){
                if(p(-12,-3)>95||p(12,-9)>95||p(0,41)>95)continue;
                int left=p(-26,-3),right=p(26,-9);
                if(Math.min(left,right)<108||Math.max(left,right)<184)continue;
                if(p(-22,-3)<105||p(22,-9)<105||p(-33,-3)<105||p(33,-9)<105||
                   p(-26,-14)<105||p(26,2)<105||p(-34,-14)>95||p(34,2)>95||
                   p(-43,-3)>95||p(43,-9)>95)continue;
                if(p(-8,41)+p(-24,41)<166||p(8,41)+p(24,41)<300||
                   p(-24,31)>95||p(24,31)>95)continue;
                int text=0;
                for(int x=-15;x<=15;x+=2)for(int y=-45;y<=-43;y++)if(p(x,y)>110)text++;
                if(text>=6)return true;
            }
            return false;
        }
        int row(int index,int spacing){return 76+(int)Math.rint((index-3)*spacing*.5);}
        boolean matchStatistics(){
            if(!fits)return false;
            // Six rows contract around the fourth row during the reveal.
            // The first four have coloured numbers and the last two white
            // verdicts. Requiring both rejects ordinary menu button stacks.
            for(int spacing=22;spacing<=44;spacing++){
                int x=spacing*5/4;
                boolean aligned=true;
                for(int i=0;i<6;i++){
                    int mid=row(i,spacing),left=at(75-x,mid);
                    if(left<94||left>144||Math.abs(left-at(75+x,mid))>13){aligned=false;break;}
                    if(i==5)break;
                    int gap=(mid+row(i+1,spacing))/2;
                    if(at(75-x,gap)<193||at(75+x,gap)<193||at(75,gap)<193){aligned=false;break;}
                }
                if(!aligned)continue;
                int objectives=0,verdicts=0;
                for(int i=0;i<6;i++){
                    int mid=row(i,spacing),bg=at(75-x,mid),ink=0,bright=0;
                    for(int y=mid-spacing/10;y<=mid+spacing/10;y++){
                        for(int j=75-spacing/2;j<=75+spacing/2;j++){
                            int value=at(j,y);
                            if(Math.abs(value-bg)>12)ink++;
                            if(value>178)bright++;
                        }
                    }
                    if(i<4&&ink>=6&&bright<4)objectives++;
                    if(i>=4&&bright>=6)verdicts++;
                }
                if(objectives>=3&&verdicts==2)return true;
            }
            return false;
        }
    }
    static final int STATISTICS_TAIL=8*HZ;
    int ratingStart=-1,ratingUntil;
    // Scanner.cs starts a rating probe only after real play. A trophy
    // room may flash just one readable position after a short fade.
    boolean beforeRating(int first){
        if(first<3)return false;
        Point last=frames.get(first-1);
        if(last.count==0&&last.valid()&&first>=HZ){
            int j=first-2;
            while(j>=0&&frames.get(j).count==0&&last.dist(frames.get(j))<.05)j--;
            if(j<first-HZ&&(j<0||frames.get(j).count==-1))return false;
        }
        if(last.count>=0&&frames.get(first-2).count!=-1&&frames.get(first-3).count!=-1)return true;
        if(!last.valid())return false;
        for(int j=first-2;j>=Math.max(2,first-2*HZ);j--){
            int count=frames.get(j).count;
            if(count>=0&&frames.get(j-1).count==count&&frames.get(j-2).count==count)return true;
        }
        return false;
    }
    boolean briefRating(int from,int to){
        for(int i=from;i<to;){
            if(!frames.get(i).result){i++;continue;}
            int start=i++;
            while(i<to&&frames.get(i).result)i++;
            if(i-start>=2||i==to)return i-start<=HZ/2;
        }
        return false;
    }
    // Read the center during this decode, without a second seek. Only a
    // brief first rating justifies checking behind a longer leaderboard.
    boolean probeRating(int tick){
        if(ratingStart<0){
            ratingStart=tick;
            while(ratingStart>0&&frames.get(ratingStart-1).count==-1)ratingStart--;
            ratingUntil=beforeRating(ratingStart)?ratingStart+5*HZ:ratingStart;
        }
        if(tick>=ratingUntil&&ratingUntil==ratingStart+5*HZ)
            ratingUntil=briefRating(ratingStart,ratingUntil)?ratingStart+Planner.RESULT_POPUP_FRAMES:ratingStart;
        return tick<ratingUntil;
    }
    // A short interruption returning to the same attempt is only known
    // after decoding its far edge. Exclude it just like ResultWindows.
    void discardMenuRatings(){
        for(int i=0;i<frames.size();){
            if(frames.get(i).count!=-1){i++;continue;}
            int start=i,dim=0;
            while(i<frames.size()&&frames.get(i).count==-1){
                if(frames.get(i).dimLevel>0)dim++;
                i++;
            }
            int length=i-start;
            if(length<2||start>0&&i<frames.size()&&length<2*HZ&&(length<=10||dim>=.4*length)
                    &&frames.get(i).count==frames.get(start-1).count)
                for(int k=start;k<i;k++)if(frames.get(k).result)frames.set(k,frames.get(k).withResult(false));
        }
    }
    void frame(Image image,int tick,int mode)throws IOException{
        Rect crop=image.getCropRect();
        Image.Plane y=image.getPlanes()[0];ByteBuffer data=y.getBuffer();
        int pitch=y.getRowStride(),increment=y.getPixelStride();
        int origin=data.position()+crop.top*pitch+crop.left*increment;
        framePlane(data,origin,pitch,increment,crop.width(),crop.height(),tick,mode);
    }
    void framePlane(ByteBuffer data,int origin,int pitch,int increment,int w,int h,int tick,int mode)throws IOException{
        probeTick=tick;
        Point q=readPlane(data,origin,pitch,increment,w,h,mode);
        Point previous=!frames.isEmpty()&&tick-frames.size()<12?frames.get(frames.size()-1):MISS;
        while(frames.size()<tick)frames.add(previous);
        if(q.count!=-1)ratingStart=-1;
        if(q.valid()&&q.count>=0){
            if(tick>=totalTicks-STATISTICS_TAIL&&
                    new ResultScreen(data,origin,pitch,increment,layout).matchStatistics())q=q.withResult(true);
        }else if(q.count==-1&&probeRating(tick)&&
                new ResultScreen(data,origin,pitch,increment,layout).match())q=q.withResult(true);
        if(tick==frames.size()-1){frames.set(tick,q);return;}
        frames.add(q);
    }
    // Challenge results keep the HUD visible. A frozen suffix and at least
    // three consecutive detections are required before replacing those points.
    static void confirmStatistics(List<Point> frames){
        int size=frames.size();
        if(size==0)return;
        int begin=Math.max(0,size-STATISTICS_TAIL),still=size;
        Point last=frames.get(size-1);
        if(last.count>=0&&last.valid()){
            while(still>begin&&frames.get(still-1).count==last.count&&frames.get(still-1).dist(last)<.08)still--;
        }
        if(size-still<6)still=size;
        for(int i=begin;i<size;){
            Point q=frames.get(i);
            if(q.count<0||!q.result){i++;continue;}
            if(i<still){frames.set(i++,q.withResult(false));continue;}
            int first=i++;
            while(i<size&&frames.get(i).count>=0&&frames.get(i).result)i++;
            for(int j=first;j<i;j++)
                frames.set(j,i-first>=3?new Point(-1,-1,-1,0,true):frames.get(j).withResult(false));
        }
    }
    void validate(int ticks)throws IOException{
        while(frames.size()>ticks)frames.remove(frames.size()-1);
        if(frames.isEmpty()||frames.size()+HZ<ticks*.97)throw new IOException("视频读取提前结束，请检查录屏是否完整。");
        int good=0;
        for(Point p:frames)if(p.valid()&&p.count>=0)good++;
        if(good<Math.min(25,frames.size()*.4))
            throw new IOException("找不到左上角的死亡次数与 X、Y 坐标。请调整游戏布局，确认录屏中显示了这些信息。");
        // Cached frames already carry confirmed statistics as blank results.
        if(probeTick>0)discardMenuRatings();
        confirmStatistics(frames);
    }
    int deaths;
    void selectSaves(ScanRules rules){
        saves.clear();
        if(rules.useAudio)for(SoundMatch.Hit hit:hits)if(hit.score>=rules.threshold)saves.add(hit.time);
    }
    int plan(int source,boolean last,ScanRules rules,List<Clip> out){
        selectSaves(rules);
        return deaths=new Planner(frames,saves,source,rules).build(last,out);
    }
    void plan(int source,boolean last,double min,double pad,List<Clip> out){
        deaths=new Planner(frames,saves,source,min,pad).build(last,out);
    }
}
