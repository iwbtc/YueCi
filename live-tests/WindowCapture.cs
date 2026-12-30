using System.IO;
using System.Diagnostics;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using SpikeCut;

// Optional hardware check. Place ffmpeg.exe next to LiveChecks.exe and pass --capture [--cpu].
// Only our own generated window is sampled. No external target lookup or keyboard input.
static class WindowCapture {
 public static void Run(string dir,bool cpu,bool pause,bool stopHidden){
  // Windows can suspend rendering completely off-screen. Keep a small strip at the edge.
  var win=new Window{WindowStyle=WindowStyle.None,ShowActivated=false,ShowInTaskbar=false,ResizeMode=ResizeMode.NoResize,
   WindowStartupLocation=WindowStartupLocation.Manual,Left=pause||stopHidden?-624:-638,Top=4,Width=640,Height=400,Background=Brushes.DarkCyan};
  var tick=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(16)};
  int frame=0;bool returned=false;
  tick.Tick+=(_,_)=>win.Background=new SolidColorBrush(Color.FromRgb(returned?(byte)220:(byte)24,(byte)(frame++%220),80));
  win.Show();tick.Start();
  // Hardware composition can return black outside the visible display.
  // Read a strip inside the test window at the display edge.
  if(pause||stopHidden)((HwndSource)PresentationSource.FromVisual(win)).CompositionTarget.RenderMode=RenderMode.SoftwareOnly;
  try{
   var target=new Target(Environment.ProcessId,new WindowInteropHelper(win).Handle,"Synthetic");
   var pump=new DispatcherFrame();
   var task=Task.Run(async ()=>{
    using var timeout=new CancellationTokenSource(TimeSpan.FromSeconds(45));
    using(var preview=CancellationTokenSource.CreateLinkedTokenSource(timeout.Token)){
     int received=0;
     await GamePreview.Read(target,(_,w,h)=>{
      if(++received==2){Console.WriteLine($"Preview {w}x{h}");preview.Cancel();}
     },preview.Token);
     if(received!=2)throw new Exception("Empty preview");
    }
    int rate=cpu?30:50;
    if(pause||stopHidden){
     // Use a real minimized HWND. Never switch to the game or capture a display.
     var events=new List<CapturePhase>();
     var clock=Stopwatch.StartNew();
     var run=new Session(new Options(dir,Fps:rate,Cpu:cpu,Audio:true,Buffer:0,Tail:false),r=>{
      if(r.Phase!=CapturePhase.Block)events.Add(r.Phase);
      Console.WriteLine($"{clock.Elapsed.TotalSeconds:F1} {r.Phase} {r.Status}");
     });
     int phase=0;
     var captured=await run.Live(target,()=>{
      if(phase==0&&events.Contains(CapturePhase.Connected)){phase=1;clock.Restart();}
      if(phase==1&&clock.Elapsed.TotalSeconds>2.2){
       win.Dispatcher.Invoke(()=>{win.WindowState=WindowState.Minimized;tick.Stop();});
       phase=2;clock.Restart();
      }
      if(phase==2){
       if(stopHidden)return clock.Elapsed.TotalSeconds>2;
       if(clock.Elapsed.TotalSeconds>14){
        win.Dispatcher.Invoke(()=>{returned=true;win.WindowState=WindowState.Normal;tick.Start();});
        phase=3;clock.Restart();
       }
      }
      return phase==3&&clock.Elapsed.TotalSeconds>4.8;
     },timeout.Token);
     var original=Media.Probe(captured.OriginalPath!,default);
     Console.WriteLine($"Original {original.Seconds} s, audio={original.Audio}. {captured.Note}");
     if(!events.Contains(CapturePhase.Waiting)||!original.Audio||original.Seconds<1||
       (!stopHidden&&(!events.Contains(CapturePhase.Resumed)||original.Seconds<5||original.Seconds>10)))
       throw new Exception("Lost timeline after minimizing");
     string rgb=Path.Combine(dir,"colors.rgb");
     Media.Command(["-i",original.File,"-vf","fps=2,crop=8:16:iw-14:ih/2,scale=2:2","-pix_fmt","rgb24","-f","rawvideo",rgb],default);
     byte[] colors=File.ReadAllBytes(rgb).Where((_,i)=>i%12<3).ToArray();
     Console.WriteLine("RGB samples: "+BitConverter.ToString(colors));
     if(colors.Length<6||colors[3]>90||colors[5]<35||!stopHidden&&colors[^6]<140)throw new Exception("Output missing pictures from either side of the interruption");
     Console.WriteLine("PASS real minimized window, saved frames and audio");return;
    }
    var opt=new Options(dir,Fps:rate,Cpu:cpu,Audio:true,Tail:false);
    bool marked=false;
    var session=new Session(opt,r=>Console.WriteLine(r.Status));
    var timer=Stopwatch.StartNew();
    var result=await session.Live(target,()=>{
     if(timer.Elapsed.TotalSeconds>4.6&&!marked)marked=session.Mark();
     return timer.Elapsed.TotalSeconds>5.4;
    },timeout.Token);
    var movie=Media.Probe(result.Path,default);
    Console.WriteLine($"Recorded {movie.Seconds}s at {movie.Fps} fps, audio={movie.Audio}, cuts={result.Count}. {result.Note}");
    if(!marked||!movie.Audio||result.Count!=1||movie.Seconds<3||Math.Abs(movie.Fps-rate)>.1||result.Note!="")
     throw new Exception("Live capture mismatch");
   });
   _=task.ContinueWith(_=>pump.Continue=false,TaskScheduler.Default);
   Dispatcher.PushFrame(pump);task.GetAwaiter().GetResult();
  }finally{tick.Stop();win.Close();}
 }
}
