using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.Json;
using SpikeCut;

// Run on Windows with ffmpeg on PATH. No game, recording device or user settings needed.
static class Program {
 static int passed;
 static void Check(bool ok,string name){
  if(!ok)throw new Exception("FAIL "+name);
  Console.WriteLine("PASS "+name);passed++;
 }
 static (int Frames,double Start) Inspect(string file){
  var info=new ProcessStartInfo("ffmpeg.exe"){UseShellExecute=false,RedirectStandardOutput=true,CreateNoWindow=true};
  foreach(string a in new[]{"-v","error","-copyts","-i",file,"-map","0:v:0","-fps_mode","passthrough","-f","framecrc","-"})
   info.ArgumentList.Add(a);
  using var p=Process.Start(info)!;
  var lines=p.StandardOutput.ReadToEnd().Split('\n');p.WaitForExit();
  if(p.ExitCode!=0)throw new Exception("cannot inspect "+file);
  var timebase=lines.First(l=>l.StartsWith("#tb 0:")).Split(':')[1].Split('/');
  var frames=lines.Where(l=>l.StartsWith("0,")).ToArray();
  return (frames.Length,double.Parse(frames[0].Split(',')[2])*double.Parse(timebase[0])/double.Parse(timebase[1]));
 }
 static void Preferences(string dir){
  var file=Path.Combine(dir,"settings","live.json");
  var panel=new PanelWindow(file);
  Check((string)panel.Profile.SelectedValue=="50","default capture rate");
  Check(panel.PlayCues.IsChecked==true&&panel.ShowIndicator.IsChecked==true,"fullscreen feedback defaults");
  panel.PlayCues.IsChecked=panel.ShowIndicator.IsChecked=false;
  panel.Profile.SelectedValue="cpu";panel.Hud.SelectedIndex=1;
  panel.BufferTime.SelectedIndex=2;panel.Tail.IsChecked=false;panel.Close();
  var opt=JsonSerializer.Deserialize<Options>(File.ReadAllText(file))!;
  Check(opt is {Fps:30,Cpu:true,Layout:2,Buffer:300,Tail:false,Paws:{Corner:1,Desk:2}},"save settings on close without recording");
  var reopened=new PanelWindow(file);
  Check(reopened.PlayCues.IsChecked==false&&reopened.ShowIndicator.IsChecked==false,"restore feedback preferences");
  Check((string)reopened.Profile.SelectedValue=="cpu"&&reopened.BufferTime.SelectedIndex==2,"restore recording profile");
  reopened.Profile.SelectedValue="60";reopened.Close();
  Check(JsonSerializer.Deserialize<Options>(File.ReadAllText(file)) is {Fps:60,Cpu:false},"replace previous profile");
  var full=new PanelWindow(file);
  full.BufferTime.SelectedIndex=3;full.Close();
  var again=new PanelWindow(file);
  Check(JsonSerializer.Deserialize<Options>(File.ReadAllText(file)) is {Buffer:0}&&again.BufferTime.SelectedIndex==3&&
    again.RetentionNotice.Text.Contains("完整录屏"),"full recording is opt-in and restored");
  again.BufferTime.SelectedIndex=1;
  Check(again.RetentionNotice.Text.Contains("无法恢复"),"rolling mode restores deletion warning");
  again.Profile.SelectedValue="light50";again.Close();
  var light=new PanelWindow(file);
  Check((string)light.Profile.SelectedValue=="light50" &&
         JsonSerializer.Deserialize<Options>(File.ReadAllText(file)) is {Fps:50,Light50:true,Cpu:false},
         "light capture retains 50 fps across restarts");
  light.Profile.SelectedValue="50";light.Close();
  Check(JsonSerializer.Deserialize<Options>(File.ReadAllText(file)) is {Fps:50,Light50:false},
         "switch back to recommended capture without changing the output clock");
  foreach(int rate in new[]{100,120}){
   var set=new PanelWindow(file);
   set.Profile.SelectedValue=rate.ToString();set.Close();
   var saved=JsonSerializer.Deserialize<Options>(File.ReadAllText(file))!;
   var loaded=new PanelWindow(file);
   Check(saved.Fps==rate&&!saved.Cpu&&!saved.Light50&&(string)loaded.Profile.SelectedValue==rate.ToString()&&
       CaptureClock.Source((IntPtr)123,rate,false,true).Contains("max_framerate=300:"),
       $"{rate} fps survives restart and ignores an old light profile");
   loaded.Close();
   var export=new ExportPreferences{Rate=rate,Quality=15};
   var path=Path.Combine(dir,"export-check.json");export.Save(path);
   Check(ExportPreferences.Load(path)==export,$"import/export preferences support {rate} fps");
  }
  File.WriteAllText(file,"{broken");new PanelWindow(file).Close();
  Check(File.ReadAllText(file)=="{broken","leave untouched unreadable settings alone");
  Check(PanelWindow.FormatClock(90061)=="25:01:01","clock across midnight");
 }
 static void EditorIntegration(string dir){
  var sizes=new Session(new Options(dir),_=>{});
  var canvas=new Movie("",20,2560,1440,50,true,"h264");
  sizes.ObserveSize(0,(2560,1440));
  sizes.ObserveSize(10,(2560,1600));
  Check(sizes.ContentSize(canvas,11,20)==(2304,1440) && sizes.ContentSize(canvas,9,11)==(2560,1440)
    && sizes.ContentSize(canvas,1,8)==(2560,1440),"crop only stable resized takes and keep the full frame during a transition");
  sizes.ObserveSize(15,(2560,1280));
  Check(sizes.ContentSize(canvas,16,19)==(2560,1280) && sizes.ContentSize(canvas,11,15)==(2560,1440),
    "bottom padding after a second resize");
  var shared=new ExportPreferences{Height=1080,Rate=24,Audio=false,Cpu=false,Music="editor.wav",
   MusicVolume=12,JumpVolume=34,SaveVolume=56,LoopMusic=false,Quality=15,Kbps=256};
  var options=new Options(dir,Fps:30,Cpu:true,Remix:true,Music:"live.wav");
  var session=new Session(options,_=>{},shared);
  var prefs=session.ExportSettings(true,false);
  Check(prefs is {Height:0,Rate:30,Cpu:true,Audio:true,Remix:true,Music:"live.wav",
   MusicVolume:12,JumpVolume:34,SaveVolume:56,LoopMusic:false,Quality:15,Kbps:256},
   "live encoder and soundtrack with shared mixer, quality and bitrate");
  Check(session.ExportSettings(false,false) is {Audio:false,Remix:false}&&
   session.ExportSettings(true,true) is {Audio:true,Remix:false},"silent and fallback sessions bypass remix");
  var mapped=Enumerable.Range(0,1000).Select(i=>new Cut(i,i+1d/3,"存档音"){Source=2,Multi=true}).ToArray();
  var cuts=Session.OutputCuts(mapped,50);
  Check(cuts.Select((c,i)=>c.Start==17*i/50d&&c.End==17*(i+1)/50d&&
   c is {Reason:"存档音",Source:0,Multi:false,Keep:true}).All(ok=>ok),"frame-exact editor timeline without cumulative drift");
 }
 static void HudChecks(){
  var clear=new Sample(7,2,3);
  var blank=new Sample(-1,-1,-1);
  static HudState Read(Sample frame,int n=120)=>Session.InspectHud(Enumerable.Repeat(frame,n).ToList(),out _);
  Check(Read(blank)==HudState.WaitingForGame&&Read(blank with{Result=true})==HudState.WaitingForGame&&
        Read(blank with{DimLevel=126})==HudState.Menu,"menus and loading screens do not claim lost coordinates");
  Check(Read(clear with{Count=-2})==HudState.DeathCount&&Read(clear with{Count=0})==HudState.Ready,
        "unreadable death digits and the zero-death clock are distinct");
  Check(Read(clear with{X=-1})==HudState.X&&Read(clear with{Y=-1})==HudState.Y&&
        Read(clear with{X=-1,Y=-1})==HudState.Coordinates,"name the obscured coordinate");
  var samples=Enumerable.Repeat(clear with{X=-1},60).Concat(Enumerable.Repeat(clear with{Y=-1},60)).ToList();
  Check(Session.InspectHud(samples,out var good)==HudState.Partial&&good==0,
        "axes from different frames cannot confirm a HUD match");
  samples.InsertRange(0,Enumerable.Repeat(clear,9));samples.RemoveRange(120,9);
  Check(Session.InspectHud(samples,out good)!=HudState.Ready&&good==9,"nine full readings do not lock a crop");
  samples[9]=clear;
  Check(Session.InspectHud(samples,out good)==HudState.Ready&&good==10&&Read(clear,4)==HudState.Ready,
        "ten full readings or the complete short tail lock a crop");
  int missing=0;var last=HudState.Ready;
  HudState? Notice(HudState state)=>PanelWindow.HudNotice(state,ref missing,ref last);
  Check(Notice(HudState.Menu)==null&&Notice(HudState.Menu)==HudState.Menu&&Notice(HudState.Menu)==null&&
        Notice(HudState.X)==HudState.Ready&&missing<2,"menu time cannot trigger an early missing-axis warning");
  Check(Notice(HudState.X)==HudState.X&&Notice(HudState.X)==null&&Notice(HudState.DeathCount)==HudState.DeathCount&&
        Notice(HudState.Ready)==HudState.Ready&&missing==0,"sustained warning changes reason and clears on recovery");
  Check(Notice(HudState.WaitingForGame)==null&&Notice(HudState.Ready)==null,
        "one short transition never replaces the time indicator");
 }
 static void Recovery(string dir){
  var black=Path.Combine(dir,"blank.mkv");
  Media.Command(["-f","lavfi","-i","color=black:size=320x200:rate=50:duration=4","-c:v","libx264","-preset","ultrafast","-bf","0",black],default);
  static string Part(Session session,int index)=>Path.Combine(session.Folder,$"v{index:D6}.mkv");
  var options=new Options(dir,Buffer:4,Audio:false,Tail:false,Cpu:true);
  var reports=new List<Report>();
  var live=new Session(options,reports.Add);
  for(int i=0;i<3;i++)File.Copy(black,Part(live,i));
  File.WriteAllBytes(Part(live,3),new byte[8192]);
  Check(!live.Mark(),"ignore hotkey without a capture clock");
  var note=live.CollectRemaining(_=>null,true,"bad capture","",default);
  Check(note.Contains("末尾")&&reports.Last().Time==12,"recover finalized blocks before a corrupt tail");
  Check(reports.All(r=>r.Hud==HudState.WaitingForGame&&r.Status.Contains("等待游戏信息")),
        "black frames keep recording and report waiting for gameplay");
  Check(live.MarkAt(12.1),"accept a manual mark just before finalization");
  var result=live.Finish(note,default);
  Check(!live.MarkAt(13)&&result is {Count:1,Removed:2,Saved:4},"flush late marker before export");
  Check(Inspect(result.Path)==(200,0d),"export exactly the remaining four seconds");
  Check(File.ReadAllLines(Path.ChangeExtension(result.Path,".csv")).Skip(1).SequenceEqual(["8.000,12.000,手动保留"]),"CSV excludes expired footage");
  Check(reports.Any(r=>r.Progress==0)&&reports.Any(r=>r.Progress>.9),"export progress is independent of buffer fill");
  var rescue=new Session(options with{Buffer=60,Audio=true},_=>{});
  for(int i=0;i<4;i++)File.Copy(black,Part(rescue,i));
  rescue.CollectRemaining(_=>new byte[48000*4*4],false,"","",default);
  // Simulate two otherwise valid takes with missing progress between them.
  var flags=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
  var rolling=new Session(options with{Buffer=60},_=>{});
  var flight=(List<Sample>)typeof(Session).GetField("samples",flags)!.GetValue(rolling)!;
  for(int i=0;i<40;i++){
   File.WriteAllBytes(Part(rolling,i),[1]);
   File.WriteAllBytes(Path.ChangeExtension(Part(rolling,i),".pcm"),[2]);
   flight.AddRange(Enumerable.Range(0,120).Select(j=>new Sample(2,1+j*.02,1)));
   if(i==15)flight[^1]=new Sample(-1,-1,-1);
   rolling.Reclaim(flight,0,i>=20?[new Cut(0,3,"换房通过")]:[]);
  }
  Check(File.Exists(Part(rolling,0))&&File.Exists(Path.ChangeExtension(Part(rolling,0),".pcm"))&&
   !File.Exists(Part(rolling,1))&&!File.Exists(Path.ChangeExtension(Part(rolling,1),".pcm"))&&
   Directory.GetFiles(rolling.Folder,"*.mkv").Length==31,
   "a late confirmed route survives while speculative storage stays at 15 extra blocks");
  foreach(var (buffer,landing) in new[]{(60,5.8),(120,5.8),(60,1.0)}){
   var wait=new Session(options with{Buffer=buffer,Audio=true},_=>{});
   var frames=(List<Sample>)typeof(Session).GetField("samples",flags)!.GetValue(wait)!;
   var candidates=(SortedSet<int>)typeof(Session).GetField("pending",flags)!.GetValue(wait)!;
   void Advance(IEnumerable<Sample> block){
    int i=frames.Count/120;
    File.WriteAllBytes(Part(wait,i),[1]);File.WriteAllBytes(Path.ChangeExtension(Part(wait,i),".pcm"),[2]);
    frames.AddRange(block);
    if(i<buffer/4)return;
    int begin=Math.Max(0,(i-buffer/4-(candidates.Count>0?15:8))*120);
    var slice=frames.GetRange(begin,frames.Count-begin);
    var plan=Planner.Build(slice,[],wait.Rules);
    wait.Reclaim(slice,begin,plan.Clips,plan.PendingAttempt);
   }
   for(int i=0;i<2;i++)Advance(Enumerable.Range(i*120,120).Select(j=>new Sample(4,1+j*.04,4)));
   for(int i=0;i<45;i++)Advance(Enumerable.Range(0,120).Select(j=>
    new Sample(5,(i==0&&j==15)||(i==37&&j==24)?66:10.6,4)));
   var paused=Planner.Build(frames,[],wait.Rules);
   Check(paused.Clips.Count==0&&paused.PendingAttempt is {Start:0,End:8}&&
    candidates.SetEquals([0,1])&&File.Exists(Part(wait,0))&&File.Exists(Path.ChangeExtension(Part(wait,1),".pcm"))&&
    !File.Exists(Part(wait,4))&&Directory.GetFiles(wait.Folder,"*.mkv").Length<=buffer/4+15,
    $"{buffer}s replay cache protects only the approach during a three-minute death freeze");
   // The landing is well outside the original planning window. More than
   // 15 new speculative blocks must not evict the now-confirmed path.
   for(int i=0;i<buffer/4+20;i++)Advance(Enumerable.Range(0,120).Select(j=>new Sample(5,landing+j*.03,4)));
   bool earned=landing>1;
   Check(File.Exists(Part(wait,0))==earned&&File.Exists(Path.ChangeExtension(Part(wait,1),".pcm"))==earned&&
    !candidates.Contains(0)&&candidates.Count<=15&&Planner.Build(frames,[],wait.Rules).Clips.Any()==earned,
    $"{buffer}s replay cache resolves a delayed return to {(earned?"a new":"the original")} checkpoint");
  }
  var interrupted=new Session(options,_=>{});
  File.Copy(black,Part(interrupted,0));
  interrupted.CollectRemaining(_=>null,false,"","",default);
  var lastLife=(List<Sample>)typeof(Session).GetField("samples",flags)!.GetValue(interrupted)!;
  for(int i=0;i<120;i++)lastLife[i]=i<90?new Sample(4,1+i*.04,4):new Sample(5,4.6,4);
  File.Copy(black,Part(interrupted,1));
  interrupted.CollectRemaining(_=>null,false,"","",default);
  var unfinished=interrupted.Finish("",default);
  Check(unfinished.Count==0&&unfinished.Path.EndsWith("_未剪辑.mp4")&&unfinished.Note.Contains("补剪素材")&&
        Inspect(unfinished.Path[..^"_未剪辑.mp4".Length]+"_补剪素材.mkv")== (200,0d),
        "stopping before respawn rescues the expired approach separately without inventing success");
  var dark=new Sample(-1,-1,-1);
  // A long post-game wait can expire both the final run and rating
  // before Finish gets a chance to inspect the center of the screen.
  List<Sample> finale=[..Enumerable.Repeat(new Sample(8,2,5),120),
   ..Enumerable.Range(0,540).Select(i=>new Sample(9,1+i*.04,5)),
   ..Enumerable.Repeat(dark,14),
   ..Enumerable.Range(0,136).Select(i=>new Sample(9,10-i*.04,7)),
   ..Enumerable.Repeat(dark,105*30)];
  finale[809]=finale[809] with {Count=0};
  Check(Session.PendingRatings(finale).ToList() is [{Start:4,End:39}] &&
        !Session.PendingRatings([..Enumerable.Repeat(new Sample(9,2,5),90),..Enumerable.Repeat(dark,300)]).Any(),
        "track a moving finish across a fade with a bad last digit, not an idle menu");
  foreach(int buffer in new[]{60,120}){
   var hold=new Session(options with{Buffer=buffer},_=>{});
   var history=(List<Sample>)typeof(Session).GetField("samples",flags)!.GetValue(hold)!;
   for(int i=0;i<finale.Count/120;i++){
    File.WriteAllBytes(Part(hold,i),[1]);
    history.AddRange(finale.GetRange(i*120,120));
    int begin=Math.Max(0,(i-buffer/4-8)*120);
    hold.Reclaim(history.GetRange(begin,history.Count-begin),begin,[]);
   }
   Check(Enumerable.Range(1,9).All(k=>File.Exists(Part(hold,k)))&&
         Directory.GetFiles(hold.Folder,"*.mkv").Length<=buffer/4+15,
         $"the {buffer}s buffer holds the approach and voting screen inside the existing reserve");
  }
  List<Sample> uncertain=[..Enumerable.Range(0,90).Select(j=>new Sample(4,1+j*.05,3)),
   ..Enumerable.Range(0,40).Select(j=>dark with{DimLevel=(byte)(8*Math.Abs(j-20))}),
   ..Enumerable.Repeat(new Sample(7,10,4),40)];
  Check(Session.UnconfirmedRooms(uncertain,[]) is [{End:3}] &&
   Session.UnconfirmedRooms(uncertain,[new Cut(0,3,"换房通过")]).Count==0 &&
   Session.UnconfirmedRooms(uncertain.Select(f=>f.Count==4?new Sample(4,5,3):f).ToList(),[]).Count==0 &&
   Session.UnconfirmedRooms(uncertain.Select(f=>f.Count<0?dark with{DimLevel=90}:f).ToList(),[]).Count==0,
   "rescue only an unselected moving approach across a fade, not a menu or idle screen");
  var portal=new Session(options with {Buffer=60},_=>{});
  for(int i=0;i<3;i++)File.Copy(black,Part(portal,i));
  portal.CollectRemaining(_=>null,false,"","",default);
  var path=(List<Sample>)typeof(Session).GetField("samples",flags)!.GetValue(portal)!;
  for(int i=0;i<path.Count;i++)path[i]=uncertain[Math.Min(i,uncertain.Count-1)];
   ((List<Cut>)typeof(Session).GetField("locked",flags)!.GetValue(portal)!).Add(new Cut(0,1,"手动保留"));
  var rescuedRoom=portal.Finish("",default);
  var restoredRoom=Path.ChangeExtension(rescuedRoom.Path,null)+"_补剪素材.mkv";
   Check(rescuedRoom.Count==1&&rescuedRoom.Saved==1&&Inspect(restoredRoom)==(200,0d),
    "an uncertain portal is rescued even when the first second of its block was selected");
  var samples=(List<Sample>)typeof(Session).GetField("samples",flags)!.GetValue(rescue)!;
  for(int i=0;i<samples.Count;i++)samples[i]=new Sample(2,1,1,Item1:(short)(i<7*30?3:5));
  var locked=(List<Cut>)typeof(Session).GetField("locked",flags)!.GetValue(rescue)!;
  locked.AddRange([new Cut(1,5,"手动保留"),new Cut(10,13,"手动保留")]);
  var protectedEdit=rescue.Finish("",default);
  var guard=Media.Probe(Path.ChangeExtension(protectedEdit.Path,null)+"_补剪素材.mkv",default);
  Check(protectedEdit.Count==2 && protectedEdit.Saved==7 && guard.Audio && Math.Abs(guard.Seconds-8)<.02 &&
   protectedEdit.Note.Contains("补剪素材") && !Directory.Exists(rescue.Folder),
   "a missed progress gap keeps just the neighboring source blocks with audio, separate from the edit");
  var gaps=new Session(options with {Buffer=60},_=>{});
  for(int i=0;i<3;i++)File.Copy(black,Part(gaps,i));
  gaps.CollectRemaining(_=>null,false,"","",default);
  File.Delete(Part(gaps,1));gaps.MarkAt(12);
  var split=gaps.Finish("",default);
  Check(Inspect(split.Path)==(400,0d)&&File.ReadAllLines(Path.ChangeExtension(split.Path,".csv")).Skip(1)
   .SequenceEqual(["0.000,4.000,手动保留","8.000,12.000,手动保留"]),"split a mark across a missing middle block");
  Check(split.Cuts is [{Start:0,End:4,Reason:"手动保留"},{Start:4,End:8,Reason:"手动保留"}]&&
   split.Saved==split.Cuts[^1].End,"recorded cuts refer to the final movie, excluding cache gaps");
  var expired=new Session(options,_=>{});
  for(int i=0;i<2;i++)File.Copy(black,Part(expired,i));
  File.WriteAllBytes(Part(expired,2),[]);
  expired.CollectRemaining(_=>null,false,"","",default);expired.MarkAt(3);
  var backup=expired.Finish("",default);
  Check(backup.Count==0&&backup.Path.EndsWith("_未剪辑.mp4")&&Inspect(backup.Path)==(200,0d)&&
   backup.SavedLabel.Contains("仅保存最近 4 秒"),"save recent footage if every requested cut has expired");
  Check(backup.Cuts is [{Start:0,End:4,Reason:"未剪辑 · 所选片段已超出回看范围"}]&&backup.Saved==4&&
   File.ReadAllLines(Path.ChangeExtension(backup.Path,".csv")).Last().EndsWith(backup.Cuts[0].Reason),"fallback footage stays editable with the reason in the CSV");
  Check(Session.UncutReason(Enumerable.Repeat(new Sample(0,1,1),80).ToList(),false)=="没找到符合当前设置的片段",
    "valid HUD with no qualifying runs has a separate explanation");
  var full=new Session(options with{Buffer=0,Audio=true},reports.Add);
  for(int i=0;i<3;i++)File.Copy(black,Part(full,i));
  string collision=full.Folder[..^3]+"_原片.mkv";
  File.WriteAllText(collision,"original");
  byte[] pcm=new byte[4*48000*4];pcm[8000]=123;
  full.CollectRemaining(_=>pcm,false,"","",default);
  Check(full.RequiredFreeBytes>(1L<<30)&&reports.Last() is {Removed:0,Kept:3}&&File.Exists(Part(full,0)),"full recording retains every block and reserves export space");
  full.MarkAt(2);
  var edited=full.Finish("",default);
  var original=full.OriginalPath!;
  Check(File.ReadAllText(collision)=="original"&&original!=collision&&Inspect(original)==(600,0d)&&
    Media.Probe(original,default).Audio&&Inspect(edited.Path)==(100,0d)&&!Directory.Exists(full.Folder),
    "save all twelve seconds plus a separate two-second edit without overwriting another movie");
  var decoded=Path.Combine(dir,"restored.pcm");
  Media.Command(["-i",original,"-vn","-f","s16le",decoded],default);
  Check(File.ReadAllBytes(decoded).SequenceEqual(pcm.Concat(pcm).Concat(pcm)),"original has unmodified game sound across block boundaries");
  var failure=new Session(options with{Buffer=0},r=>{if(r.Status.Contains("整理"))throw new IOException("test");});
  File.Copy(black,Part(failure,0));
  failure.CollectRemaining(_=>null,false,"","",default);failure.MarkAt(1);
  try{failure.Finish("",default);}catch(IOException e)when(e.Message=="test"){}
  Check(File.Exists(Part(failure,0))&&File.Exists(failure.OriginalPath)&&!Media.Probe(failure.OriginalPath!,default).Audio,
    "interrupted edit keeps silent original and source blocks");
  var tail=new Session(options with{Buffer=0,Audio=true},_=>{});
  File.Copy(black,Part(tail,0));
  Media.Command(["-i",black,"-t","1.14","-c:v","copy",Part(tail,1)],default);
  tail.CollectRemaining(_=>pcm,false,"","",default);
  var only=tail.Finish("",default);
  Check(only.Count==0&&only.Path==only.OriginalPath&&only.Note.Contains("未能稳定读到死亡数和坐标")&&
    only.SavedLabel=="原片已保存 · 未剪辑"&&Inspect(only.Path)==(257,0d)&&
    Math.Abs(Media.Probe(only.Path,default).Seconds-5.14)<.03,"no candidates use the original directly, with a partial last block");
  var failedJoin=new Session(options with{Buffer=0},_=>{});
  File.Copy(black,Part(failedJoin,0));File.Copy(black,Part(failedJoin,1));
  failedJoin.CollectRemaining(_=>null,false,"","",default);
  File.Delete(Part(failedJoin,0));
  try{failedJoin.Finish("",default);}catch(InvalidDataException){}
  Check(failedJoin.OriginalPath==null&&File.Exists(Part(failedJoin,1)),"failed original assembly leaves source blocks available");
 }
 [STAThread] static void Main(string[] args){
  CultureInfo.DefaultThreadCurrentCulture=CultureInfo.InvariantCulture;
  var dir=Directory.CreateTempSubdirectory("越刺 live checks ").FullName;
  try{
   if(args.Contains("--capture")){
    WindowCapture.Run(dir,args.Contains("--cpu"),args.Contains("--pause"),args.Contains("--stop-hidden"));return;
   }
   PauseChecks.Run(dir,Check);
   HudChecks();
   var gate=new StartGate();
   var one=new Target(1,(IntPtr)11,"a");var two=new Target(2,(IntPtr)22,"b");
   Check(!gate.Confirm(one,0)&&gate.Expired(1,two.Hwnd)&&!gate.Confirm(two,5),"confirmation is scoped to the same game");
   Check(gate.Expired(8005,two.Hwnd)&&!gate.Confirm(two,8006)&&gate.Confirm(two,9000),"first request expires after 8 seconds");
   gate.Arm(10000);
   var wide=(2560,1440);var tall=(2560,1600);
   Check(!gate.Ready(null,10500,default)&&!gate.Ready(one,11000,wide)&&!gate.Ready(two,11250,wide)&&!gate.Ready(two,11500,wide)&&
    gate.Ready(two,11560,wide),"arm waits for stable foreground, ignores rapid switches");
   Check(!gate.Ready(two,11600,tall)&&!gate.Ready(two,11890,tall)&&gate.Ready(two,11900,tall),
    "same game must settle again after a fullscreen resize");
   Check(!gate.Ready(two,12000,default)&&!gate.Ready(two,13000,tall)&&gate.Ready(two,13300,tall),
    "a zero-sized window restarts the stable interval");
   Check(gate.Expired(130000,two.Hwnd)&&!gate.Ready(two,130000,tall),"expired wait cannot start");
   Preferences(dir);
   EditorIntegration(dir);
   RecognitionChecks.Run(dir,Check);
   Dictionary<int,double> taps=new(){{'J',.1},{'W',.3},{'A',.98}};
   var pose=PawTrack.State(['W'],1,taps);
   Check(pose.Lit.SequenceEqual(new int[]{'A','W'})&&!taps.ContainsKey('J'),"preserve short taps and held keys, expire released keys");
   Check(new AudioTap().Slice(1,13L*3600*48000,480).Length==1920,"64-bit audio sample offset");
   Recovery(dir);
   string input=Path.Combine(dir,"4s.mkv");
   Media.Command(["-f","lavfi","-i","testsrc2=size=320x200:rate=50:duration=4","-f","lavfi","-i","anullsrc=r=48000:cl=stereo:d=4",
     "-c:v","libx264","-preset","ultrafast","-bf","0","-c:a","pcm_s16le",input],default);
   var movie=Media.Probe(input,default);
   var settings=new ExportPreferences{Cpu=true,Height=0};
   var cut=new Cut(5d/30,5d/30+.6,"test");
   var once=Media.Render([movie],[cut],Path.Combine(dir,"first.mp4"),settings,(_,_)=>{},default);
   var first=Inspect(once);
   Check(first==(30,0d),$"50 fps original audio, 0.6s cut ({first.Frames} frames at {first.Start}s)");
   var multiple=Media.Render([movie],[cut,cut,cut],Path.Combine(dir,"three.mp4"),settings,(_,_)=>{},default);
   Check(Inspect(multiple)==(90,0d),"successive cuts on fractional frame boundaries");
   foreach(int rate in new[]{100,120}){
    var raw=Path.Combine(dir,$"input-{rate}.mkv");
    Media.Command(["-f","lavfi","-i",$"testsrc2=size=320x200:rate={rate}:duration=4","-f","lavfi","-i","anullsrc=r=48000:cl=stereo:d=4",
     "-c:v","libx264","-preset","ultrafast","-bf","0","-c:a","pcm_s16le",raw],default);
    var source=Media.Probe(raw,default);
    Check(source.Fps==rate&&Inspect(raw)==(rate*4,0d)&&Media.SmallFrames(source,false,new HudArea(0,0,1,1),default).Count==120,
      $"{rate} fps four-second block preserves 120 recognition samples");
    List<Cut> pieces=[new(5d/30,19d/30,"one"),new(37d/30,70d/30,"two"),new(89d/30,113d/30,"three")];
    var moviePath=Media.Render([source],pieces,Path.Combine(dir,$"export-{rate}.mp4"),settings with{Rate=rate},(_,_)=>{},default);
    var actual=Media.Probe(moviePath,default);
    var expected=pieces.Sum(c=>(int)Math.Round(c.Length*rate));
    Check(actual.Audio&&actual.Fps==rate&&Inspect(moviePath)==(expected,0d),$"{rate} fps fractional cuts keep audio and the expected frame count");
   }
   Console.WriteLine($"{passed} checks passed");
  }finally{Directory.Delete(dir,true);}
 }
}
