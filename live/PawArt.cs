using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
namespace SpikeCut;

static class PawArt {
 [ThreadStatic] static Dictionary<string,Brush>? colors;
 [ThreadStatic] static Dictionary<string,Geometry>? paths;
 static Brush ColorOf(string color){
  colors??=new();if(!colors.TryGetValue(color,out var b)){
   var c=(Color)ColorConverter.ConvertFromString("#"+color);
   b=new SolidColorBrush(c);b.Freeze();colors[color]=b;
  }
  return b;
 }
 const string Ink="342842",Pink="FF969C",Green="73EFD1";
 public static void DrawDesk(DrawingContext dc,int style,double width,double height,double left,double right){
  if(style==0)return;
  bool pink=style==1;
  var surface=new LinearGradientBrush(pink?Color.FromRgb(255,225,240):Color.FromRgb(255,254,249),
   pink?Color.FromRgb(255,193,217):Color.FromRgb(234,231,248),new Point(.5,0),new Point(.35,1));
  var shape=new StreamGeometry();
  using(var path=shape.Open()){
   path.BeginFigure(new(0,left),true,true);
   path.LineTo(new(width,right),true,false);path.LineTo(new(width,height),true,false);path.LineTo(new(0,height),true,false);
  }
  dc.DrawGeometry(surface,null,shape);
  dc.DrawLine(new Pen(ColorOf("35293D"),width*.008),new(0,left),new(width,right));
  dc.DrawLine(new Pen(Brushes.White,width*.003),new(0,left+width*.007),new(width,right+width*.007));
 }
 public static RenderTargetBitmap Draw(Pose s,int width,int height,bool white=true,int desk=0){
  string Milk=white?"FFFFFF":"FFFAE9",Ginger=white?"F5F8FF":"FFAD5C",Apricot=white?"D3DDF6":"FFD09A";
  var visual=new DrawingVisual();
  using(var dc=visual.RenderOpen()){
   dc.PushTransform(new ScaleTransform(width/420d,height/248d));
   Pen Line(string c,double w)=>new(ColorOf(c),w){LineJoin=PenLineJoin.Round,StartLineCap=PenLineCap.Round,EndLineCap=PenLineCap.Round};
   void P(string d,string fill="",string edge="",double w=5){
    paths??=new();if(!paths.TryGetValue(d,out var geom)){
     geom=Geometry.Parse(d);geom.Freeze();paths.Add(d,geom);
    }
    dc.DrawGeometry(fill==""?null:ColorOf(fill),edge==""?null:Line(edge,w),geom);
   }
   void E(double x,double y,double a,double b,string c,string edge="",double w=5)=>dc.DrawEllipse(ColorOf(c),edge==""?null:Line(edge,w),new(x,y),a,b);
   void Box(double x,double y,double w,double h,double r,string fill,string edge="",double stroke=3)=>dc.DrawRoundedRectangle(ColorOf(fill),edge==""?null:Line(edge,stroke),new Rect(x,y,w,h),r,r);
   void Star(double x,double y,double z,string fill){
    dc.PushTransform(new TranslateTransform(x,y));dc.PushTransform(new ScaleTransform(z,z));
    P("M0 -18 Q4 -3 15 0 Q3 4 0 18 Q-4 4 -15 0 Q-3 -3 0 -18Z",fill,Ink,3.5);dc.Pop();dc.Pop();
   }
   // Curled tail pivots independently behind the head.
   dc.PushTransform(new RotateTransform(s.Sway*2,307,175));
   const string tail="M288 171 C325 170 355 163 354 139 C352 120 323 121 331 101 C340 80 381 92 389 126 C400 174 354 199 306 198Z";
   P(tail,Ginger,Ink,7);P("M334 102 C341 86 365 93 375 105 L365 107 L368 117 L356 114 L355 127 Q350 120 338 116 Q330 111 334 102Z",Milk);
   P("M387 149 Q367 146 357 141 L355 150 Q367 159 383 162Z M373 174 Q356 167 349 161 L342 167 Q353 178 362 182Z",white?"CDD4F2":"D77744");
   dc.Pop();
   P("M101 201 C99 149 142 132 209 132 C281 132 323 151 321 201Z",Ginger,Ink,7);
   dc.PushTransform(new TranslateTransform((s.Right-s.Left)*.9,Math.Max(s.Left,s.Right)*1.5+s.Sway*.5));
   dc.PushTransform(new RotateTransform((s.Right-s.Left)*.55,205,117));
   const string face="M100 90 C99 61 97 15 113 12 Q125 8 165 41 Q207 28 250 42 C280 19 299 8 306 16 Q317 26 314 90 C335 131 312 162 270 169 Q204 181 142 168 C97 162 80 126 100 90Z";
   P(face,Milk,Ink,7);
   P("M103 89 C103 61 101 18 114 15 Q124 13 163 45 C156 79 122 97 103 89Z M250 45 Q299 7 304 20 Q314 36 311 91 Q262 91 250 45Z",Ginger);
   P("M114 68 Q111 31 119 29 L147 50 Q130 53 114 68Z M270 51 L296 30 Q302 33 300 68 Q286 56 270 51Z",Pink,"BF614B",3);
   if(!white)P("M173 43 Q183 71 190 40 M197 39 Q207 82 217 39 M225 40 Q231 64 242 44",Ginger);
   E(139,128,16,8,"FFB5A9");E(273,128,16,8,"FFB5A9");
   foreach(int x in new[]{161,251}){
    dc.PushTransform(new TranslateTransform(x,109));
    if(s.Blink)P("M-10 0 Q0 7 10 0","",Ink,6);
    else{E(0,0,10.8,15,Ink);E(-3,-5,3.8,4.6,"FFFFFF");E(3,6,2.5,2.6,"FFC274");}
    dc.Pop();
   }
   if(s.Left+s.Right>4)E(206,135,8,9,Pink,Ink,3.5);
   P("M188 125 Q198 137 206 123 Q214 137 224 125","",Ink,4.5);
   P("M201 118 Q206 115 211 118 Q207 126 201 118Z",Ink,Ink,2);
   P("M110 112 L81 105 M111 125 L82 129 M303 112 L331 103 M303 126 L331 130","",Ink,4);
   Star(119,76,1.02,Green);Star(139,65,.48,"FFE474");
   dc.Pop();dc.Pop();
   DrawDesk(dc,desk,420,248,150,198);
   Box(10,186,400,57,17,"1D2038",Ink,6);Box(11,181,398,57,16,Ink,"FFDEB6",4);
   for(int j=0;j<12;j++){
    double x=25+j*31;
    bool lit=j==3&&s.Left>=3||j==8&&s.Right>=3;
    Box(x,lit?197:191,27,17,5,lit?Green:j is 0 or 11?Pink:"D6D2F2");
    if(j==4)Box(x,214,120,15,5,"FFC06D");
    else if(j<4||j>7)Box(x,214,27,15,5,j is 1 or 10?Green:"9387BF");
   }
   for(int i=0;i<2;i++){
    int v=i==0?s.Left:s.Right;double x=i==0?133:279;
    dc.PushTransform(new TranslateTransform(x,158+v*7.0));
    dc.PushTransform(new RotateTransform((i==0?-1:1)*(16-4*v)));
    P("M-31 9 C-31 -27 -10 -32 8 -26 Q35 -19 31 11 Q28 28 0 25 Q-30 29 -31 9Z",Milk,Ink,6);
    P("M-26 13 Q-19 23 -10 19 Q0 23 14 18 L27 12 Q25 23 0 22 Q-23 24 -26 13Z",Apricot);
    P("M-10 14 L-10 23 M10 14 L10 23","",Ink,3.1);
    if(v<=1){E(0,0,9,6,"FFB2A2");E(-11,-9,3,3,"FFB2A2");E(0,-12,3,3,"FFB2A2");E(11,-9,3,3,"FFB2A2");}
    dc.Pop();dc.Pop();
    if(v>=3){Star(i==0?67:346,156,v==4?1:.72,i==0?Green:"FFE477");Star(i==0?49:367,173,.45,Milk);}
   }
   dc.Pop();
  }
  var bmp=new RenderTargetBitmap(width,height,96,96,PixelFormats.Pbgra32);
  bmp.Render(visual);bmp.Freeze();return bmp;
 }
}
