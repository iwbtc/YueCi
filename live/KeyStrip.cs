using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace SpikeCut;

// The strip has a fixed transparent extent for six wide keys. Only the visible chord is draggable.
readonly record struct KeyStrip(int X,int Y,int W,int H,double Align){
 public const int Custom=3,Hidden=4;
 public static KeyStrip Arrange(int width,int height,bool catOnLeft,int mode,double x,double y,double scale){
  if(mode==Hidden)return default;
  double normal=Math.Min(height*.062,width*.039);
  int h=Math.Max(2,2*(int)Math.Round(normal*Math.Clamp(scale,50,200)/200));
  h=Math.Min(h,Math.Max(2,(width/12)&~1));
  int w=h*12,pad=Math.Max(2,height/45);
  double anchor=mode switch{0=>catOnLeft?1:0,Custom=>Math.Clamp(x,0,1),_=>.5};
  // Leave the lower-left game chat buttons visible in the default layout.
  int left=mode==0?(catOnLeft?width-w-pad:Math.Min(height/10,width/12)):(int)Math.Round(anchor*(width-w));
  int top=mode switch{2=>pad,Custom=>(int)Math.Round(Math.Clamp(y,0,1)*(height-h)),_=>height-h-pad};
  return new(Math.Clamp(left,0,Math.Max(0,width-w))&~1,Math.Clamp(top,0,Math.Max(0,height-h))&~1,w,h,anchor);
 }
 static double Units(int id)=>Pad.ById[id].Text.Length switch{1=>1.06,2=>1.28,3=>1.5,4=>1.79,_=>2};
 public Rect Bounds(int[] lit){
  double width=lit.Sum(Units)*H;
  return new(X+(W-width)*Align,Y,width,H);
 }
 public RenderTargetBitmap Draw(int[] lit){
  var drawing=new DrawingVisual();
  using(var dc=drawing.RenderOpen()){
   var font=new Typeface(new FontFamily("Segoe UI, Microsoft YaHei UI"),FontStyles.Normal,FontWeights.Bold,FontStretches.Normal);
   var ink=new SolidColorBrush(Color.FromRgb(26,29,49));
   var stroke=new Pen(ink,.054*H);
   double x=Bounds(lit).X-X;
   foreach(int id in lit){
    var k=Pad.ById[id];double step=Units(id)*H,w=step-.14*H,r=.2*H;
    var tint=k.Right?Color.FromRgb(255,199,220):Color.FromRgb(135,241,213);
    dc.DrawRoundedRectangle(ink,stroke,new(x+.07*H,.09*H,w,.87*H),r,r);
    var fill=new LinearGradientBrush(k.Right?Color.FromRgb(255,232,242):Color.FromRgb(204,255,242),tint,90);
    dc.DrawRoundedRectangle(fill,stroke,new(x+.07*H,.04*H,w,.82*H),r,r);
    double size=H*(k.Text.Length switch{1=>.62,2=>.51,3=>.445,4=>.414,_=>.395});
    FormattedText Text(double pt)=>new(k.Text,CultureInfo.InvariantCulture,FlowDirection.LeftToRight,font,pt,ink,1);
    var label=Text(size);
    if(label.Width>w-.14*H)label=Text(size*(w-.14*H)/label.Width);
    dc.DrawText(label,new Point(x+(step-label.Width)*.5,.44*H-label.Height*.5));
    x+=step;
   }
  }
  var image=new RenderTargetBitmap(W,H,96,96,PixelFormats.Pbgra32);
  image.Render(drawing);image.Freeze();return image;
 }
}
