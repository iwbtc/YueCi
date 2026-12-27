using System.Diagnostics;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using SpikeCut;

// Optional hardware check. Place ffmpeg.exe next to LiveChecks.exe and pass --capture [--cpu].
// Only our own generated window is sampled. No external target lookup or keyboard input.
static class WindowCapture {
 public static void Run(string dir,bool cpu){
  // Windows can suspend rendering completely off-screen. Keep two pixels at the screen edge.
  var win=new Window{WindowStyle=WindowStyle.None,ShowActivated=false,ShowInTaskbar=false,ResizeMode=ResizeMode.NoResize,
   WindowStartupLocation=WindowStartupLocation.Manual,Left=-638,Top=4,Width=640,Height=400,Background=Brushes.DarkCyan};
  var tick=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(16)};
  int frame=0;
  tick.Tick+=(_,_)=>win.Background=new SolidColorBrush(Color.FromRgb(24,(byte)(frame++%220),80));
  win.Show();tick.Start();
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
