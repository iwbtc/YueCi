using System.Windows;
using System.Windows.Media;
namespace SpikeCut;

// Reusable vector ornaments, sized in DIPs. No bitmap resampling or per-frame layout.
public sealed partial class Inlay
{
    static class Sky
    {
        public static readonly Brush Pink=BrushOf("#FFA5D1"),Pearl=BrushOf("#FFF5FA"),Blue=BrushOf("#8DEDFF"),
            Honey=BrushOf("#FFDC86"),Lavender=BrushOf("#BCB6FF"),Navy=BrushOf("#181C41"),Ink=BrushOf("#44305A"),
            Ice=BrushOf("#DBF2FF"),Rose=BrushOf("#FC6DA9"),Soft=BrushOf("#807D84D6");
        public static Brush Wash(string a,string b,bool across=false)
        {
            var g=new LinearGradientBrush(BrushOf(a).Color,BrushOf(b).Color,across?0:90);
            g.Freeze();return g;
        }
        public static Pen Stroke(Brush b, double thickness=1)
        {
            var p=new Pen(b,thickness){StartLineCap=PenLineCap.Round,EndLineCap=PenLineCap.Round,LineJoin=PenLineJoin.Round};p.Freeze();return p;
        }
        public static readonly Pen Thread=Stroke(Soft), Silver=Stroke(BrushOf("#ABC3C8FF")),Light=Stroke(Pearl,.9),
            Candy=Stroke(Pink,1.25),Skyline=Stroke(Blue,1.1),Outline=Stroke(Ink,1.25),Shadow=Stroke(BrushOf("#A21B1741"),2.6);
        public static readonly Brush Blush=Wash("#FFF3F8","#FF77B7"),Frost=Wash("#F3FAFF","#8FACFF"),
            Ribbon=Wash("#FFD2EA","#F76EA8"),Face=Wash("#FFFFFF","#FFE4F3"),Gem=Wash("#FFF7B0","#FFAF4F"),
            Label=Wash("#53569B","#302C64"),Glaze=Wash("#8FEDFF","#FFB7DB",true);
        public static readonly Geometry
            Twinkle=Shape("M0 -7 Q.7 -.7 5.6 0 Q.7 .7 0 7 Q-.7 .7 -5.6 0 Q-.7 -.7 0 -7Z"),
            Star=Shape("M-1 -6 Q0 -8 1 -6 L2.5 -3 6 -2.3 Q8 -2 6.4 -.4 L4 2 4.5 5.6 Q4.8 7.4 3 6.45 L0 4.9 -3 6.45 Q-4.8 7.4 -4.5 5.6 L-4 2 -6.4 -.4 Q-8 -2 -6 -2.3 L-2.5 -3Z"),
            Heart=Shape("M0 6 C-3 3 -8 .3 -6 -4 Q-3 -7 0 -3 Q3 -7 6 -4 C8 .3 3 3 0 6Z"),
            Petal=Shape("M0 1 C-5 -4 -4.7 -10 -1.6 -10.3 L0 -8.5 1.6 -10.3 C4.7 -10 5 -4 0 1Z"),
            Loop=Shape("M0 0 C-8 -4 -16 -12 -18 -7 Q-22 1 -18 6 Q-15 9 0 2Z"),
            Tail=Shape("M0 1 Q-5 10 -16 11 L-12 15 -14 19 Q-2 15 2 3Z"),
            Wing=Shape("M0 1 Q-6 -6 -17 -6 Q-16 -2 -11 -1 L-14 0 Q-13 3 -7 3 L-9 4 Q-5 7 0 3Z"),
            Arc=Shape("M0 70 V18 Q0 0 18 0 H85"),
            Orbit=Shape("M5 54 C5 27 30 4 58 5"),
            CornerGleam=Shape("M0 29 V15 Q0 0 15 0 H39"),
            Head=Shape("M-11 -1 Q-12 -14 -8 -11 L-3 -7 Q0 -7.8 3 -7 L8 -11 Q12 -14 11 -1 C16 13 -16 13 -11 -1Z"),
            Smile=Shape("M-2.5 2 Q-1.6 3.7 0 1.7 Q1.6 3.7 2.5 2"),
            Ticket=Shape("M-12 -9 Q-12 -14 -7 -14 H7 Q12 -14 12 -9 V15 Q12 17 10 16 L0 12 -10 16 Q-12 17 -12 15Z"),
            Hem=Shape("M0 18 V10 Q0 0 10 0 H41 M4 14 V10 Q4 4 10 4 H24"),
            Crescent=Shape("M6 -7 C-6 -15 -14 4 -2 8 Q5 10 9 3 C0 8 -6 -3 6 -7Z");
    }
    static void Place(DrawingContext d,double x,double y,double k=1,double angle=0)
    {
        var m=Matrix.Identity;m.Scale(k,k);m.Rotate(angle);m.Translate(x,y);
        d.PushTransform(new MatrixTransform(m));
    }
    static void Mark(DrawingContext d,Geometry shape,Brush color,double x,double y,double k=1,double angle=0,Pen? pen=null)
    {
        Place(d,x,y,k,angle);d.DrawGeometry(color,pen,shape);d.Pop();
    }
    static void Spark(DrawingContext d,double x,double y,double k,Brush b)=>Mark(d,Sky.Twinkle,b,x,y,k);
    static void Dot(DrawingContext d,double x,double y,double r,Brush b)=>d.DrawEllipse(b,null,new Point(x,y),r,r);
    static void Blossom(DrawingContext d,double x,double y,double k,double angle)
    {
        Place(d,x,y,k,angle);
        for(int i=0;i<5;i++)
        {
            d.PushTransform(new RotateTransform(72*i));
            d.DrawGeometry(Sky.Blush,Sky.Light,Sky.Petal);
            d.DrawLine(Sky.Candy,new Point(0,0),new Point(0,-4.7));
            Dot(d,0,-4.6,.68,Sky.Pearl);
            d.Pop();
        }
        Dot(d,0,0,2.3,Sky.Honey);Dot(d,-.6,-.6,.85,Sky.Pearl);d.Pop();
    }
    static void Bow(DrawingContext d,double x,double y,double k,double angle,bool wings=false)
    {
        Place(d,x,y,k,angle);
        for(int i=-1;i<=1;i+=2)
        {
            d.PushTransform(new ScaleTransform(i,1));
            if(wings)d.DrawGeometry(Sky.Frost,Sky.Light,Sky.Wing);
            else {
                d.DrawGeometry(Sky.Ribbon,Sky.Light,Sky.Tail);
                d.DrawGeometry(Sky.Ribbon,Sky.Light,Sky.Loop);
                d.DrawEllipse(Sky.Rose,null,new Point(-11,1),5,1.65);
                d.DrawLine(Sky.Light,new Point(-16,-4),new Point(-12,-2));
            }
            d.Pop();
        }
        Mark(d,Sky.Heart,wings?Sky.Ribbon:Sky.Gem,0,0,1,0,Sky.Light);
        Dot(d,-3,-2,1,Sky.Pearl);d.Pop();
    }
    static void Kitten(DrawingContext d,double x,double y)
    {
        Place(d,x,y);
        d.DrawGeometry(Sky.Face,Sky.Outline,Sky.Head);
        for(int i=-1;i<=1;i+=2)
        {
            d.PushTransform(new ScaleTransform(i,1));
            d.DrawLine(Sky.Candy,new Point(8.7,-7.6),new Point(8.9,-4));
            d.DrawLine(Sky.Candy,new Point(8,-6.5),new Point(6.8,-5));
            d.DrawEllipse(Sky.Pink,null,new Point(7,3),2.2,1.1);
            d.DrawEllipse(Sky.Ink,null,new Point(4.8,.4),1.25,1.85);
            Dot(d,4.4,-.4,.43,Sky.Pearl);
            d.DrawLine(Sky.Outline,new Point(10.7,2.1),new Point(13.3,1.4));
            d.DrawLine(Sky.Outline,new Point(10,4),new Point(12.8,4.6));d.Pop();
        }
        d.DrawGeometry(null,Sky.Outline,Sky.Smile);
        Mark(d,Sky.Star,Sky.Gem,8,-7,.56,13,Sky.Light);
        Bow(d,0,8.6,.45,0);
        d.DrawLine(Sky.Candy,new Point(0,11),new Point(0,17));
        Mark(d,Sky.Star,Sky.Gem,0,19,.62,10,Sky.Light);d.Pop();
    }
    void DrawSummer(DrawingContext d,double w,double h)
    {
        void Line(Pen pen,double a,double b,double x,double y)=>d.DrawLine(pen,new Point(a,b),new Point(x,y));
        double cx=w/2,cy=h/2;
        if(Kind=="Cat"){Kitten(d,cx,cy);return;}
        if(Kind=="Seal"){
            if(w>58){ Spark(d,w-13,9,.78,Sky.Pearl);Spark(d,w-7,16,.36,Sky.Pearl); }
            return;
        }
        if(Kind=="Bookmark"){
            Mark(d,Sky.Ticket,Sky.Label,cx,cy,1,0,Sky.Candy);
            Mark(d,Sky.Star,Sky.Gem,cx+8,cy-13,.62,10,Sky.Light);
            Spark(d,cx-10,cy+11,.53,Sky.Blue);return;
        }
        if(Kind=="Spine"){
            if(h<90)return;
            Line(Sky.Thread,cx,14,cx,h-14);
            for(int i=0;i<2;i++){
                d.PushTransform(new MatrixTransform(1,0,0,i==0?1:-1,cx,i==0?0:h));
                Line(i==0?Sky.Candy:Sky.Skyline,0,18,0,37);
                Dot(d,0,26,2.3,Sky.Pearl);Dot(d,0,42,1.6,Sky.Lavender);
                Spark(d,0,52,.71,i==0?Sky.Blue:Sky.Pink);
                d.Pop();
            }
            Mark(d,Sky.Crescent,Sky.Gem,cx,11,.9,-22,Sky.Light);
            Spark(d,cx+4,8,.56,Sky.Pearl);Spark(d,cx-9,4,.32,Sky.Pink);
            Blossom(d,cx,h-10,.83,21);
            if(h<300)return;
            double y=h*.54;
            for(int i=-1;i<=1;i+=2) {
                Place(d,cx,y,1,i==1?0:180);
                d.DrawEllipse(Sky.Navy,Sky.Silver,new Point(0,-27),2.4,2.4);
                Dot(d,0,-35,1.1,Sky.Blue);Dot(d,0,-43,.95,Sky.Lavender);
                Spark(d,-6,-11,.5,Sky.Pink);d.Pop();
            }
            Mark(d,Sky.Twinkle,Sky.Navy,cx,y,1.65,0,Sky.Candy);
            Spark(d,cx,y,.86,Sky.Blue);return;
        }
        if(Kind is "Joint" or "Rule"){
            bool big=Kind=="Joint";
            double gap=big?24:9;
            if(w<gap*3)return;
            for(int dir=-1;dir<=1;dir+=2) {
                d.PushTransform(new MatrixTransform(dir,0,0,1,cx,cy));
                Line(Sky.Thread,gap,0,cx-10,0);
                if(big){
                    Line(Sky.Silver,30,0,65,0);
                    Dot(d,27,0,1.6,Sky.Pink);
                    Spark(d,39,0,.6,Sky.Pearl);
                    Spark(d,cx-8,0,.73,dir<0?Sky.Pink:Sky.Blue);
                    Dot(d,cx-17,0,1.6,Sky.Lavender);
                    Dot(d,cx-23,0,.85,Sky.Pearl);
                }else Dot(d,10,0,1.25,Sky.Lavender);
                d.Pop();
            }
            if(big)Bow(d,cx,cy,1.18,0,true);
            else Spark(d,cx,cy,.67,Sky.Pink);
            return;
        }
        if(Kind=="Sheet" && h>40){
            for(int i=0;i<2;i++){
                d.PushTransform(new MatrixTransform(i==0?1:-1,0,0,-1,i==0?0:w,h));
                d.DrawGeometry(null,Sky.Silver,Sky.Hem);
                Spark(d,6,6,.74,i==0?Sky.Pink:Sky.Blue);Dot(d,28,4,1.2,Sky.Lavender);
                Line(Sky.Thread,0,19,0,28);d.Pop();
            }
            return;
        }
        if(Kind=="TabHeart"){
            Mark(d,Sky.Heart,Sky.Ribbon,cx,cy,.86,0,Sky.Light);
            Spark(d,cx-10,cy,.45,Sky.Blue);Spark(d,cx+10,cy,.45,Sky.Blue);
            return;
        }
        if(Kind=="Banner"){
            Blossom(d,12,12,1,7);Blossom(d,28,7,.56,-16);Spark(d,9,30,.59,Sky.Pearl);
            Line(Sky.Light,w-86,1,w-60,1);Line(Sky.Light,w-69,1,w-69,26);
            Dot(d,w-69,14,2,Sky.Pink);Mark(d,Sky.Star,Sky.Gem,w-69,30,.83,12,Sky.Light);
            Spark(d,w-80,22,.5,Sky.Blue);
            return;
        }
        if(Kind=="Scroll"){
            for(int i=0;i<2;i++){
                d.PushTransform(new MatrixTransform(i==0?1:-1,0,0,i==0?1:-1,i==0?2:w-2,i==0?2:h-2));
                d.DrawGeometry(null,Sky.Silver,Sky.CornerGleam);
                Spark(d,6,6,.75,i==0?Sky.Pink:Sky.Blue);
                Dot(d,14,5,1,Sky.Pearl);d.Pop();
            }
            return;
        }
        if(Kind=="Twinkles"){
            Spark(d,50,17,.9,Sky.Pearl);Spark(d,24,53,.7,Sky.Blue);
            Spark(d,w-51,h-14,.93,Sky.Pearl);Spark(d,w-17,h-32,.63,Sky.Pink);return;
        }
        if(w<120 || h<60)return;
        bool hero=Kind=="Cover";
        for(int i=0;i<4;i++){
            bool left=i%2==0,top=i<2;
            d.PushTransform(new MatrixTransform(left?1:-1,0,0,top?1:-1,left?1:w-1,top?1:h-1));
            var edge=left==top?Sky.Candy:Sky.Skyline;
            var bright=left==top?Sky.Pink:Sky.Blue;
            if(hero){
                d.DrawGeometry(null,Sky.Shadow,Sky.Arc);
                d.DrawGeometry(null,edge,Sky.Arc);
                d.DrawGeometry(null,Sky.Light,Sky.Orbit);
                Spark(d,64,5,.68,Sky.Pearl);Dot(d,73,5,1.4,bright);Dot(d,79,5,.85,Sky.Pearl);
                Spark(d,5,61,.65,Sky.Pearl);Dot(d,5,70,1.15,bright);
                if(left && top){
                    Blossom(d,13,14,1.35,-15);Blossom(d,33,8,.67,17);
                    Mark(d,Sky.Petal,Sky.Blush,9,29,.95,196,Sky.Light);
                    Line(Sky.Light,15,27,15,67);
                    Dot(d,15,39,2.6,Sky.Pink);Dot(d,15,48,1.75,Sky.Pearl);
                    Mark(d,Sky.Star,Sky.Gem,15,70,1,10,Sky.Light);
                    Spark(d,26,63,.5,Sky.Blue);
                }else if(!left && top){
                    Bow(d,14,12,.94,30);
                    Mark(d,Sky.Petal,Sky.Blush,37,11,.93,-43,Sky.Light);
                }else if(!left) {
                    Blossom(d,10,10,.96,18);
                    Blossom(d,28,6,.52,-13);
                }else{
                    Mark(d,Sky.Star,Sky.Gem,11,11,1.04,-17,Sky.Light);
                    Spark(d,27,8,.75,Sky.Pearl);Dot(d,11,23,1.7,Sky.Blue);
                }
            }else{
                d.DrawGeometry(null,edge,Sky.CornerGleam);
                Line(Sky.Silver,41,0,55,0);
                Dot(d,60,0,1.4,bright);Dot(d,65,0,.8,Sky.Pearl);
                if(h>120){Line(Sky.Thread,0,31,0,49);Spark(d,0,52,.47,bright);}
                if(left==top){
                    Blossom(d,6,6,.78,20);
                    Mark(d,Sky.Petal,Sky.Blush,16,6,.6,75);
                }
                else {
                    Spark(d,6,6,1,Sky.Pearl);Spark(d,14,6,.46,Sky.Blue);Dot(d,6,15,1.4,Sky.Pink);
                }
            }
            d.Pop();
        }
    }
}
