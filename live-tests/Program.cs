using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text.Json;
using SpikeCut;

// Run on Windows with ffmpeg and ffprobe on PATH. No game, recording device or user settings needed.
static class Program {
 static int passed;
 static void Check(bool ok,string name){
  if(!ok)throw new Exception("FAIL "+name);
  Console.WriteLine("PASS "+name);passed++;
 }
 static (int Frames,double Start) Inspect(string file){
  var info=new ProcessStartInfo("ffprobe.exe"){UseShellExecute=false,RedirectStandardOutput=true,CreateNoWindow=true};
  foreach(string a in new[]{"-v","error","-select_streams","v:0","-count_frames","-show_entries","stream=nb_read_frames,start_time","-of","json",file})
   info.ArgumentList.Add(a);
  using var p=Process.Start(info)!;
  using var json=JsonDocument.Parse(p.StandardOutput.ReadToEnd());p.WaitForExit();
  var stream=json.RootElement.GetProperty("streams")[0];
  return (int.Parse(stream.GetProperty("nb_read_frames").GetString()!),double.Parse(stream.GetProperty("start_time").GetString()!));
 }
 static void Preferences(string dir){
  var file=Path.Combine(dir,"settings","live.json");
  var panel=new PanelWindow(file);
  Check((string)panel.Profile.SelectedValue=="50","default capture rate");
  panel.Profile.SelectedValue="cpu";panel.Hud.SelectedIndex=1;
  panel.BufferTime.SelectedIndex=2;panel.Tail.IsChecked=false;panel.Close();
  var opt=JsonSerializer.Deserialize<Options>(File.ReadAllText(file))!;
  Check(opt is {Fps:30,Cpu:true,Layout:2,Buffer:300,Tail:false,Paws:{Corner:1,Desk:2}},"save settings on close without recording");
  var reopened=new PanelWindow(file);
  Check((string)reopened.Profile.SelectedValue=="cpu"&&reopened.BufferTime.SelectedIndex==2,"restore recording profile");
  reopened.Profile.SelectedValue="60";reopened.Close();
  Check(JsonSerializer.Deserialize<Options>(File.ReadAllText(file)) is {Fps:60,Cpu:false},"replace previous profile");
  File.WriteAllText(file,"{broken");new PanelWindow(file).Close();
  Check(File.ReadAllText(file)=="{broken","leave untouched unreadable settings alone");
  Check(PanelWindow.FormatClock(90061)=="25:01:01","clock across midnight");
 }
 static void EditorIntegration(string dir){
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
  Check(live.MarkAt(12.1),"accept a manual mark just before finalization");
  var result=live.Finish(note,default);
  Check(!live.MarkAt(13)&&result is {Count:1,Removed:2,Saved:4},"flush late marker before export");
  Check(Inspect(result.Path)==(200,0d),"export exactly the remaining four seconds");
  Check(File.ReadAllLines(Path.ChangeExtension(result.Path,".csv")).Skip(1).SequenceEqual(["8.000,12.000,手动保留"]),"CSV excludes expired footage");
  Check(reports.Any(r=>r.Progress==0)&&reports.Any(r=>r.Progress>.9),"export progress is independent of buffer fill");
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
  Check(backup.Count==0&&backup.Path.EndsWith("_待检查.mp4")&&Inspect(backup.Path)==(200,0d),"save recent footage if every requested cut has expired");
  Check(backup.Cuts is [{Start:0,End:4,Reason:"兜底"}]&&backup.Saved==4,"fallback footage stays editable");
 }
 [STAThread] static void Main(string[] args){
  CultureInfo.DefaultThreadCurrentCulture=CultureInfo.InvariantCulture;
  var dir=Directory.CreateTempSubdirectory("越刺 live checks ").FullName;
  try{
   if(args.Contains("--capture")){
    WindowCapture.Run(dir,args.Contains("--cpu"));return;
   }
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
   Console.WriteLine($"{passed} checks passed");
  }finally{Directory.Delete(dir,true);}
 }
}
