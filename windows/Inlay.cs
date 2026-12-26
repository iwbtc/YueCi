using System.Windows;
using System.Windows.Media;

namespace SpikeCut;

// Draw in logical pixels so corner joinery retains its proportions on resize.
public sealed partial class Inlay : FrameworkElement
{
    public string Kind { get; set; } = "Frame";
    public Inlay() { IsHitTestVisible = false; Focusable = false; }
    static SolidColorBrush BrushOf(string code)
    {
        var b = (SolidColorBrush)new BrushConverter().ConvertFromString(code)!;
        b.Freeze(); return b;
    }
    static Geometry Shape(string data) { var g=Geometry.Parse(data);g.Freeze();return g; }
    static readonly Brush Gold=BrushOf("#F9C181"), Copper=BrushOf("#B98954"), Ember=BrushOf("#FE8054"),
        Dark=BrushOf("#09111B"), Jade=BrushOf("#79C4B6"), Patina=BrushOf("#58635D"), Night=BrushOf("#142532");
    static readonly Pen Engrave=new(Patina,.85), Wire=new(Copper,.95), Shine=new(Gold,1.15), DarkWire=new(BrushOf("#923D271B"),1);
    static readonly Geometry Key=Shape("M1 38 V15 H6 V6 H15 V1 H38 M5 29 V19 H11 V11 H19 V5 H29 M1 10 V1 H10 M14 14 H22 V9 H32");
    static readonly Geometry Curl=Shape("M0 0 H16 C26 0 24 9 19 9 H6 C0 9 2 4 6 4 H12 M16 9 H30 C36 9 38 5 42 5 H53 M24 0 H38 M44 0 H47");
    static readonly Geometry Small=Shape("M0 16 V6 H6 V0 H22 M4 12 V10 H10 V4 H15");
    static readonly Geometry Tip=Shape("M0 0 H12 L0 12 Z");
    static readonly Geometry Jewel=Shape("M0 -5 L4 0 0 5 -4 0 Z");
    static readonly Geometry Corner=Shape("M0 10 L10 0 H20 M4 13 L13 4 H23 M0 17 V12");
    static readonly Geometry Knot=Shape("M0 -19 L5 -10 0 -3 -5 -10 Z M0 -8 L7 0 0 8 -7 0 Z M0 3 L5 10 0 19 -5 10 Z");
    static void Diamond(DrawingContext dc,double x,double y,double scale,Brush fill)
    {
        dc.PushTransform(new MatrixTransform(scale,0,0,scale,x,y));dc.DrawGeometry(fill,null,Jewel);dc.Pop();
    }
    protected override void OnRender(DrawingContext d)
    {
        var w=ActualWidth;var h=ActualHeight;
        if(w<2 || h<2) return;
        if(Palette.Summer)
        {
            DrawSummer(d,w,h);
            return;
        }
        if(Palette.Paper)
        {
            if(Kind=="Rule")d.DrawLine(new Pen(Palette.Get("SoftLine"),1),new Point(0,h/2),new Point(w,h/2));
            return;
        }
        void Line(Pen pen,double a,double b,double x,double y)=>d.DrawLine(pen,new Point(a,b),new Point(x,y));
        if(Kind is "Spine" or "Joint" or "Rule")
        {
            bool vert=Kind=="Spine";
            var length=vert?h:w;
            if(length<25) return;
            if(vert)d.PushTransform(new MatrixTransform(0,1,-1,0,w/2,0));else d.PushTransform(new TranslateTransform(0,h/2));
            double mid=length/2;
            if(Kind=="Rule")
            {
                Line(Engrave,0,0,mid-10,0);Line(Engrave,mid+10,0,length,0);
                Diamond(d,mid,0,.75,Copper);
                Diamond(d,mid-7,0,.32,Jade);Diamond(d,mid+7,0,.32,Jade);
            }
            else
            {
                foreach(int dir in new[]{1,-1}){
                    d.PushTransform(new MatrixTransform(dir,0,0,1,dir>0?0:length,0));
                    Line(Engrave,10,0,mid-18,0); Line(Wire,15,0,59,0);
                    Diamond(d,7,0,.95,Copper); Diamond(d,18,0,.48,Gold);
                    Diamond(d,mid-26,0,.5,Jade);
                    d.Pop();
                }
                d.PushTransform(new TranslateTransform(mid,0));
                d.PushTransform(new RotateTransform(90));
                d.DrawGeometry(Night,Wire,Knot);
                Diamond(d,0,0,.95,Ember);Diamond(d,0,-10,.57,Jade);Diamond(d,0,10,.57,Jade);
                d.Pop();d.Pop();
            }
            d.Pop();return;
        }
        if(w<28 || h<23)return;
        if(Kind=="Header")
        {
            if(w<115)return;
            Line(Engrave,0,h/2,w,h/2);
            for (int i=0;i<2;i++)
            {
                d.PushTransform(new MatrixTransform(i==0?1:-1,0,0,i==0?1:-1,i==0?0:w,h/2));
                d.DrawGeometry(null,Wire,Curl);
                d.Pop();
            }
            Diamond(d,w/2,h/2,1,Jade);Diamond(d,w/2-10,h/2,.5,Copper);Diamond(d,w/2+10,h/2,.5,Copper);
            return;
        }
        bool title=Kind=="Cover", large=title || Kind=="Frame", primary=Kind=="Seal", chapter=Kind=="Scroll";
        if(large)
        {
            d.DrawRectangle(null,Engrave,new Rect(1,1,w-2,h-2));
            if(title) d.DrawRectangle(null,new Pen(BrushOf("#688D784F"),.9),new Rect(6,6,w-12,h-12));
            foreach(double y in new[]{1d,h-1}){
                Line(Wire,w*.5-34,y,w*.5+34,y);
                Diamond(d,w*.5,y,.93,Gold);
                Diamond(d,w*.5-10,y,.48,Ember);Diamond(d,w*.5+10,y,.48,Ember);
            }
        }
        else if(primary)
            d.DrawRoundedRectangle(null,DarkWire,new Rect(3,3,w-6,h-6),2,2);
        for (int i=0;i<4;i++)
        {
            var left=i%2==0;var top=i<2;
            d.PushTransform(new MatrixTransform(left?1:-1,0,0,top?1:-1,left?0:w,top?0:h));
            if(large){
                d.DrawGeometry(Dark,null,Tip);
                if(title){
                    d.DrawGeometry(null,Shine,Key);
                    d.PushTransform(new TranslateTransform(43,6));d.DrawGeometry(null,Wire,Curl);d.Pop();
                    Line(Wire,1,38,1,67);Line(Wire,1,1,1,10);
                    Diamond(d,1,72,.65,Gold);Diamond(d,6,6,.76,Ember);
                } else {
                    d.DrawGeometry(null,Shine,Small);
                    Line(Wire,21,0,63,0);Line(Wire,0,16,0,33);
                    Diamond(d,0,37,.55,Jade);Diamond(d,6,6,.7,Copper);
                }
            }else if(primary) {
                Line(DarkWire,0,8,8,0); Diamond(d,5,5,.58,Dark);
            }else if(chapter) {
                d.DrawGeometry(Dark,null,Tip);d.DrawGeometry(null,Shine,Corner);
                Line(Wire,0,11,0,19);Diamond(d,4,4,.56,Gold);
            }else{
                Line(Wire,0,10,0,0);Line(Wire,0,0,10,0);
                Diamond(d,3,3,.43,Copper);
            }
            d.Pop();
        }
    }
}
