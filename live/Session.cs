using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace SpikeCut;
static partial class Media {
 public static void Command(IEnumerable<string> args,CancellationToken ct)=>Run(args,ct);
 public static List<Sample> SmallFrames(Movie m,bool gpu,(int X,int Y,double Zoom) crop,CancellationToken ct){
  var (x,y,z)=crop;
  int w=Even(m.H*z*.25),h=Even(m.H*z*.26);
  if(w<=0||h<=0||x+w>m.W||y+h>m.H)throw new InvalidDataException("这个画面比例无法按当前布局识别，请调整游戏布局。");
  List<string> args=["-filter_threads","1","-threads","1"];
  if(gpu)args.AddRange(["-c:v","h264_cuvid","-crop",$"{y}x{m.H-y-h}x{x}x{m.W-x-w}"]);
  // Downsample only the HUD for the planner. Video segments retain the capture rate.
  args.AddRange(["-i",m.File,"-an","-vf",(gpu?"":$"crop={w}:{h}:{x}:{y},")+$"fps={Reader.Hz},scale=200:208:flags=area,format=gray","-threads","1","-f","rawvideo","-"]);
  return Pipe(args,s=>{
   byte[] b=new byte[Reader.Size];List<Sample> frames=[];
   while(s.ReadAtLeast(b,b.Length,false)==b.Length)frames.Add(Reader.Read(b));
   if(frames.Count==0)throw new InvalidDataException("无法解码游戏窗口。");
   return frames;
  },ct);
 }
}
record Options(string Output,int Fps=50,int Buffer=120,bool Audio=true,bool Tail=true,bool Cpu=false,int Layout=1,string Music="",bool Remix=false,PawOptions? Paws=null);
record Report(double Time,int Saves,int Deaths,int Removed,int Kept,string Status,double? Progress=null);
record Result(string Path,int Count,int Removed,double Saved,string Note){
 public IReadOnlyList<Cut> Cuts {get;init;}=[];
}
record Target(int Pid,IntPtr Hwnd,string Label){
 public override string ToString()=>Label;
 [DllImport("user32.dll")]static extern bool IsIconic(IntPtr hwnd);
 [DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(IntPtr hwnd,out int pid);
 public bool Active=>GetWindowThreadProcessId(Hwnd,out var p)>0&&p==Pid&&!IsIconic(Hwnd);
 public static List<Target> Find(){
  List<Target> ret=[];
  foreach(var p in Process.GetProcessesByName("i wanna be the Creator")){
   using(p)try{if(p.MainWindowHandle!=0&&p.MainWindowTitle.Equals("i wanna be the Creator",StringComparison.OrdinalIgnoreCase))
    ret.Add(new(p.Id,p.MainWindowHandle,$"I wanna be the Creator   ·   {p.Id}   ·   {(IsIconic(p.MainWindowHandle)?"已最小化":"可采集")}"));}catch(InvalidOperationException){}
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
 (int X,int Y,double Zoom) lastCrop=(0,0,1d);
 int failedProbes,nextProbe;
 List<Sample> DecodeBlock(Movie movie,int index,bool last,CancellationToken ct,out bool valid){
  List<Sample> Decode((int X,int Y,double Zoom) area){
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
  DrainMarks();
  // Keep the recent timeline for re-evaluation. Freeze older decisions only after two minutes of context.
  int begin=Math.Max(0,(i-opt.Buffer/Sec-8)*Sec*Hz);
  var slice=samples.GetRange(begin,samples.Count-begin);
  var plan=Planner.Build(slice,sounds.Where(t=>t>=begin/(double)Hz).Select(t=>t-begin/(double)Hz).ToList(),Rules with{Tail=false});
  var recent=plan.Clips.Where(c=>c.Keep).Select(c=>c with{Start=c.Start+begin/(double)Hz,End=c.End+begin/(double)Hz}).ToList();
  while((edge+1)*Sec<=Seconds-opt.Buffer){
   double left=edge*Sec,right=left+Sec;
   if(recent.Concat(locked).Any(c=>c.Start<right+.25&&c.End>left-.25))kept.Add(edge);
   else{File.Delete(Video(edge));File.Delete(Pcm(edge));removed++;}
   edge++;
  }
  File.WriteAllText(Path.Combine(dir,"进度.json"),JsonSerializer.Serialize(new{seconds=Seconds,kept,removed,recent,locked}));
  report(new(Seconds,recent.Count,plan.Deaths,removed,kept.Count,valid?"正在识别"+(gpuDecode?"  ·  NVDEC":"  ·  CPU 解码"):"未读到死亡数和坐标，请检查游戏界面或布局"));
 }
 public async Task<Result> Live(Target target,Func<bool> stopping,CancellationToken ct){
  if(!target.Active)throw new Exception("请先恢复游戏窗口，最小化时无法采集。");
  using var audioStop=new CancellationTokenSource();var tap=new AudioTap();
  Task? audio=null,animation=null;
  using var animStop=new CancellationTokenSource();
  var info=new ProcessStartInfo(Media.FF){WorkingDirectory=dir,RedirectStandardInput=true,RedirectStandardError=true,UseShellExecute=false,CreateNoWindow=true};
  string graph=$"gfxcapture=hwnd={target.Hwnd}:max_framerate={opt.Fps}:width=-2:height=-2:capture_cursor=0:display_border=1:resize_mode=scale,showinfo=checksum=0,setpts=PTS-STARTPTS,fps={opt.Fps}";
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
    if(!linked&&Interlocked.Read(ref anchor)>0){linked=true;report(new(0,0,0,0,0,"已连接游戏窗口，正在分析第一段画面…"));}
    if(Interlocked.Read(ref anchor)>0&&File.Exists(Video(i+1))){
     Ingest(i,AudioFor(i),false,ct);i++;
     lastFrame=timer.ElapsedMilliseconds;
     if(new DriveInfo(Path.GetPathRoot(dir)!).AvailableFreeSpace<1024L*1024*1024){note="剩余空间低于 1 GB。";break;}
    }else if(timer.ElapsedMilliseconds-lastFrame>12500){note="游戏未提供新画面，已停止。";break;}
    await Task.Delay(130,ct);
   }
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
     double offset=(taken.Count-1-j)*Sec;
     mapped.Add(new(lo+offset,hi+offset,c.Reason));starts.Add(lo);
    }
    j++;
   }
  }
  foreach(var c in wanted)Map(c);
  bool backup=mapped.Count==0;
  if(backup){
   note+=(wanted.Count==0?"未识别出可保留片段":"所选片段超出缓存")+"，已另存最近的缓存，请手动检查。";
   Map(new(edge*Sec,Seconds,"兜底"));
  }else if(missed)note+="部分片段超出回看范围，仅保留可用部分。";
  if(mapped.Count==0)throw new Exception("切点超出缓存，无法合成。");
  void Say(string status,double progress=0)=>report(new(Seconds,backup?0:mapped.Count,plan.Deaths,removed,taken.Count,status,progress));
  Say("正在整理保留片段");
  string list=Path.Combine(dir,"video.txt"),pcm=Path.Combine(dir,"audio.raw"),bundle=Path.Combine(dir,"selected.mkv");
  File.WriteAllLines(list,taken.SelectMany(k=>new[]{"file "+Path.GetFileName(Video(k)),"duration "+Math.Min(Sec,Seconds-k*Sec).ToString("F6",CultureInfo.InvariantCulture)}));
  bool audio=File.Exists(Pcm(taken[0]));
  List<string> join=["-f","concat","-safe","1","-i",list];
  if(audio){
   using(var dst=File.Create(pcm))foreach(var k in taken){
    using var src=File.OpenRead(Pcm(k));src.CopyTo(dst);
   }
   join.AddRange(["-f","s16le","-ar","48000","-ac","2","-i",pcm,"-c:a","pcm_s16le","-shortest"]);
  }
  join.AddRange(["-c:v","copy",bundle]);Media.Command(join,ct);
  var video=Media.Probe(bundle,ct);
  var pref=ExportSettings(audio,backup);
  var output=Path.Combine(opt.Output,stem+(backup?"_待检查":"")+".mp4");
  string? layer=null;
  var art=Path.Combine(dir,"paws.mov");
  string Render(ExportPreferences p)=>Media.Render([video],mapped,output,p,(v,s)=>Say($"正在合成  {v:P0}",v),ct,
    overlayMovie:layer,overlayPosition:PawMovie.Position(video,opt.Paws),overlayParts:PawMovie.Parts(video,opt.Paws));
  string result;
  if(paws!=null){
   Say("正在合成按键猫动画");
   try{PawMovie.Write(art,video,mapped,starts,paws,opt.Paws!,ct);layer=art;}
   catch(Exception)when(!ct.IsCancellationRequested){note+="按键猫生成失败，已保留原画面。";}
  }
  string Mix(){
   try{return Render(pref);}catch(Exception)when(pref.Remix&&!ct.IsCancellationRequested){
    var clean=Render(pref with{Remix=false});note+="重配音不可用，已保留原声。";return clean;}
  }
  try{result=Mix();}catch(Exception)when(layer!=null&&!ct.IsCancellationRequested){
   layer=null;note+="按键猫叠加失败，已保留原画面。";result=Mix();}
  try{
   using var csv=new StreamWriter(new FileStream(Path.ChangeExtension(result,".csv"),FileMode.CreateNew,FileAccess.Write),Encoding.UTF8);
   csv.WriteLine("开始秒,结束秒,依据");
   for(int j=0;j<mapped.Count;j++)
    csv.WriteLine(FormattableString.Invariant($"{starts[j]:F3},{starts[j]+mapped[j].Length:F3},{mapped[j].Reason}"));
  }catch(Exception e)when(e is IOException or UnauthorizedAccessException){note+="视频已保存，切点表写入失败。";}
  try{
   File.Delete(art);
   for(int k=0;k<count;k++){File.Delete(Video(k));File.Delete(Pcm(k));}
   if(File.Exists(Video(count))&&new FileInfo(Video(count)).Length==0)File.Delete(Video(count));
   File.Delete(list);File.Delete(pcm);File.Delete(bundle);File.Delete(Path.Combine(dir,"进度.json"));Directory.Delete(dir);
  }catch(Exception e)when(e is IOException or UnauthorizedAccessException){note+="部分缓存未清理。";}
  var cuts=OutputCuts(mapped,pref.Rate);
  return new(result,backup?0:cuts.Count,removed,cuts[^1].End,note){Cuts=cuts};
 }
}
