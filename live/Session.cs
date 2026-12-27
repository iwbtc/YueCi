using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace SpikeCut;
static partial class Media {
 public static void Command(IEnumerable<string> args,CancellationToken ct)=>Run(args,ct);
 public static List<Sample> SmallFrames(Movie m,bool gpu,HudArea crop,CancellationToken ct){
  var (x,y,_,_)=crop;
  var (w,h)=HudSize(m,crop);
  if(w<=0||h<=0||x+w>m.W||y+h>m.H)throw new InvalidDataException("这个画面比例无法按当前布局识别，请调整游戏布局。");
  List<string> args=["-filter_threads","1","-threads","1"];
  if(gpu)args.AddRange(["-c:v","h264_cuvid","-crop",$"{y}x{m.H-y-h}x{x}x{m.W-x-w}"]);
  // Downsample only the HUD for the planner. Video segments retain the capture rate.
  args.AddRange(["-i",m.File,"-an","-vf",(gpu?"":$"crop={w}:{h}:{x}:{y},")+HudFilter,"-threads","1","-f","rawvideo","-"]);
  return Pipe(args,s=>{
   byte[] b=new byte[Reader.Size];List<Sample> frames=[];
   while(s.ReadAtLeast(b,b.Length,false)==b.Length)frames.Add(Reader.Read(b));
   if(frames.Count==0)throw new InvalidDataException("无法解码游戏窗口。");
   return frames;
  },ct);
 }
}
record Options(string Output,int Fps=50,int Buffer=120,bool Audio=true,bool Tail=true,bool Cpu=false,int Layout=1,string Music="",bool Remix=false,PawOptions? Paws=null,bool Indicator=true,bool Cues=true);
enum CapturePhase { Block, Connected, Ended }
record Report(double Time,int Saves,int Deaths,int Removed,int Kept,string Status,double? Progress=null,
 CapturePhase Phase=CapturePhase.Block,bool HudValid=true);
record Result(string Path,int Count,int Removed,double Saved,string Note){
 public IReadOnlyList<Cut> Cuts {get;init;}=[];
 public string? OriginalPath {get;init;}
 public string SavedLabel=>Count>0?$"已保存 · {Count} 段":Path==OriginalPath?"原片已保存 · 未剪辑":
  Removed>0?$"仅保存最近 {Saved:0.##} 秒 · 未剪辑":"录像已保存 · 未剪辑";
}
record Target(int Pid,IntPtr Hwnd,string Label){
 [StructLayout(LayoutKind.Sequential)] struct ClientRect { public int Left, Top, Right, Bottom; }
 [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr hwnd,out ClientRect rect);
 public (int Width,int Height) ClientSize=>GetClientRect(Hwnd,out var r)?(r.Right-r.Left,r.Bottom-r.Top):default;
 public override string ToString()=>Label;
 [DllImport("user32.dll")]static extern bool IsIconic(IntPtr hwnd);
 [DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(IntPtr hwnd,out int pid);
 [DllImport("user32.dll")]static extern bool IsWindowVisible(IntPtr hwnd);
 public bool Active=>GetWindowThreadProcessId(Hwnd,out var p)>0&&p==Pid&&IsWindowVisible(Hwnd)&&!IsIconic(Hwnd);
 // A fullscreen mode change can recreate the main window. Re-resolve its
 // PID and handle rather than trusting an earlier selection in the dropdown.
 public static Target? ForegroundGame(IntPtr handle){
  if(handle==IntPtr.Zero||GetWindowThreadProcessId(handle,out var pid)==0||pid==Environment.ProcessId)return null;
  try{
   using var process=Process.GetProcessById(pid);
   return Game(process,handle);
  }catch(Exception ex)when(ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception){return null;}
 }
 static Target? Game(Process p,IntPtr expected=default){
  if(!p.ProcessName.Equals("i wanna be the Creator",StringComparison.OrdinalIgnoreCase))return null;
  var handle=p.MainWindowHandle;
  if(handle==IntPtr.Zero||expected!=IntPtr.Zero&&handle!=expected||
      !p.MainWindowTitle.Equals("i wanna be the Creator",StringComparison.OrdinalIgnoreCase))return null;
  return new(p.Id,handle,$"I wanna be the Creator   ·   {p.Id}   ·   {(IsIconic(handle)?"已最小化":"可采集")}");
 }
 public static List<Target> Find(){
  List<Target> ret=[];
  foreach(var p in Process.GetProcessesByName("i wanna be the Creator")){
   using(p)try{if(Game(p) is Target game)ret.Add(game);}
   catch(Exception ex)when(ex is InvalidOperationException or System.ComponentModel.Win32Exception){}
  }
  return ret.OrderByDescending(t=>t.Active).ToList();
 }
}
sealed class Session {
 const int Sec=4,Hz=Reader.Hz;
 readonly Options opt;
 internal Settings Rules {get;}
 internal int LayoutMode {get;}
 internal int SoundHits=>sounds.Count;
 readonly float[]? saveShape;
 readonly ExportPreferences export;
 readonly Action<Report> report;
 readonly string dir,stem;
 readonly List<Sample> samples=[];
 readonly List<double> sounds=[];
 readonly List<Cut> locked=[];
 readonly Queue<double> marks=new();
 bool acceptingMarks=true;
 readonly HashSet<int> kept=[];
 byte[] carry=[];
 int count,removed,edge;
 bool KeepOriginal=>opt.Buffer==0;
 long capturedBytes;
 internal long RequiredFreeBytes=>(1L<<30)+(KeepOriginal?3*capturedBytes:0);
 internal string? OriginalPath {get;private set;}
 bool gpuDecode;
 long anchor;
 readonly PawTrack? paws;
 double Seconds=>samples.Count/(double)Hz;
 string Video(int i)=>Path.Combine(dir,$"v{i:D6}.mkv");
 string Pcm(int i)=>Path.Combine(dir,$"v{i:D6}.pcm");
 public string Folder=>dir;
 public Session(Options o,Action<Report> tell,ExportPreferences? shared=null,CutProfile? profile=null){
  opt=o;gpuDecode=!o.Cpu;report=tell;
  Rules=profile?.Rules??new Settings(Tail:o.Tail);
  LayoutMode=profile?.Layout??o.Layout;
  saveShape=profile?.Effect?.Shape.ToArray();
  export=(shared??new ExportPreferences()) with {Height=0,Rate=o.Fps,Cpu=o.Cpu,Music=o.Music};
  if(o.Paws is {Enabled:true} cfg&&cfg.Selected.Length>0)paws=new PawTrack(cfg);
  stem="越刺_"+DateTime.Now.ToString("yyyyMMdd_HHmmss")+"_"+Guid.NewGuid().ToString("N")[..5];
  dir=Path.Combine(opt.Output,stem+"_缓存");Directory.CreateDirectory(dir);
 }
 public bool Mark(){
  var a=Interlocked.Read(ref anchor);
  return a>0&&MarkAt((AudioTap.Now-a)/1e7);
 }
 internal bool MarkAt(double time){
  lock(marks){
   if(!acceptingMarks||time<=0)return false;
   marks.Enqueue(time);return true;
  }
 }
 void DrainMarks(bool final=false){
  lock(marks){
   if(final)acceptingMarks=false;
   while(marks.TryDequeue(out var t)){
    if(final)t=Math.Min(Seconds,t);
    locked.Add(new(Math.Max(0,t-30),t,"手动保留"));
   }
  }
 }
 internal void ReadSound(byte[] pcm,int i,CancellationToken ct=default){
  File.WriteAllBytes(Pcm(i),pcm);
  if(!Rules.UseAudio)return;
  byte[] mono=new byte[pcm.Length/16*2];var words=MemoryMarshal.Cast<byte,short>(pcm);var dst=MemoryMarshal.Cast<byte,short>(mono);
  for(int j=0;j<dst.Length;j++){int sum=0;for(int k=0;k<8;k++)sum+=words[j*8+k];dst[j]=(short)(sum/8);}
  using var stream=new MemoryStream();stream.Write(carry);stream.Write(mono);stream.Position=0;
  foreach(var (time,score) in Sound.Find(stream,ct,saveShape)){
   var t=i*Sec-carry.Length/24000d+time;
   if(score>=Rules.Threshold&&(sounds.Count==0||t-sounds[^1]>.15))sounds.Add(t);
  }
  carry=mono[^Math.Min(7200,mono.Length)..];
 }
 Movie? first;
 HudArea lastCrop=new(0,0,1d);
 readonly List<HudArea> areas=[];
 // gfxcapture scale_aspect anchors the active image at (0,0). Keep the
 // geometry on the source clock even after unused blocks are reclaimed.
 readonly List<(double Time,int W,int H)> sizes=[];
 internal void ObserveSize(double time,(int Width,int Height) size){
  if(size.Width<2||size.Height<2)return;
  if(sizes.Count==0||sizes[^1].W!=size.Width||sizes[^1].H!=size.Height)
   sizes.Add((time,size.Width,size.Height));
 }
 internal (int W,int H) ContentSize(Movie movie,double from,double to){
  var full=(movie.W,movie.H);
  if(sizes.Count<2)return full;
  var initial=sizes[0];
  double ratio=(double)movie.W/movie.H;
  // Cropping is safe only for a stable post-resize take and a known client
  // area. Window borders or a transition inside a take keep the full frame.
  if(Math.Abs(initial.W/(double)initial.H/ratio-1)>.007)return full;
  int i=sizes.FindLastIndex(s=>s.Time<=from-.16);
  if(i<1||i+1<sizes.Count&&sizes[i+1].Time<to+.16)return full;
  double current=(double)sizes[i].W/sizes[i].H;
  if(Math.Abs(current/ratio-1)<.01)return full;
  if(current<ratio)return (Math.Max(2,2*(int)Math.Round(movie.H*current/2)),movie.H);
  return (movie.W,Math.Max(2,2*(int)Math.Round(movie.W/current/2)));
 }
 int failedProbes,nextProbe;
 List<Sample> DecodeBlock(Movie movie,int index,bool last,CancellationToken ct,out bool valid){
  List<Sample> Decode(HudArea area){
   try{return Media.SmallFrames(movie,gpuDecode,area,ct);}
   catch(InvalidDataException)when(gpuDecode&&!ct.IsCancellationRequested){
    gpuDecode=false;return Media.SmallFrames(movie,false,area,ct);
   }
  }
  static int Matches(List<Sample> frames)=>frames.Count(f=>f.Count>=0&&f.Valid);
  // Reuse the most recent valid HUD crop. Only probe full frames if the crop stopped working.
  var crop=LayoutMode==0?lastCrop:Media.ResolveLayout(movie,LayoutMode,ct);
  var block=Decode(crop);
  int matches=Matches(block);
  if(LayoutMode==0&&matches<Math.Min(10,block.Count)&&(index>=nextProbe||last)){
   try{
    var candidate=Media.ResolveLayout(movie,0,ct);
    if(candidate!=crop){
     var retry=Decode(candidate);
     int found=Matches(retry);
     if(found>matches&&retry.Count==block.Count){crop=candidate;block=retry;matches=found;}
    }
   }catch(InvalidDataException)when(!ct.IsCancellationRequested){
    // A failed optional seek (e.g. a very short tail) must not discard a readable block.
   }
   // Repeated empty menus need fewer probes, but must not pin the next level to an unverified crop.
   nextProbe=index+(++failedProbes<3?1:2);
  }
  valid=matches>=Math.Min(10,block.Count);
  if(valid){lastCrop=crop;failedProbes=nextProbe=0;}
  return block;
 }
 void Ingest(int i,byte[]? pcm,bool last,CancellationToken ct){
  var file=Video(i);
  var movie=(first==null||last)?Media.Probe(file,ct):first with{File=file,Seconds=Sec};
  first??=movie;
  var block=DecodeBlock(movie,i,last,ct,out bool valid);
  if(!last&&block.Count!=Sec*Hz)throw new Exception($"第 {i+1} 块时长异常，已保留缓存。");
  if(opt.Audio&&pcm!=null)ReadSound(pcm,i,ct);
  samples.AddRange(block);count=i+1;
  areas.Add(lastCrop);
  DrainMarks();
  // Keep preview analysis bounded even when every source block is retained.
  if(KeepOriginal)capturedBytes+=new FileInfo(file).Length+(opt.Audio?pcm?.Length??0:0);
  int begin=Math.Max(0,(i-(KeepOriginal?120:opt.Buffer)/Sec-8)*Sec*Hz);
  var slice=samples.GetRange(begin,samples.Count-begin);
  var plan=Planner.Build(slice,sounds.Where(t=>t>=begin/(double)Hz).Select(t=>t-begin/(double)Hz).ToList(),Rules with{Tail=false});
  var recent=plan.Clips.Where(c=>c.Keep).Select(c=>c with{Start=c.Start+begin/(double)Hz,End=c.End+begin/(double)Hz}).ToList();
  var protect=recent.Concat(locked);
  if(!KeepOriginal && (edge+1)*Sec<=Seconds-opt.Buffer)
   protect=protect.Concat(Planner.ProgressGaps(slice,plan.Clips).Select(c=>c with{Start=c.Start+begin/(double)Hz,End=c.End+begin/(double)Hz}));
  while(!KeepOriginal&&(edge+1)*Sec<=Seconds-opt.Buffer){
   double left=edge*Sec,right=left+Sec;
   if(protect.Any(c=>c.Start<right+.25&&c.End>left-.25))kept.Add(edge);
   else{File.Delete(Video(edge));File.Delete(Pcm(edge));removed++;}
   edge++;
  }
  File.WriteAllText(Path.Combine(dir,"进度.json"),JsonSerializer.Serialize(new{seconds=Seconds,kept,removed,recent,locked}));
  string state=valid?"正在识别"+(gpuDecode?"  ·  NVDEC":"  ·  CPU 解码"):"未读到死亡数和坐标，请检查游戏界面或布局";
  if(KeepOriginal)state+=$"  ·  保留全程，已缓存 {capturedBytes/1048576d:F1} MB";
  report(new(Seconds,recent.Count,plan.Deaths,removed,KeepOriginal?count:kept.Count,state,HudValid:valid));
 }
 public async Task<Result> Live(Target target,Func<bool> stopping,CancellationToken ct){
  if(!target.Active)throw new Exception("请先恢复游戏窗口，最小化时无法采集。");
  ObserveSize(0,target.ClientSize);
  using var audioStop=new CancellationTokenSource();var tap=new AudioTap();
  Task? audio=null,animation=null;
  using var animStop=new CancellationTokenSource();
  var info=new ProcessStartInfo(Media.FF){WorkingDirectory=dir,RedirectStandardInput=true,RedirectStandardError=true,UseShellExecute=false,CreateNoWindow=true};
  string graph=$"gfxcapture=hwnd={target.Hwnd}:max_framerate={opt.Fps}:width=-2:height=-2:capture_cursor=0:display_border=1:resize_mode=scale_aspect,showinfo=checksum=0,setpts=PTS-STARTPTS,fps={opt.Fps}";
  if(opt.Cpu)graph+=",hwdownload,format=bgra,format=yuv420p";
  List<string> args=["-n","-hide_banner","-nostats","-filter_complex_threads","1","-filter_complex",graph];
  if(opt.Cpu)args.AddRange(["-c:v","libx264","-preset","ultrafast","-threads","2","-crf","18","-sc_threshold","0"]);
  else args.AddRange(["-c:v","h264_nvenc","-preset","p1","-tune","ll","-rc","vbr","-cq","18","-b:v","0","-no-scenecut","1","-colorspace","bt709","-color_range","tv"]);
  args.AddRange(["-bf","0","-g",(Sec*opt.Fps).ToString(),"-f","segment","-segment_time","4","-reset_timestamps","1","v%06d.mkv"]);
  foreach(var a in args)info.ArgumentList.Add(a);
  using var proc=new Process{StartInfo=info};var errors=new StringBuilder();bool started=false;
  using var owner=new CaptureJob();
  proc.ErrorDataReceived+=(_,e)=>{
   string line=e.Data??"";
   if(line.Contains("Parsed_showinfo")&&line.Contains("pts_time:"))Interlocked.CompareExchange(ref anchor,AudioTap.Now,0);
   else if(!line.Contains("showinfo")&&errors.Length<5000)errors.AppendLine(line);
  };
  string note="";int i=0;
  byte[]? AudioFor(int index)=>opt.Audio?tap.Slice(Interlocked.Read(ref anchor),(long)index*Sec*48000,Sec*48000):null;
  try{
   if(opt.Audio){
    audio=Task.Factory.StartNew(()=>tap.Record(target.Pid,audioStop.Token),TaskCreationOptions.LongRunning);
    await tap.Ready.Task;
   }
   proc.Start();started=true;owner.Track(proc);proc.BeginErrorReadLine();
   if(paws!=null)animation=Task.Factory.StartNew(()=>{
    while(Interlocked.Read(ref anchor)==0)if(animStop.Token.WaitHandle.WaitOne(4))return;
    paws.Observe(target.Hwnd,Interlocked.Read(ref anchor),animStop.Token);
   },TaskCreationOptions.LongRunning);
   try{proc.PriorityClass=ProcessPriorityClass.BelowNormal;}catch{}
   var timer=Stopwatch.StartNew();
   long lastFrame=0;bool linked=false;
   while(!proc.HasExited&&!stopping()){
    ct.ThrowIfCancellationRequested();
    if(audio?.IsFaulted==true)break;
    if(!target.Active){note="游戏退出或最小化，已停止采集。";break;}
    long start=Interlocked.Read(ref anchor);
    if(start>0)ObserveSize((AudioTap.Now-start)/1e7,target.ClientSize);
    if(!linked&&Interlocked.Read(ref anchor)>0&&File.Exists(Video(0))){
     linked=true;report(new(0,0,0,0,0,"已连接游戏窗口，正在分析第一段画面…",Phase:CapturePhase.Connected));
    }
    if(Interlocked.Read(ref anchor)>0&&File.Exists(Video(i+1))){
     Ingest(i,AudioFor(i),false,ct);i++;
     lastFrame=timer.ElapsedMilliseconds;
     // Leave room for the original and temporary files used to export the edit.
     if(new DriveInfo(Path.GetPathRoot(dir)!).AvailableFreeSpace<RequiredFreeBytes){
      note=KeepOriginal?"为原片和成片预留空间，已提前停止录制。":"剩余空间低于 1 GB。";break;
     }
    }else if(timer.ElapsedMilliseconds-lastFrame>12500){note="游戏未提供新画面，已停止。";break;}
    await Task.Delay(130,ct);
   }
   report(new(Seconds,0,0,removed,0,note,Phase:CapturePhase.Ended));
   animStop.Cancel();
   if(!proc.HasExited){try{proc.StandardInput.WriteLine("q");proc.StandardInput.Flush();}catch(IOException){}
    if(!proc.WaitForExit(3500)){proc.Kill();note="游戏画面中断，仅处理已写完的视频块。";}}
   proc.WaitForExit();
   note=CollectRemaining(AudioFor,proc.ExitCode!=0,errors.ToString(),note,ct);
  }finally{
   animStop.Cancel();
   if(started&&!proc.HasExited){proc.Kill();proc.WaitForExit();}
   audioStop.Cancel();if(audio!=null)try{await audio;}catch{note+="游戏音频中断，已停止采集并保留可用画面。";}
   if(animation!=null)await animation;
  }
  return Finish(note,ct);
 }
 internal string CollectRemaining(Func<int,byte[]?> audioFor,bool failed,string errors,string note,CancellationToken ct){
  // An encoder can exit before the first polling interval even after finalizing good segments.
  if(failed&&note=="")note="采集意外中断，仅保留可用的视频块。";
  for(int i=count;File.Exists(Video(i))&&new FileInfo(Video(i)).Length>0;i++){
   bool last=!File.Exists(Video(i+1))||new FileInfo(Video(i+1)).Length==0;
   var pcm=audioFor(i);
   try{Ingest(i,pcm,last,ct);}
   catch(InvalidDataException)when(last&&!ct.IsCancellationRequested&&(i>0||failed)){
    note+="末尾视频块无法读取，已跳过。";break;
   }
  }
  if(failed&&count==0)throw new Exception("未能启动采集。请确认游戏窗口可见，或选择 CPU 兼容模式。\n"+errors[^Math.Min(380,errors.Length)..]);
  return note;
 }
#if DEBUG
 public Result Simulate(string file,CancellationToken ct){
  var input=Media.Probe(file,ct);
  paws?.Demo(input.Seconds);
  var args=new List<string>{"-i",file,"-an","-vf",$"fps={opt.Fps}","-c:v","libx264","-crf","16","-preset","ultrafast","-g",(Sec*opt.Fps).ToString(),"-sc_threshold","0","-bf","0","-f","segment","-segment_time","4","-reset_timestamps","1",Path.Combine(dir,"v%06d.mkv")};
  string raw=Path.Combine(dir,"test.raw");
  if(input.Audio)args.AddRange(["-vn","-ar","48000","-ac","2","-f","s16le",raw]);
  Media.Command(args,ct);
  using(var a=input.Audio?File.OpenRead(raw):null){
   for(int i=0;File.Exists(Video(i));i++){
    var b=new byte[Sec*48000*4];a?.ReadAtLeast(b,b.Length,false);
    Ingest(i,a==null?null:b,!File.Exists(Video(i+1)),ct);
   }
  }
  File.Delete(raw);
  return Finish("",ct);
 }
#endif
 internal ExportPreferences ExportSettings(bool audio,bool backup)=>
  export with {Audio=audio,Remix=opt.Remix&&audio&&!backup};
 internal static IReadOnlyList<Cut> OutputCuts(IReadOnlyList<Cut> mapped,int fps){
  // Match Render's per-take rounding. Accumulate integer frames so neighboring cuts share an exact boundary.
  var cuts=new Cut[mapped.Count];
  long frames=0;
  for(int i=0;i<mapped.Count;i++){
   double start=frames/(double)fps;
   frames+=(long)Math.Round(Media.TakeLength(mapped[i],fps)*fps);
   cuts[i]=new(start,frames/(double)fps,mapped[i].Reason);
  }
  return cuts;
 }
 internal Result Finish(string note,CancellationToken ct){
  DrainMarks(final:true);
  if(samples.Count<3)throw new Exception("没有采到足够的画面。请检查窗口是否最小化。");
  string list=Path.Combine(dir,"video.txt"),pcm=Path.Combine(dir,"audio.raw"),bundle=Path.Combine(dir,"selected.mkv");
  Movie Join(IEnumerable<int> blocks,bool audio){
   File.WriteAllLines(list,blocks.SelectMany(k=>new[]{"file "+Path.GetFileName(Video(k)),"duration "+Math.Min(Sec,Seconds-k*Sec).ToString("F6",CultureInfo.InvariantCulture)}));
   List<string> join=["-n","-xerror","-f","concat","-safe","1","-i",list];
   if(audio){
    using(var dst=new FileStream(pcm,FileMode.CreateNew,FileAccess.Write))foreach(var k in blocks){
     ct.ThrowIfCancellationRequested();
     using var src=File.OpenRead(Pcm(k));src.CopyTo(dst);
    }
    join.AddRange(["-f","s16le","-ar","48000","-ac","2","-i",pcm,"-map","1:a:0","-c:a","copy","-shortest"]);
   }
   join.AddRange(["-map","0:v:0","-c:v","copy",bundle]);Media.Command(join,ct);
   return Media.Probe(bundle,ct);
  }
  Movie? original=null;
  if(KeepOriginal){
   report(new(Seconds,0,0,0,count,"正在保存完整原片",0));
   // Publish the unmodified capture before any editing. Keep the blocks if either step fails.
   var full=Join(Enumerable.Range(0,count),opt.Audio);
   if(Math.Abs(full.Seconds-Seconds)>.12||full.Audio!=opt.Audio||full.W!=first!.W||full.H!=first.H)
    throw new InvalidDataException("原片时长、画面或音轨不符，已保留缓存。");
   ct.ThrowIfCancellationRequested();
   string path=Path.Combine(opt.Output,stem+"_原片.mkv");
   for(int n=2;File.Exists(path)||Directory.Exists(path);n++)path=Path.Combine(opt.Output,stem+$"_原片 ({n}).mkv");
   File.Move(bundle,path);
   OriginalPath=path;
   original=full with{File=path};
   note+=$"已保存原片 {Path.GetFileName(path)}，可重新导入剪辑。";
   File.Delete(pcm);
  }
  // Only inspect retained blocks after capture has stopped. A popup can
  // span several blocks, so preserve their original 30 Hz timeline.
  if(first!=null){
   foreach(var (from,to) in Media.ResultWindows(samples)){
    for(int k=from/(Sec*Hz);k<count&&k*Sec*Hz<to;k++){
     int offset=k*Sec*Hz;
     if(!File.Exists(Video(k)))continue;
     var dims=ContentSize(first,Math.Max(offset,from)/(double)Hz,Math.Min(offset+Sec*Hz,to)/(double)Hz);
     Media.ReadResults(first with{File=Video(k)},areas[k].Zoom,samples,offset,
       Math.Max(offset,from),Math.Min(offset+Sec*Hz,to),ct,areas[k].Wide,dims);
    }
   }
  }
  var plan=Planner.Build(samples,sounds,Rules);
  List<Cut> wanted=[];
  foreach(var c in plan.Clips.Where(c=>c.Keep).Concat(locked).OrderBy(c=>c.Start)){
   double a=Math.Max(0,c.Start),b=Math.Min(Seconds,c.End);if(b-a<.03)continue;
   if(wanted.Count>0&&wanted[^1].End>=a-.02)wanted[^1]=wanted[^1] with{End=Math.Max(wanted[^1].End,b)};
   else wanted.Add(c with{Start=a,End=b});
  }
  List<int> taken=[];List<Cut> mapped=[];List<double> starts=[];bool missed=false;
  void Map(Cut c){
   int j=(int)Math.Floor(c.Start/Sec),to=Math.Min(count-1,(int)Math.Ceiling(c.End/Sec)-1);
   while(j<=to){
    if(!File.Exists(Video(j))){missed=true;j++;continue;}
    int start=j;
    while(j<to&&File.Exists(Video(j+1)))j++;
    double lo=Math.Max(c.Start,start*Sec),hi=Math.Min(c.End,(j+1)*Sec);
    if(hi-lo>=.03){
     for(int k=start;k<=j;k++)if(taken.Count==0||taken[^1]!=k)taken.Add(k);
     // Video time is compressed across gaps. Keep the original clock for keys and the CSV.
     double offset=original==null?(taken.Count-1-j)*Sec:0;
     mapped.Add(new(lo+offset,hi+offset,c.Reason));starts.Add(lo);
    }
    j++;
   }
  }
  foreach(var c in wanted)Map(c);
  bool backup=mapped.Count==0;
  if(backup){
   string reason=UncutReason(samples,wanted.Count>0);
   note=reason+"。"+note;
   Map(new(edge*Sec,Seconds,"未剪辑 · "+reason));
  }else if(missed)note+="部分片段超出回看范围，仅保留可用部分。";
  if(mapped.Count==0)throw new Exception("切点超出缓存，无法合成。");
  void Say(string status,double progress=0)=>report(new(Seconds,backup?0:mapped.Count,plan.Deaths,removed,taken.Count,status,progress));
  Say(backup?"正在保存未剪辑录像":"正在整理保留片段");
  var video=original??Join(taken,File.Exists(Pcm(taken[0])));
  if(!backup&&taken.All(k=>areas[k].Wide!=1))video=video with{Stretched=true};
  if(!backup&&!video.Stretched&&sizes.Count>1){
   var bounds=mapped.Select((c,j)=>ContentSize(video,starts[j],starts[j]+c.Length)).Distinct().ToArray();
   if(bounds.Length==1&&bounds[0]!=(video.W,video.H))
    video=video with{W=bounds[0].W,H=bounds[0].H,CropPadding=true};
  }
  var canvas=video with{H=video.DisplayHeight,Stretched=false};
  var pref=ExportSettings(video.Audio,backup);
  var output=Path.Combine(opt.Output,stem+(backup?"_未剪辑":"")+".mp4");
  string? layer=null;
  var art=Path.Combine(dir,"paws.mov");
  string Render(ExportPreferences p)=>Media.Render([video],mapped,output,p,(v,s)=>Say($"正在合成  {v:P0}",v),ct,
    overlayMovie:layer,overlayPosition:PawMovie.Position(canvas,opt.Paws),overlayParts:PawMovie.Parts(canvas,opt.Paws));
  string result;
  if(paws!=null&&!(backup&&original!=null)){
   Say("正在合成按键猫动画");
   try{PawMovie.Write(art,canvas,mapped,starts,paws,opt.Paws!,ct);layer=art;}
   catch(Exception)when(!ct.IsCancellationRequested){note+="按键猫生成失败，已保留原画面。";}
  }
  string Mix(){
   try{return Render(pref);}catch(Exception)when(pref.Remix&&!ct.IsCancellationRequested){
    var clean=Render(pref with{Remix=false});note+="重配音不可用，已保留原声。";return clean;}
  }
  // Without any candidates the complete source already serves as the fallback.
  if(backup&&original!=null)result=original.File;
  else try{result=Mix();}catch(Exception)when(layer!=null&&!ct.IsCancellationRequested){
   layer=null;note+="按键猫叠加失败，已保留原画面。";result=Mix();}
  try{
   using var csv=new StreamWriter(new FileStream(Path.ChangeExtension(result,".csv"),FileMode.CreateNew,FileAccess.Write),Encoding.UTF8);
   csv.WriteLine("开始秒,结束秒,依据");
   for(int j=0;j<mapped.Count;j++)
    csv.WriteLine(FormattableString.Invariant($"{starts[j]:F3},{starts[j]+mapped[j].Length:F3},{mapped[j].Reason}"));
  }catch(Exception e)when(e is IOException or UnauthorizedAccessException){note+="视频已保存，切点表写入失败。";}
  // Only the limited-buffer mode needs a safety copy. Remux just the
  // available source blocks surrounding a suspicious join, without another
  // video encode or any extra capture-time work on the GPU.
  bool clean=true;
  if(!backup && original==null){
   var gaps=Planner.ProgressGaps(samples,wanted);
   if(gaps.Count>0){
    var blocks=RecoveryBlocks(gaps,count).Where(k=>File.Exists(Video(k))).ToArray();
    if(blocks.Length==0)note+="疑似漏剪的位置已超出回看缓存。";
    else try{
     Say("正在另存可能漏掉的过程",.99);
     File.Delete(bundle);File.Delete(pcm);
     string path=Path.Combine(opt.Output,stem+"_补剪素材.mkv");
     var saved=Join(blocks,opt.Audio && File.Exists(Pcm(blocks[0])));
     double expected=blocks.Sum(k=>Math.Min(Sec,Seconds-k*Sec));
     if(Math.Abs(saved.Seconds-expected)>.12 || saved.W!=first!.W || saved.H!=first.H || saved.Audio!=video.Audio)
      throw new InvalidDataException("补剪素材校验失败。");
     File.Move(bundle,path);
     note+=$"有 {gaps.Count} 处进度变化，请核对。可用画面已另存为 {Path.GetFileName(path)}。";
    }catch(Exception ex)when(ex is IOException or UnauthorizedAccessException or InvalidDataException or OperationCanceledException){
     clean=false;
     note+="成片已保存，补剪素材未能合并。缓存保存在 "+dir;
    }
   }
  }
  if(clean)try{
   File.Delete(art);
   for(int k=0;k<count;k++){File.Delete(Video(k));File.Delete(Pcm(k));}
   if(File.Exists(Video(count))&&new FileInfo(Video(count)).Length==0)File.Delete(Video(count));
   File.Delete(list);File.Delete(pcm);File.Delete(bundle);File.Delete(Path.Combine(dir,"进度.json"));Directory.Delete(dir);
  }catch(Exception e)when(e is IOException or UnauthorizedAccessException){note+="部分缓存未清理。";}
  var cuts=OutputCuts(mapped,pref.Rate);
  return new(result,backup?0:cuts.Count,removed,cuts[^1].End,note){Cuts=cuts,OriginalPath=OriginalPath};
 }
 internal static IEnumerable<int> RecoveryBlocks(IEnumerable<Cut> gaps,int total)=>
  gaps.SelectMany(c=>{
   int first=Math.Max(0,(int)Math.Floor((c.Start-.25)/Sec));
   int end=Math.Min(total,(int)Math.Ceiling((c.End+.25)/Sec));
   return Enumerable.Range(first,Math.Max(0,end-first));
  }).Distinct().Order();
 internal static string UncutReason(List<Sample> frames,bool expired){
  if(expired)return "所选片段已超出回看范围";
  // Use the same minimum evidence as the import scanner.
  return frames.Count(f=>f.Count>=0&&f.Valid)<Math.Min(25,frames.Count*.4)?
   "未能稳定读到死亡数和坐标":"没找到符合当前设置的片段";
 }
}
