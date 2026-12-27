using System.Windows;
using System.Windows.Media;

namespace SpikeCut;

// Drawn in keyboard-local units. The camera faces the player across the keys.
static class PawBoard {
 static SolidColorBrush Paint(byte r,byte g,byte b){var brush=new SolidColorBrush(Color.FromRgb(r,g,b));brush.Freeze();return brush;}
 static readonly Brush ink=Paint(32,31,57),shell=Paint(77,70,125),lilac=Paint(179,170,249),cap=Paint(248,248,255),
  pink=Paint(255,144,177),mint=Paint(108,247,215),honey=Paint(255,210,111),shadow=Paint(101,97,150);
 static readonly Dictionary<int,Rect> keys=[];
 static readonly MatrixTransform angle=new(1,.19,-.45,.94,104,168);
 static readonly DrawingGroup baseArt=Build();
 static void Box(DrawingContext d,Brush brush,double x,double y,double w,double h,double radius,Pen? pen=null)
  =>d.DrawRoundedRectangle(brush,pen,new(x,y,w,h),radius,radius);
 static DrawingGroup Build(){
  angle.Freeze();
  var art=new DrawingGroup();
  using(var d=art.Open()){
   var outline=new Pen(ink,5);
   Box(d,shell,0,7,438,119,16,outline);
   Box(d,lilac,0,0,438,118,16,outline);
   Box(d,ink,7,7,304,104,10);
   Box(d,ink,317,7,114,104,10);
   void Row(int row,params (int vk,double units)[] entries){
    double x=10;
    foreach(var (vk,units) in entries){
     double w=units*20-3,y=10+row*20;
     var color=vk switch{27=>pink,37 or 38 or 39 or 40=>mint,32=>honey,9 or 13 or 160 or 161=>pink,8 or 20 or 162 or 163 or 164 or 165 or 91 or 93=>lilac,_=>cap};
     Box(d,shadow,x+1.5,y+3,w,16,4);
     Box(d,color,x+1.5,y,w,15,4);
     keys[vk]=new(x+1.5,y,w,15);
     if(vk==32)Box(d,ink,x+w*.5-11,y+6,26,3,1.5);
     x+=units*20;
    }
   }
   Row(0,(39,1),(40,1),(37,1),(163,1),(165,1),(32,5),(164,1),(91,1),(93,1),(162,1.5));
   Row(1,(161,1),(38,1),(191,1),(190,1),(188,1),(77,1),(78,1),(66,1),(86,1),(67,1),(88,1),(90,1),(160,2.5));
   Row(2,(13,1.75),(222,1),(186,1),(76,1),(75,1),(74,1),(72,1),(71,1),(70,1),(68,1),(83,1),(65,1),(20,1.75));
   Row(3,(220,1),(221,1),(219,1),(80,1),(79,1),(73,1),(85,1),(89,1),(84,1),(82,1),(69,1),(87,1),(81,1),(9,1.5));
   Row(4,(8,1.5),(187,1),(189,1),(48,1),(57,1),(56,1),(55,1),(54,1),(53,1),(52,1),(51,1),(50,1),(49,1),(27,1));
   for(int i=0;i<10;i++)keys[96+i]=keys[48+i];
   // A little paw-shaped monitor and three status lamps.
   Box(d,shell,324,14,100,68,8);
   d.DrawEllipse(mint,null,new(374,55),17,11);
   foreach(var (x,y) in new[]{(353,43),(366,33),(382,33),(395,43)})
    d.DrawEllipse(mint,null,new(x,y),5,6);
   for(int i=0;i<3;i++)Box(d,new[]{pink,honey,mint}[i],326+i*34,89,27,13,5);
  }
  art.Freeze();return art;
 }
 public static void Draw(DrawingContext d,int[] held){
  d.PushTransform(angle);d.DrawDrawing(baseArt);
  foreach(var id in held){
   if(!keys.TryGetValue(id,out var key))continue;
   var color=Pad.ById[id].Right?pink:mint;
   key.Inflate(2,2);d.DrawRoundedRectangle(color,new Pen(ink,2),key,5,5);
   d.DrawEllipse(ink,null,new(key.X+key.Width/2,key.Y+key.Height/2),4,4);
  }
  if(held.Length>0){
   Box(d,ink,324,14,100,68,8);
   for(int i=0;i<9;i++){
    int h=9+(held[i%held.Length]*7+i*17)%46;
    Box(d,i%3==0?pink:mint,330+i*10,48-h/2d,7,h,3.5);
   }
  }
  d.Pop();
 }
}
