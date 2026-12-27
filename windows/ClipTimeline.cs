using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace SpikeCut;

// The lower strip always covers the whole source. The editing ruler can zoom in
// independently. Cache static geometry so playback only moves the playhead.
public sealed class ClipTimeline : FrameworkElement
{
    Movie? movie;
    int source=-1,selected=-1;
    IReadOnlyList<Cut> cuts=[];
    DrawingGroup? drawing;
    Cut? preview;
    double left,span,at;
    public ClipTimeline(){Cursor=Cursors.Hand;SnapsToDevicePixels=true;}
    double Duration=>movie?.Seconds??0;
    double MinSpan=>Math.Min(Duration,1);
    internal bool Zoomed=>span>0&&span<Duration-.00001;
    internal double Scale=>span>0?Duration/span:1;
    internal bool CanZoom=>span>MinSpan+.00001;
    internal double SecondsPerPixel=>span/Math.Max(1,ActualWidth);
    internal double TimeAt(double x)=>Math.Clamp(left+x*SecondsPerPixel,0,Duration);
    internal double ScreenX(double t)=>(t-left)/Math.Max(1e-10,SecondsPerPixel);
    double Overview(double t)=>ActualWidth*t/Duration;
    double Top=>21;
    double Bottom=>ActualHeight-22;
    internal void ResetView(){movie=null;preview=null;span=left=at=0;Redraw();}
    internal void Load(Movie? movie,int file,List<Cut> cuts,int selected,double at)
    {
        if(!ReferenceEquals(movie,this.movie)||file!=source){
            this.movie=movie;source=file;span=Duration;left=0;preview=null;
        }
        this.cuts=cuts;this.selected=selected;Follow(at);Redraw();
    }
    internal void Preview(Cut? next){if(preview!=next){preview=next;Redraw();}}
    internal void Follow(double time)
    {
        at=time;
        if(Zoomed&&preview==null&&!IsMouseCaptured&&(time<left||time>left+span)){
            left=Math.Clamp(time-span*.28,0,Duration-span);Redraw();
        }
        InvalidateVisual();
    }
    internal void ChangeZoom(double factor,double x)
    {
        if(Duration<=0)return;
        x=Math.Clamp(x,0,ActualWidth);
        double focus=TimeAt(x);
        span=factor>0?Math.Clamp(span/factor,MinSpan,Duration):Duration;
        left=Math.Clamp(focus-x*SecondsPerPixel,0,Duration-span);
        Redraw();
    }
    internal void FrameClip(Cut c)
    {
        span=Math.Clamp(c.Length*1.5,MinSpan,Duration);
        left=Math.Clamp((c.Start+c.End-span)/2,0,Duration-span);
        Redraw();
    }
    void Redraw(){drawing=null;InvalidateVisual();}
    internal bool InLane(Point p)=>p.Y>=Top-1&&p.Y<=Bottom+2;
    internal (int Row,int Edge) Hit(Point point)
    {
        if(!InLane(point))return (-1,0);
        // At a split, grab the side under the pointer. At the exact seam prefer the selection.
        int row=-1,edge=0,inside=-1;double best=double.MaxValue;
        for(int i=0;i<cuts.Count;i++){
            var c=cuts[i];if(c.Source!=source)continue;
            double a=ScreenX(c.Start),b=ScreenX(c.End);
            if(a>ActualWidth+6||b< -6)continue;
            if(point.X>=a&&point.X<b)inside=i;
            double l=Math.Abs(point.X-a),r=Math.Abs(point.X-b),near=Math.Min(l,r);
            double hit=Math.Min(i==selected?7:5,Math.Max(1.5,(b-a)*.27));
            bool tie=near==best&&(near==0?i==selected:point.X>=a&&point.X<b);
            if(near<=hit&&(near<best||tie)){
                row=i;best=near;edge=l<=r?-1:1;
            }
        }
        return row<0?(inside,0):(row,edge);
    }
    static Brush ColorOf(string key)=>Palette.Get(key);
    static Pen Line(Brush color,double width=1)=>new(color,width);
    static readonly Typeface digits=new("Consolas");
    FormattedText Text(string label,Brush color,double size=11)=>new(label,CultureInfo.InvariantCulture,
        FlowDirection.LeftToRight,digits,size,color,VisualTreeHelper.GetDpi(this).PixelsPerDip);
    protected override void OnRender(DrawingContext dc)
    {
        base.OnRender(dc);
        dc.DrawRectangle(Brushes.Transparent,null,new Rect(RenderSize));
        if(movie==null||Duration<=0||ActualWidth<10||Bottom<=Top||span<=0)return;
        if(drawing==null){
            drawing=new DrawingGroup();
            using var group=drawing.Open();
            DrawLayers(group);
        }
        dc.DrawDrawing(drawing);
        double x=ScreenX(at);
        if(x<0||x>ActualWidth)return;
        var mark=ColorOf("Mark");
        dc.DrawLine(Line(ColorOf("Base"),3),new(x,13),new(x,Bottom+3));
        dc.DrawLine(Line(mark,1.6),new(x,13),new(x,Bottom+3));
        dc.DrawRoundedRectangle(mark,null,new(x-4,10,8,7),2,2);
    }
    void DrawLayers(DrawingContext dc)
    {
        var width=ActualWidth;var h=Bottom-Top;
        var dim=ColorOf("Dim");var accent=ColorOf("Accent");var channel=ColorOf("Channel");
        dc.DrawRoundedRectangle(channel,null,new(0,Top,width,h),5,5);
        dc.DrawRoundedRectangle(channel,null,new(0,ActualHeight-11,width,6),3,3);
        double desired=SecondsPerPixel*86;
        double[] intervals=[.1,.2,.5,1,2,5,10,15,30,60,120,300,600,900,1800,3600,7200,14400];
        double step=intervals.FirstOrDefault(n=>n>=desired,Math.Max(desired,14400));
        var tick=Line(dim);
        for(double t=Math.Floor(left/step)*step;t<left+span;t+=step){
            double x=ScreenX(t);
            for(int k=0;k<5;k++){
                double m=ScreenX(t+step*k/5);
                dc.DrawLine(tick,new(m,k==0?12:16),new(m,19));
            }
            string label=TimeSpan.FromSeconds(t).ToString(t>=3600?@"h\:mm\:ss":step>=1?@"mm\:ss":@"mm\:ss\.f");
            var stamp=Text(label,dim);
            if(x>=-1&&x+stamp.Width<width)dc.DrawText(stamp,new(x+2,0));
        }
        for(int i=0;i<cuts.Count;i++){
            var c=cuts[i];if(c.Source!=source)continue;
            if(i==selected&&preview!=null)c=preview;
            var a=Overview(c.Start);
            dc.DrawRectangle(c.Keep?accent:dim,null,new(a,ActualHeight-11,Math.Max(1,Overview(c.End)-a),6));
            if(i!=selected)DrawClip(dc,c,i,false);
        }
        if(selected>=0&&selected<cuts.Count&&cuts[selected].Source==source)
            DrawClip(dc,preview??cuts[selected],selected,true);
        if(Zoomed){
            var a=Overview(left);var b=Overview(left+span);
            dc.PushOpacity(.58);
            dc.DrawRectangle(ColorOf("Base"),null,new(0,ActualHeight-12,a,8));
            dc.DrawRectangle(ColorOf("Base"),null,new(b,ActualHeight-12,Math.Max(0,width-b),8));
            dc.Pop();
            dc.DrawRoundedRectangle(null,Line(ColorOf("Mark"),1.2),new(a,ActualHeight-14,Math.Max(2,b-a),12),2,2);
        }
    }
    void DrawClip(DrawingContext dc,Cut c,int i,bool active)
    {
        double x=ScreenX(c.Start),right=ScreenX(c.End);
        if(right<=0||x>=ActualWidth)return;
        double w=Math.Max(active?2:1,right-x-.6),h=Bottom-Top-2;
        var fill=ColorOf(c.Keep?"Accent":"Dim");
        var body=new Rect(x,Top+1,w,h);
        double r=Math.Min(4,w/4);
        dc.PushOpacity(!c.Keep ? .13 : active ? .98 : .42);
        dc.DrawRoundedRectangle(fill,null,body,r,r);
        dc.Pop();
        if(!c.Keep||active){
            var pen=Line(active?ColorOf("ClipNow"):fill,active?1.4:1);
            if(!c.Keep)pen.DashStyle=DashStyles.Dash;
            dc.DrawRoundedRectangle(null,pen,body,r,r);
        }
        if(w>36){
            var ink=ColorOf(active&&c.Keep?"PrimaryText":"Text");
            string label=c.Keep?$"{i+1:00}":$"{i+1:00}  跳过";
            if(w>104&&c.Keep)label+=$"  {c.Length:0.00}s";
            var caption=Text(label,ink,12);
            if(caption.Width+20<w)dc.DrawText(caption,new(x+(w-caption.Width)/2,Top+(h-caption.Height)/2+1));
        }
        if(w>=13){
            var ink=ColorOf(active&&c.Keep?"PrimaryText":"Text");
            var grip=Line(ink,active?2:1);
            dc.PushOpacity(active?1:.55);
            foreach(double xx in new[]{x+4,right-4})dc.DrawLine(grip,new(xx,Top+8),new(xx,Bottom-8));
            dc.Pop();
        }
    }
}
