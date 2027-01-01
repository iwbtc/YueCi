namespace SpikeCut;
class Entry {
 [STAThread]static void Main(string[] args){
  CultureInfo.DefaultThreadCurrentCulture=CultureInfo.InvariantCulture;
#if DEBUG
  if(args.Length<4){new System.Windows.Application().Run(new PanelWindow());return;}
  var log=Path.GetFullPath(args[1]);void Log(object x)=>File.AppendAllText(log,x+"\n");
  try{
   using var stop=new CancellationTokenSource();
   if(args[0]=="preview"){
    var targets=Target.Find();
    foreach(var capture in targets)Log($"{capture.Hwnd} {capture.Label}");
    if(targets.FirstOrDefault(t=>t.Active) is Target live){
     int count=0;
     GamePreview.Read(live,(frame,w,h)=>{
      Log($"Preview {++count}: {w} x {h}");if(count>=4)stop.Cancel();
     },stop.Token).GetAwaiter().GetResult();
    }
    return;
   }
   string? skinPath=args.FirstOrDefault(a=>a.EndsWith(".json",StringComparison.OrdinalIgnoreCase));
   var skin=skinPath==null?null:new LocalSkin(skinPath);
   if(skin!=null){
    Log($"Skin layers: {skin.Count}");
    foreach(var key in Pad.All)skin.Draw(new(0,0,false,0,[key.Id]),340,200);
   }
   var paws=new PawOptions(args.Contains("cat")){Skin=skin};
   if(args.Contains("desk"))paws=paws with{Desk=1,WidthPercent=22.5};
   if(args.Contains("hidekeys"))paws=paws with{LabelMode=KeyStrip.Hidden};
   if(args.Contains("bigkeys"))paws=paws with{LabelScale=200};
   if(args.Contains("smallkeys"))paws=paws with{LabelScale=50};
   if(args.Contains("movekeys"))paws=paws with{LabelMode=KeyStrip.Custom,LabelX=.3,LabelY=.18};
   if(args.Contains("place"))paws=paws with{Corner=4,Size=2,X=.25,Y=.35};
   // Exclude the replay buffer and the benchmark duration (also 60/120).
   var flags=args.Skip(args[0]=="bench"?5:4);
   int fps=flags.Contains("cpu")||flags.Contains("30")?30:flags.Contains("60")?60:
    flags.Contains("100")?100:flags.Contains("120")?120:50;
   var s=new Session(new(Path.GetDirectoryName(log)!,Fps:fps,Buffer:int.Parse(args[2]),Cpu:args.Contains("cpu"),Remix:args.Contains("mix"),Paws:paws),r=>Log(r));
   if(args[0]=="test")Log(s.Simulate(Path.GetFullPath(args[3]),default));
   else if(args[0]=="bench"){
    var w=Target.Find().Single(t=>t.Pid==int.Parse(args[3]));var clock=Stopwatch.StartNew();
    Log(Task.Run(()=>s.Live(w,()=>clock.Elapsed.TotalSeconds>=int.Parse(args[4]),default)).GetAwaiter().GetResult());
   }
  }catch(Exception e){Log(e);Environment.ExitCode=1;}
#else
  if(!UpdateInstall.Start(args))return;
  new System.Windows.Application().Run(new PanelWindow());
  UpdateInstall.Exit();
#endif
 }
}
