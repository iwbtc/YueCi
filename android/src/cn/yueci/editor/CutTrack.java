package cn.yueci.editor;

import android.content.Context;
import android.graphics.*;
import android.os.Bundle;
import android.view.*;
import android.view.accessibility.AccessibilityNodeInfo;
import java.util.Collections;
import java.util.List;
import java.util.Locale;

/** The ruler scrubs within the viewport, the lower strip always scrubs the whole recording. */
final class CutTrack extends View {
    interface Listener {
        void seek(int index,double seconds);
        void trim(int index,double start,double end);
    }
    private final Listener listener;
    private final float dp,slop,doubleSlop;
    private final Paint paint=new Paint(Paint.ANTI_ALIAS_FLAG);
    private final DashPathEffect dash;
    private final RenderNode layers=new RenderNode("CutTrack");
    private boolean dirty=true;
    private int card,ink,dim,accent,pale,mark;
    private List<Clip> clips=Collections.emptyList();
    private int source=-1,selected=-1;
    private double duration,head,left,span;
    private float x0,width,top,bottom;

    CutTrack(Context c,Listener l){
        super(c);listener=l;
        dp=getResources().getDisplayMetrics().density;
        ViewConfiguration config=ViewConfiguration.get(c);
        slop=config.getScaledTouchSlop();doubleSlop=config.getScaledDoubleTapSlop();
        dash=new DashPathEffect(new float[]{4*dp,3*dp},0);
        colors(Color.WHITE,0xff142e2a,0xff526d65,0xff076e60,0xffe2f2ec);
        setMinimumHeight(Math.round(80*dp));setFocusable(true);setClickable(true);
        setContentDescription("录屏时间轴，拖动刻度定位，双击片段放大，拖动边缘调整切点");
    }
    void colors(int card,int ink,int dim,int accent,int pale){
        this.card=card;this.ink=ink;this.dim=dim;this.accent=accent;this.pale=pale;
        mark=Color.luminance(card)>.5?0xffc6383c:0xffffd665;
        redraw();
    }
    void bind(List<Clip> clips,int source,double duration,int selected,double time){
        if(!Double.isFinite(duration)||duration<0)duration=0;
        if(source!=this.source||duration!=this.duration){
            cancelTouch();lastTap=-1;
            this.source=source;this.duration=duration;left=0;span=duration;
        }
        this.clips=clips;
        if(target!=null&&(!valid(row)||target!=clips.get(row)))cancelTouch();
        this.selected=valid(selected)?selected:-1;
        playhead(time);redraw();
    }
    private boolean valid(int i){return i>=0&&i<clips.size()&&clips.get(i).source==source;}
    private static double clamp(double x,double lo,double hi){return Math.max(lo,Math.min(hi,x));}
    private void redraw(){dirty=true;invalidate();}
    void playhead(double seconds){
        head=clamp(seconds,0,duration);
        if(mode==IDLE&&(head<left||head>left+span))window(head,span,.28);
        else invalidate();
    }
    private void window(double anchor,double size,double fraction){
        span=clamp(size,Math.min(.5,duration),duration);
        left=clamp(anchor-span*fraction,0,duration-span);redraw();
    }
    void fit(){window(0,duration,0);}
    void zoom(double factor){
        if(span<=0)return;
        double pivot=head>=left&&head<=left+span?head:left+span/2;
        window(pivot,factor>0?span/factor:duration,(pivot-left)/span);
    }
    void focusClip(){if(valid(selected))focus(clips.get(selected));}
    private void focus(Clip c){window((c.start+c.end)*.5,(c.end-c.start)*1.5,.5);}
    @Override protected void onSizeChanged(int w,int h,int oldw,int oldh){
        x0=8*dp;width=w-2*x0;
        top=Math.min(24*dp,h*.29f);bottom=h-top;
        layers.setPosition(0,0,w,h);redraw();
    }
    private float x(double t){return x0+(float)((t-left)/span*width);}
    private float overview(double t){return x0+(float)(t/duration*width);}
    private double fraction(float x){return clamp((x-x0)/width,0,1);}
    private double at(float x){return clamp(left+fraction(x)*span,0,duration);}

    // Keep the stationary track in a display list. Playback redraws just the two cursors.
    @Override protected void onDraw(Canvas canvas){
        if(span<=0||width<=0||bottom<=top)return;
        if(canvas.isHardwareAccelerated()){
            if(dirty||!layers.hasDisplayList()){
                Canvas recording=layers.beginRecording();
                try{drawLayers(recording);}finally{layers.endRecording();}
                dirty=false;
            }
            canvas.drawRenderNode(layers);
        }else drawLayers(canvas);
        double position=mode==TRIM?(edge<0?a:b):head;
        float px=x(position);
        if(px>=x0-.5f&&px<=x0+width+.5f){
            line(canvas,px,top-5*dp,bottom+2*dp,card,3.6f);
            line(canvas,px,top-5*dp,bottom+2*dp,mark,1.8f);
            round(canvas,px-4*dp,top-8*dp,px+4*dp,top-dp,2,mark);
        }
        float py=(bottom+getHeight())/2;
        paint.setColor(card);canvas.drawCircle(overview(position),py,5*dp,paint);
        paint.setColor(mark);canvas.drawCircle(overview(position),py,3.5f*dp,paint);
    }
    private void line(Canvas c,float px,float y1,float y2,int color,float weight){
        paint.setColor(color);paint.setStrokeWidth(weight*dp);c.drawLine(px,y1,px,y2,paint);
    }
    private void round(Canvas c,float l,float t,float r,float b,float radius,int color){
        paint.setColor(color);c.drawRoundRect(l,t,r,b,radius*dp,radius*dp,paint);
    }
    private static int alpha(int color,int opacity){return (color&0x00ffffff)|(opacity<<24);}
    private void drawLayers(Canvas canvas){
        round(canvas,0,0,getWidth(),getHeight(),12,card);
        ruler(canvas);
        float mid=(getHeight()+bottom)/2;
        round(canvas,x0,top,x0+width,bottom,5,pale);
        round(canvas,x0,mid-3*dp,x0+width,mid+3*dp,3,alpha(dim,45));
        canvas.save();canvas.clipRect(x0,top,x0+width,getHeight());
        int active=mode==TRIM?row:selected;
        for(int i=0;i<clips.size();i++){
            Clip clip=clips.get(i);
            if(clip.source!=source)continue;
            boolean editing=mode==TRIM&&row==i;
            double start=editing?a:clip.start,end=editing?b:clip.end;
            float l=overview(start);
            round(canvas,l,mid-3*dp,Math.max(l+1,overview(end)),mid+3*dp,1,clip.keep?accent:dim);
            if(i!=active)drawClip(canvas,i,start,end,false);
        }
        if(valid(active)){
            Clip clip=clips.get(active);
            drawClip(canvas,active,mode==TRIM?a:clip.start,mode==TRIM?b:clip.end,true);
        }
        if(span<duration){
            float l=overview(left),r=overview(left+span);
            paint.setColor(alpha(card,155));
            canvas.drawRect(x0,mid-4*dp,l,mid+4*dp,paint);
            canvas.drawRect(r,mid-4*dp,x0+width,mid+4*dp,paint);
            paint.setStyle(Paint.Style.STROKE);paint.setStrokeWidth(1.4f*dp);
            round(canvas,l,mid-6*dp,Math.max(l+dp,r),mid+6*dp,2,ink);
            paint.setStyle(Paint.Style.FILL);
        }
        canvas.restore();
    }
    private static final double[] STEPS={.05,.1,.2,.5,1,2,5,10,15,30,60,120,300,600,900,1800,3600,7200,14400};
    private static String stamp(double t,int digits){
        long ms=Math.round(t*1000),s=ms/1000;
        String label=s>=3600?String.format(Locale.ROOT,"%d:%02d:%02d",s/3600,s/60%60,s%60)
            :String.format(Locale.ROOT,"%02d:%02d",s/60,s%60);
        return digits==0?label:label+String.format(Locale.ROOT,".%03d",ms%1000).substring(0,digits+1);
    }
    private void ruler(Canvas c){
        paint.setTypeface(Typeface.DEFAULT);paint.setTextSize(11*dp);paint.setColor(dim);
        if(mode==TRIM){
            String hint=(edge<0?"起点  ":"终点  ")+stamp(edge<0?a:b,3)+String.format(Locale.ROOT,"   ·   %.2f 秒",b-a);
            paint.setColor(ink);c.drawText(hint,(getWidth()-paint.measureText(hint))/2,14*dp,paint);
            return;
        }
        double desired=span*(duration>=3600?86:66)*dp/width,step=desired;
        for(double s:STEPS)if(s>=desired){step=s;break;}
        for(long i=(long)Math.floor(left/step);i*step<=left+span;i++){
            float px=x(i*step);
            for(int j=0;j<5;j++){
                float p=x((i+j*.2)*step);
                if(p>=x0&&p<=x0+width)line(c,p,top-(j==0?7:4)*dp,top-2*dp,alpha(dim,j==0?180:100),1);
            }
            if(px<x0)continue;
            String text=stamp(i*step,step>=1?0:step>=.1?1:2);
            paint.setColor(dim);
            if(px+paint.measureText(text)<=x0+width)c.drawText(text,px,14*dp,paint);
        }
    }
    private void drawClip(Canvas c,int i,double start,double end,boolean active){
        if(start>=left+span||end<=left)return;
        float l=Math.max(x0-12*dp,x(start)),r=Math.min(x0+width+12*dp,x(end));
        float t=top+dp,y=bottom-dp,mid=(t+y)/2;
        float w=Math.max(active?2*dp:1,r-l-dp),radius=Math.min(5,w/dp*.25f);
        boolean keep=clips.get(i).keep;
        int text=active&&keep?card:ink;
        round(c,l,t,l+w,y,radius,keep?(active?accent:alpha(accent,78)):alpha(dim,28));
        if(!keep){
            paint.setPathEffect(dash);paint.setStyle(Paint.Style.STROKE);
            paint.setStrokeWidth((active?2:1)*dp);
            round(c,l,t,l+w,y,radius,active?accent:dim);
            paint.setStyle(Paint.Style.FILL);paint.setPathEffect(null);
        }
        if(w>=16*dp){
            float grip=active?2.5f:1.5f;
            int color=active?text:alpha(text,142);
            for(int j=0;j<2;j++){
                float px=j==0?l+5*dp:l+w-5*dp;
                round(c,px-grip*dp/2,mid-9*dp,px+grip*dp/2,mid+9*dp,1,color);
            }
        }
        if(w<38*dp)return;
        paint.setTextSize(12*dp);paint.setTypeface(active?Typeface.DEFAULT_BOLD:Typeface.DEFAULT);
        String number=i<9?"0"+(i+1):Integer.toString(i+1);
        String label=number+(keep?String.format(Locale.ROOT,"  %.2f s",end-start):"  跳过");
        if(paint.measureText(label)+22*dp>w)label=number;
        float size=paint.measureText(label);
        if(size+20*dp>w)return;
        paint.setColor(text);c.drawText(label,l+(w-size)/2,mid-(paint.ascent()+paint.descent())/2,paint);
    }

    private static final int IDLE=0,DOWN=1,SCRUB=2,PAN=3,TRIM=4,PINCH=5,IGNORE=6;
    private int mode,row,edge,lastTap=-1;
    private long lastTime;
    private float downX,downY,lastX,lastY;
    private double origin,pinchTime,pinchSpan,pinchDistance,a,b,lower,upper,lastScrub;
    private Clip target;
    private boolean inLane(float y){return y>=top&&y<=bottom;}
    private int indexAt(double t){
        for(int i=0;i<clips.size();i++){
            Clip c=clips.get(i);
            if(c.source==source&&t>=c.start&&t<c.end)return i;
        }
        return -1;
    }
    // A tap selects by time alone. The wider handle hit area is only used once a drag begins.
    private void findHandle(){
        row=-1;edge=0;target=null;
        float best=Float.MAX_VALUE;
        for(int i=0;i<clips.size();i++){
            Clip c=clips.get(i);
            if(c.source!=source||c.end<=left||c.start>=left+span)continue;
            float l=x(c.start),r=x(c.end),dl=Math.abs(downX-l),dr=Math.abs(downX-r);
            float distance=Math.min(dl,dr);
            float radius=Math.min((i==selected?18:12)*dp,Math.max(2*dp,(r-l)*.28f));
            if(distance>radius||distance>best)continue;
            if(distance==best&&(distance==0?i!=selected:downX<l||downX>=r))continue;
            if(dl<=dr?l<x0:r>x0+width)continue;
            best=distance;row=i;edge=dl<=dr?-1:1;target=c;
        }
        if(target==null)return;
        a=target.start;b=target.end;
        lower=valid(row-1)?clips.get(row-1).end:0;
        upper=valid(row+1)?clips.get(row+1).start:duration;
        if(upper-lower<.1-1e-7)target=null;
    }
    private void drag(float px){
        double delta=(px-downX)/width*span;
        if(mode==TRIM){
            double time=(edge<0?target.start:target.end)+delta;
            time=Math.rint(time*30)/30d;
            if(edge<0)a=clamp(time,lower,b-.1);
            else b=clamp(time,a+.1,upper);
            redraw();
        }else if(mode==PAN){
            window(origin-delta,span,0);
        }else if(mode==SCRUB){
            double time=downY>bottom?fraction(px)*duration:at(px);
            if(time==lastScrub)return;
            lastScrub=time;
            if(time<left||time>left+span)window(time,span,.5);
            listener.seek(selected,time);
        }
    }
    private void tap(MotionEvent e){
        boolean lane=inLane(downY);
        double time=downY>bottom?fraction(downX)*duration:at(downX);
        int i=lane?indexAt(time):selected;
        boolean twice=lane&&i>=0&&i==lastTap&&e.getEventTime()-lastTime<=ViewConfiguration.getDoubleTapTimeout()
            &&Math.hypot(downX-lastX,downY-lastY)<=doubleSlop;
        lastTap=lane&&!twice?i:-1;lastTime=e.getEventTime();lastX=downX;lastY=downY;
        listener.seek(i,time);
        if(twice&&valid(i))focus(clips.get(i));
        performClick();
    }
    @Override public boolean performClick(){super.performClick();return true;}
    private void cancelTouch(){
        if(mode==TRIM)redraw();
        mode=IDLE;target=null;
        if(getParent()!=null)getParent().requestDisallowInterceptTouchEvent(false);
    }
    @Override public boolean onTouchEvent(MotionEvent e){
        if(!isEnabled()||span<=0||width<=0){cancelTouch();return false;}
        int action=e.getActionMasked();
        if(action==MotionEvent.ACTION_DOWN){
            if(getParent()!=null)getParent().requestDisallowInterceptTouchEvent(true);
            downX=e.getX();downY=e.getY();origin=left;mode=DOWN;target=null;lastScrub=Double.NaN;
            if(inLane(downY))findHandle();
            return true;
        }
        if(mode==IDLE)return false;
        if(action==MotionEvent.ACTION_CANCEL){cancelTouch();lastTap=-1;return true;}
        if(action==MotionEvent.ACTION_POINTER_DOWN||action==MotionEvent.ACTION_POINTER_UP){
            mode=action==MotionEvent.ACTION_POINTER_DOWN&&e.getPointerCount()==2?PINCH:IGNORE;
            lastTap=-1;target=null;redraw();
        }
        if(mode==PINCH&&e.getPointerCount()==2){
            float center=(e.getX(0)+e.getX(1))/2;
            double distance=Math.max(slop,Math.hypot(e.getX(0)-e.getX(1),e.getY(0)-e.getY(1)));
            if(action==MotionEvent.ACTION_POINTER_DOWN){
                pinchTime=at(center);pinchSpan=span;pinchDistance=distance;
            }else window(pinchTime,pinchSpan*pinchDistance/distance,fraction(center));
            return true;
        }
        if(action!=MotionEvent.ACTION_MOVE&&action!=MotionEvent.ACTION_UP)return true;
        if(mode==DOWN&&Math.abs(e.getX()-downX)>slop){
            lastTap=-1;
            mode=target!=null?TRIM:inLane(downY)&&span<duration?PAN:SCRUB;
        }else if(mode==DOWN&&Math.abs(e.getY()-downY)>slop){
            lastTap=-1;mode=IGNORE;
        }
        drag(e.getX());
        if(action==MotionEvent.ACTION_UP){
            int finished=mode;
            boolean changed=finished==TRIM&&(Math.abs(a-target.start)>1e-7||Math.abs(b-target.end)>1e-7);
            cancelTouch();
            if(changed)listener.trim(row,a,b);
            else if(finished==DOWN)tap(e);
        }
        return true;
    }
    @SuppressWarnings("deprecation") // The RangeInfo constructor requires API 30. YueCi also supports 29.
    @Override public void onInitializeAccessibilityNodeInfo(AccessibilityNodeInfo info){
        super.onInitializeAccessibilityNodeInfo(info);
        if(duration<=0||!isEnabled())return;
        info.setClassName("android.widget.SeekBar");
        info.setRangeInfo(AccessibilityNodeInfo.RangeInfo.obtain(AccessibilityNodeInfo.RangeInfo.RANGE_TYPE_FLOAT,0,(float)duration,(float)head));
        info.addAction(AccessibilityNodeInfo.AccessibilityAction.ACTION_SET_PROGRESS);
        info.addAction(AccessibilityNodeInfo.AccessibilityAction.ACTION_SCROLL_FORWARD);
        info.addAction(AccessibilityNodeInfo.AccessibilityAction.ACTION_SCROLL_BACKWARD);
    }
    @Override public boolean performAccessibilityAction(int action,Bundle args){
        if(isEnabled()&&duration>0){
            double by=Math.max(1/30d,span/100);
            if(action==AccessibilityNodeInfo.ACTION_SCROLL_FORWARD)listener.seek(selected,Math.min(duration,head+by));
            else if(action==AccessibilityNodeInfo.ACTION_SCROLL_BACKWARD)listener.seek(selected,Math.max(0,head-by));
            else if(action==AccessibilityNodeInfo.AccessibilityAction.ACTION_SET_PROGRESS.getId()&&args!=null){
                float value=args.getFloat(AccessibilityNodeInfo.ACTION_ARGUMENT_PROGRESS_VALUE,Float.NaN);
                if(!Float.isFinite(value))return false;
                listener.seek(selected,clamp(value,0,duration));
            }else return super.performAccessibilityAction(action,args);
            return true;
        }
        return super.performAccessibilityAction(action,args);
    }
}
