using System.Runtime.InteropServices;
namespace SpikeCut;

record PawOptions(bool Enabled=false,int Corner=1,int Size=1,int[]? Keys=null,string? SkinFile=null,bool UseLocal=false,bool White=true,double X=.5,double Y=.5,double WidthPercent=0,int Desk=2,int LabelMode=0,double LabelX=.5,double LabelY=.92,double LabelScale=100){
 [System.Text.Json.Serialization.JsonIgnore] public double Scale=>WidthPercent>0?Math.Clamp(WidthPercent,5,50):Size switch{0=>14,2=>24.5,_=>18.5};
 [System.Text.Json.Serialization.JsonIgnore] public LocalSkin? Skin{get;init;}
 [System.Text.Json.Serialization.JsonIgnore]
 public int[] Selected=> (Keys??Pad.Game).Where(Pad.ById.ContainsKey).Distinct().ToArray();
}
record Pad(int Id,string Text,bool Right){
 static IEnumerable<Pad> Layout(){
  yield return new(27,"Esc",false);
  for(int i=0;i<12;i++)yield return new(112+i,"F"+(i+1),i>=6);
  yield return new(192,"~",false);
  foreach(char c in "1234567890")yield return new(c,c.ToString(),"67890".Contains(c));
  yield return new(189,"-",true);yield return new(187,"=",true);yield return new(8,"Back",true);
  yield return new(9,"Tab",false);
  foreach(char c in "QWERTYUIOP")yield return new(c,c.ToString(),"YUIOP".Contains(c));
  yield return new(219,"[",true);yield return new(221,"]",true);yield return new(220,"\\",true);
  yield return new(20,"Caps",false);
  foreach(char c in "ASDFGHJKL")yield return new(c,c.ToString(),"HJKL".Contains(c));
  yield return new(186,";",true);yield return new(222,"'",true);yield return new(13,"Enter",true);
  yield return new(160,"Shift",false);
  foreach(char c in "ZXCVBNM")yield return new(c,c.ToString(),"NM".Contains(c));
  yield return new(188,",",true);yield return new(190,".",true);yield return new(191,"/",true);
  yield return new(161,"RShift",true);
  yield return new(162,"Ctrl",false);yield return new(164,"Alt",false);yield return new(32,"Space",false);
  yield return new(165,"RAlt",true);yield return new(163,"RCtrl",true);
  yield return new(37,"←",true);yield return new(38,"↑",true);yield return new(40,"↓",true);yield return new(39,"→",true);
  yield return new(45,"Ins",true);yield return new(46,"Del",true);yield return new(36,"Home",true);
  yield return new(35,"End",true);yield return new(33,"PgUp",true);yield return new(34,"PgDn",true);
  for(int i=0;i<10;i++)yield return new(96+i,"N"+i,true);
  yield return new(106,"N×",true);yield return new(107,"N+",true);yield return new(109,"N-",true);
  yield return new(110,"N.",true);yield return new(111,"N/",true);
 }
 public static readonly Pad[] All=Layout().ToArray();
 public static readonly Dictionary<int,Pad> ById=All.ToDictionary(k=>k.Id);
 public static readonly Dictionary<int,string> Actions=new(){
  ['W']="上",['S']="下",['A']="左",['D']="右",['J']="跳跃",['L']="物品",
  ['O']="交互",['R']="重生",['K']="使用道具",['N']="小跳",[9]="功能键",[27]="功能键"
 };
 public static readonly int[] Game=Actions.Keys.ToArray();
 public static readonly int[] Common=[..Game,37,39,38,40,160,161,162,163,32,90,88,67,13,219,221,189,187,220,186,222,188,190,191,192];
}
readonly record struct PawFrame(double At,int[] Down);
readonly record struct Pose(int Left,int Right,bool Blink,int Sway,int[] Lit);
sealed class PawTrack(PawOptions options){
 [DllImport("user32.dll")]static extern IntPtr GetForegroundWindow();
 [DllImport("user32.dll")]static extern short GetAsyncKeyState(int vKey);
 static bool Down(int k)=>(GetAsyncKeyState(k)&0x8000)!=0;
 readonly List<PawFrame> frames=[];
 readonly int[] selected=options.Selected;
 public void Observe(IntPtr game,long start,CancellationToken ct){
  // Only the current visual chord matters. No text translation, hooks or keystroke files.
  int[] previous=[];List<int> current=[];bool stayed=false;
  while(!ct.IsCancellationRequested){
   current.Clear();
   bool focused=GetForegroundWindow()==game;
   if(focused){
    foreach(int id in selected){
     var flags=GetAsyncKeyState(id);
     // Physical down state is authoritative. A recent-press hint may catch a short tap
     // between samples, but must never be used on entry or return to the game.
     if(flags<0||(stayed&&(flags&1)!=0&&!previous.Contains(id)))current.Add(id);
    }
    focused=GetForegroundWindow()==game;
    if(!focused||(Down(17)&&(Down(119)||Down(120)))||(Down(18)&&Down(9)))current.Clear();
   }
   if(!previous.AsSpan().SequenceEqual(CollectionsMarshal.AsSpan(current))){
    previous=current.ToArray();frames.Add(new((AudioTap.Now-start)/1e7,previous));
   }
   stayed=focused;
   if(ct.WaitHandle.WaitOne(focused?5:24))break;
  }
 }
#if DEBUG
 public void Demo(double length){
  int[][] cycle=[['A','J'],['D','N'],['W','O'],['S','K'],['L'],['R'],[9],[27],[219,221],[189,187]];
  int n=0;for(double t=0;t<length;t+=.52){frames.Add(new(t,cycle[n++%cycle.Length]));frames.Add(new(t+.32,[]));}
 }
#endif
 public static Pose State(int[] held,double now,Dictionary<int,double> taps){
  // Released keys only affect the next 150 ms of animation.
  foreach(var (id,time) in taps)if(now-time>=.15&&!held.Contains(id))taps.Remove(id);
  var lit=held.Concat(taps.Where(k=>now-k.Value<.08).Select(k=>k.Key)).Distinct().OrderByDescending(id=>taps.GetValueOrDefault(id,-1)).Take(6).ToArray();
  int Paw(bool right){
   var side=lit.Where(id=>Pad.ById[id].Right==right);
   double age=now-taps.Where(k=>Pad.ById[k.Key].Right==right).Select(k=>k.Value).DefaultIfEmpty(-5).Max();
   return age<.055?4:side.Any()?3:age<.11?2:age<.15?1:0;
  }
  return new(Paw(false),Paw(true),now%3.8>3.68,(int)Math.Round(3*Math.Sin(now*3)),lit);
 }
 // Each cut starts on its own original clock. A held key carries over only if physically down at that source time.
 public IEnumerable<Pose> Slice(double start,int count,double fps){
  int lo=0,hi=frames.Count;
  while(lo<hi){int m=(lo+hi)/2;if(frames[m].At<start)lo=m+1;else hi=m;}
  var prev=lo==0?Array.Empty<int>():frames[lo-1].Down;var last=new Dictionary<int,double>();
  for(int i=0;i<count;i++){
   double now=start+i/fps;
   while(lo<frames.Count&&frames[lo].At<=now+.5/fps){
    var f=frames[lo++];foreach(int id in f.Down)if(!prev.Contains(id))last[id]=f.At;prev=f.Down;
   }
   yield return State(prev,now,last);
  }
 }
}
