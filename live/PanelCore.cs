using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Interop;
namespace SpikeCut;
// Shared recording logic for the desktop workspace and standalone capture window.
public partial class PanelWindow {
 [DllImport("user32.dll")]static extern bool RegisterHotKey(IntPtr hwnd,int id,uint flags,uint key);
 [DllImport("user32.dll")]static extern bool UnregisterHotKey(IntPtr hwnd,int id);
 [DllImport("user32.dll")]static extern IntPtr GetForegroundWindow();
 [DllImport("user32.dll")]static extern bool IsWindowEnabled(IntPtr hwnd);
 string prefs="";
 string savedSettings="";
 IntPtr hwnd;Session? session;bool busy,closing,confirming,skipWarning;volatile bool stopped;string music="";
 string output=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos),"越刺实时剪辑");
 DateTime lastMark;
 PawOptions paws=new();
 internal static string SettingsFile=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"YueCi","live.json");
 Window host=null!;
 HwndSource? hook;
 ExportPreferences? shared;
 private partial CutProfile RecordingCuts();
 partial void RestoreLegacyCuts(Options value);
 string CaptureJson(Options opt){
  if(shared==null)return JsonSerializer.Serialize(opt);
  // These fields were stored by the pre-integration recorder. cuts.json is authoritative now.
  var node=JsonSerializer.SerializeToNode(opt)!.AsObject();
  node.Remove(nameof(Options.Layout));node.Remove(nameof(Options.Tail));
  return node.ToJsonString();
 }
 partial void CaptureChanged(bool running);
 partial void MovieSaved(Result result);
 partial void BeforePawSettings();
 partial void FieldsUpdated();
 bool isolated;
 static readonly int[] Buffers=[60,120,300,0];
 void ShowRetention(){
  bool full=BufferTime.SelectedIndex==3;
  RetentionNotice.Text=full?"保留完整录屏和成片，磁盘空间不足时会提前停录。":"未选片段会自动删除，无法恢复。重要挑战请选择「全程 + 原片」。";
  Bar.ToolTip=full?"录制时保留全部视频块，停录后显示合成进度":"录制时显示回看缓存用量。换房或长时间未存档时，可能额外暂存最多 60 秒画面。停录后显示合成进度。";
 }
 void ConnectHotkeys(){
  if(hook!=null)return;
  if(!isolated){
   hwnd=new WindowInteropHelper(host).Handle;
   if(hwnd==IntPtr.Zero)return;
   hook=HwndSource.FromHwnd(hwnd);
   hook.AddHook(Hotkey);
  }
  string Register(int id,int fn){
   uint key=(uint)(0x6f+fn);
   if(isolated||RegisterHotKey(hwnd,id,0x4002,key))return $"Ctrl + F{fn}";
   return RegisterHotKey(hwnd,id,0x4006,key)?$"Ctrl + Shift + F{fn}":"";
  }
  toggleKey=Register(81,8);
  string pinKey=Register(82,9),stateKey=Register(83,10);
  Keys.Text=(toggleKey==""?"开始键被占用":toggleKey+" 开停")+"    "+
   (pinKey==""?"标记键被占用":pinKey+" 保留 30 秒")+"    "+(stateKey==""?"状态键被占用":stateKey+" 查状态");
  Keys.ToolTip="游戏内首次开始时，8 秒内再按一次开停键确认。若快捷键被占用，请关闭其他越刺窗口后重新进入实时剪辑页。";
  if(toggleKey!="Ctrl + F8"||pinKey!="Ctrl + F9"||stateKey!="Ctrl + F10")
   Status.Text="部分快捷键已被占用，请按下方显示的组合键操作。请勿同时开启多个越刺录制窗口。";
 }
 void DisconnectHotkeys(){
  feedback?.Dispose();feedback=null;
  if(hook==null)return;
  UnregisterHotKey(hwnd,81);UnregisterHotKey(hwnd,82);UnregisterHotKey(hwnd,83);
  if(!hook.IsDisposed)hook.RemoveHook(Hotkey);
  hook=null;hwnd=IntPtr.Zero;
 }
 internal bool RequestClose(){
  if(busy){closing=true;Stop();return false;}
  CancelGate("已取消待录。",true);
  ClearGate();
  var opt=Current();
  if(CaptureJson(opt)!=savedSettings)SaveOptions(opt);
  DisconnectHotkeys();return true;
 }
 void InitializePanel(Window window,string preferencesPath,ExportPreferences? defaults=null){
  host=window;prefs=Path.GetFullPath(preferencesPath);shared=defaults;
  if(isolated)Games=new(()=>IntPtr.Zero,_=>null,()=>[]);
  watchGame.Tick+=WatchGame;
  if(defaults!=null&&!File.Exists(prefs)){
   if(defaults.CustomFolder&&Directory.Exists(defaults.Folder))output=defaults.Folder;
   Audio.IsChecked=defaults.Audio||defaults.Remix;
   Remix.IsChecked=defaults.Remix;
   if(File.Exists(defaults.Music))music=defaults.Music;
  }
  try{
   if(File.Exists(prefs)&&JsonSerializer.Deserialize<Options>(File.ReadAllText(prefs)) is Options p){
    if(Directory.Exists(p.Output))output=p.Output;
    Profile.SelectedValue=p.Cpu?"cpu":p.Fps switch{
     50 when p.Light50=>"light50", 30 or 60 or 100 or 120=>p.Fps.ToString(CultureInfo.InvariantCulture), _=>"50"};
    RestoreLegacyCuts(p);
    int index=Array.IndexOf(Buffers,p.Buffer);
    BufferTime.SelectedIndex=index<0?1:index;
    Audio.IsChecked=p.Audio;Remix.IsChecked=p.Remix;
    ShowIndicator.IsChecked=p.Indicator;PlayCues.IsChecked=p.Cues;
    paws=p.Paws??new();
    if(File.Exists(p.Music))music=p.Music;
   }
  }catch{}
  UpdateFields();Refresh();ShowPaws();
  if(paws.UseLocal&&paws.SkinFile!=null){
   try{paws=paws with{Skin=new LocalSkin(paws.SkinFile)};ShowPaws();}
   catch{Status.Text="本地按键猫皮肤不可用，暂用内置款。可在「键位与预览」重新选择 config.json。";}
  }
  savedSettings=CaptureJson(Current());
  ShowRetention();
  BufferTime.SelectionChanged+=(_,_)=>{skipWarning=false;CancelGate("回看缓存已更改，请重新确认。");ShowRetention();};
 }
 internal static string FormatClock(double seconds){
  var elapsed=TimeSpan.FromSeconds(seconds);
  return $"{(long)elapsed.TotalHours:D2}:{elapsed.Minutes:D2}:{elapsed.Seconds:D2}";
 }
 Options Current(CutProfile? snapshot=null){
  var mode=Profile.SelectedValue as string;
  var fps=mode switch{"30" or "cpu"=>30,"60"=>60,"100"=>100,"120"=>120,_=>50};
  var cuts=snapshot??RecordingCuts();
  return new(output,fps,Buffers[BufferTime.SelectedIndex],Audio.IsChecked==true,cuts.Rules.Tail,mode=="cpu",cuts.Layout,music,Remix.IsChecked==true,paws,
   ShowIndicator.IsChecked==true,PlayCues.IsChecked==true,Light50:mode=="light50");
 }
 void SaveOptions(Options opt){
  var temp=prefs+"."+Guid.NewGuid().ToString("N")+".tmp";
  try{
   var json=CaptureJson(opt);
   Directory.CreateDirectory(Path.GetDirectoryName(prefs)!);
   File.WriteAllText(temp,json);
   File.Move(temp,prefs,true);
   savedSettings=json;
  }
  catch(Exception ex){Status.Text="设置保存失败。"+ex.Message;}
  finally{try{File.Delete(temp);}catch(IOException){}catch(UnauthorizedAccessException){}}
 }
 void ShowPaws(){
  PawOn.IsChecked=paws.Enabled;
  Pose icon=new(4,4,false,1,['D','N']);
  PawIcon.Source=paws.Skin?.Draw(icon,210,124,paws.Desk)??PawArt.Draw(icon,210,124,paws.White,paws.Desk);
  string name=paws.Skin!=null?"本地皮肤":paws.White?"白猫 · 雪团":"橘猫 · 橘子";
  PawInfo.Text=paws.Enabled?$"{name}  ·  {paws.Selected.Length} 键  ·  仅前台游戏":$"{name}  ·  可自选键位、大小与位置";
 }
 void PawSettings(object sender,RoutedEventArgs e){
  BeforePawSettings();
  var dialog=new PawWindow(host,paws,Targets.SelectedItem as Target);
  if(dialog.ShowDialog()==true){paws=dialog.Result;ShowPaws();SaveOptions(Current());}
 }
 void PawClick(object sender,RoutedEventArgs e){
  paws=paws with{Enabled=PawOn.IsChecked==true};ShowPaws();SaveOptions(Current());
 }
 void UpdateFields(){
  Folder.Text=output;Folder.ToolTip=output;
  Remix.IsEnabled=Audio.IsChecked==true;if(!Remix.IsEnabled)Remix.IsChecked=false;
  MusicBox.Visibility=Remix.IsChecked==true?Visibility.Visible:Visibility.Collapsed;
  Song.Text=music==""?"仅还原跳跃和存档音效":Path.GetFileName(music);
  FieldsUpdated();
 }
 void Refresh(){var list=Games.List();Targets.ItemsSource=list;Targets.SelectedIndex=list.Count>0?0:-1;
  if(list.Count==0)Status.Text="可先点「回游戏开录」，再启动游戏。也可以启动后点刷新。";
  else if(list.Count>1)Status.Text="检测到多个游戏窗口。点「回游戏开录」，再切回要录的那个。";
  else Status.Text="全屏时请点「回游戏开录」。保持死亡数和 X、Y 坐标可见。";
 }
 void RefreshTargets(object sender,RoutedEventArgs e)=>Refresh();
 void AudioClick(object sender,RoutedEventArgs e)=>UpdateFields();
 void ClearSong(object sender,RoutedEventArgs e){music="";UpdateFields();}
 void ChooseSong(object sender,RoutedEventArgs e){
  var d=new Microsoft.Win32.OpenFileDialog{Filter="音频文件|*.mp3;*.wav;*.flac;*.ogg;*.m4a;*.aac"};
  if(d.ShowDialog(host)==true){music=d.FileName;UpdateFields();}
 }
 void ChooseFolder(object sender,RoutedEventArgs e){
  var d=new Microsoft.Win32.OpenFolderDialog{Title="选择成片与临时缓存的存放位置"};
  if(d.ShowDialog(host)==true){output=d.FolderName;UpdateFields();}
 }
 void Reveal(object sender,RoutedEventArgs e){
  try{Directory.CreateDirectory(output);Process.Start(new ProcessStartInfo(output){UseShellExecute=true});}
  catch(Exception ex){Status.Text=ex.Message;}
 }
 void Mark(object sender,RoutedEventArgs e){
  if(session==null||!Pin.IsEnabled||stopped||waitingForPicture!=null)return;
  if(!session.Mark())return;
  lastMark=DateTime.UtcNow;Status.Text="已标记近 30 秒，停止时一起合成。";
  Notify(CaptureSignal.Marked);
 }
 IntPtr Hotkey(IntPtr window,int msg,IntPtr w,IntPtr l,ref bool handled){
  if(msg!=0x312||(int)w is <81 or >83)return IntPtr.Zero;
  handled=true;
  if(confirming||!busy&&!Interactive)return IntPtr.Zero;
  var fg=Games.Current();
  if((int)w==83){ShowState(fg);return IntPtr.Zero;}
  if((int)w==82){
   if(Pin.IsEnabled)Mark(this,new());else ShowState(fg);
   return IntPtr.Zero;
  }
  if(busy){
   if(stopped)ShowState(fg);else Stop();
  }else if(gate.Armed){
   if(gate.Expired(Environment.TickCount64,fg))CancelGate("等待超时，未开始录制。");
   else if(Games.Resolve(fg) is { Active:true } active)StartForeground(active);
   else CancelGate("已取消待录。");
  }else if(fg==hwnd&&fg!=IntPtr.Zero)ToggleClick(this,new());
  else if(Games.Resolve(fg) is {Active:true} target)GameShortcut(target);
  else{
   CancelGate("未确认，已取消录制请求。",true);
   Status.Text="请在游戏或越刺窗口里使用开始快捷键。";
   Notify(CaptureSignal.Failed,target:IntPtr.Zero);
  }
  return IntPtr.Zero;
 }
 void Stop(string reason=""){
  if(stopped)return;
  stopped=true;Pin.IsEnabled=Toggle.IsEnabled=false;Badge.Text="●  收尾中";Toggle.Content="正在收尾…";
  if(reason.Length>0){
   Status.Text=reason;
   Notify(CaptureSignal.Failed,reason);
  }else{
   if(waitingForPicture!=null)Status.Text="已停止录制，正在保存已采集的画面。";
   Notify(CaptureSignal.Finishing);
  }
  waitingForPicture=null;
 }
 bool ApproveButton(bool arm){
  if(skipWarning)return true;
  confirming=true;
  try{
   var dialog=new RecordingWarning(host,Buffers[BufferTime.SelectedIndex],arm);
   if(dialog.ShowDialog()!=true){Status.Text="已取消，本次没有开始录制。";return false;}
   skipWarning=dialog.SkipUntilExit.IsChecked==true;
   return true;
  }catch(Exception ex){Status.Text="无法显示录制提醒，未开始录制。"+ex.Message;return false;}
  finally{confirming=false;}
 }
 void ToggleClick(object sender,RoutedEventArgs e){
  if(busy){Stop();return;}
  if(gate.Armed){CancelGate("已取消待录。");return;}
  if(confirming||!Toggle.IsEnabled)return;
  CancelGate("已取消快捷键请求。",true);
  if(Targets.SelectedItem is not Target {Active:true} target){
   ArmClick(sender,e);return;
  }
  if(ApproveButton(false))BeginCapture(target,false);
 }
 HudState lastHud;
 // A pause or transition must not count as the first half of a warning.
 // Switch back immediately when a readable block arrives. The recording
 // clock and the ability to mark recent video are independent of this hint.
 internal static HudState? HudNotice(HudState current,ref int missing,ref HudState previous){
  static bool Hidden(HudState s)=>s is HudState.Menu or HudState.WaitingForGame;
  bool shown=missing>=2;
  bool changed=missing>0&&previous!=current;
  if(changed&&Hidden(previous)!=Hidden(current))missing=0;
  previous=current;
  missing=current==HudState.Ready?0:Math.Min(2,missing+1);
  if(missing<2)return shown?HudState.Ready:null;
  return !shown||changed?current:null;
 }
 void ProgressReport(Session owner,Options opt,Report r){
  if(!busy||session!=owner)return;
  if(r.Phase==CapturePhase.Ended){Stop(r.Status);return;}
  bool exporting=r.Progress.HasValue;
  if(exporting&&!stopped)Stop();
  if(!stopped){
   // Connection changes are not analysis blocks. Keep the last analyzed
   // duration and counters visible until the next completed block arrives.
   if(r.Handle!=IntPtr.Zero)captureHandle=r.Handle;
   if(r.Phase==CapturePhase.Waiting){
    waitingForPicture=string.IsNullOrWhiteSpace(r.Status)?"画面暂时中断，正在等待游戏恢复。":r.Status;
    lastMark=default;Pin.IsEnabled=false;Badge.Text="●  等待画面";
    Status.Text=waitingForPicture;
    Notify(CaptureSignal.Waiting,waitingForPicture,audible:false);
    return;
   }
   if(r.Phase==CapturePhase.Resumed||(r.Phase==CapturePhase.Connected&&waitingForPicture!=null)){
    bool first=!receiving;
    waitingForPicture=null;receiving=true;missingHud=0;lastMark=default;
    Pin.IsEnabled=true;Badge.Text="●  采集中";
    Status.Text=string.IsNullOrWhiteSpace(r.Status)?"游戏画面已恢复，继续录制。":r.Status;
    Notify(first?CaptureSignal.Recording:CaptureSignal.Resumed,audible:first);
    return;
   }
   if(waitingForPicture!=null)return;
   if(!receiving&&r.Phase==CapturePhase.Connected){
    receiving=true;Pin.IsEnabled=true;Badge.Text="●  采集中";
    Notify(CaptureSignal.Recording);
   }
   if(receiving&&r.Phase==CapturePhase.Block&&HudNotice(r.Hud,ref missingHud,ref lastHud) is {} notice){
    Notify(notice==HudState.Ready?CaptureSignal.Recording:CaptureSignal.NoHud,Session.HudLabel(notice),audible:false);
   }
  }else if(!exporting)return;
  Clock.Text=FormatClock(r.Time);
  Counters.Text=$"{r.Deaths}   /   {r.Saves}";
  Bar.IsIndeterminate=opt.Buffer==0&&!exporting;
  Bar.Value=100*Math.Clamp(r.Progress??(opt.Buffer==0?0:r.Time/opt.Buffer),0,1);
  if(exporting||DateTime.UtcNow-lastMark>TimeSpan.FromSeconds(3))
   Status.Text=exporting||opt.Buffer==0?r.Status:r.Status+$"    ·    已回收 {r.Removed*4} 秒";
 }
 async void BeginCapture(Target target,bool inGame){
  if(busy||confirming)return;
  captureHandle=target.Hwnd;
  try{
   if(!target.Active||inGame&&Games.Current()!=target.Hwnd)
    throw new InvalidOperationException("游戏窗口已切换，请回到游戏再开始。");
   var cuts=RecordingCuts();var opt=Current(cuts);
   Directory.CreateDirectory(output);
   SaveOptions(opt);
   if(new DriveInfo(Path.GetPathRoot(output)!).AvailableFreeSpace<2L*1024*1024*1024)throw new Exception("请换到至少剩余 2 GB 的磁盘。");
   busy=true;stopped=false;receiving=false;waitingForPicture=null;missingHud=0;lastMark=default;
   UpdateActions();
   Clock.Text="00:00:00";Bar.Value=0;Counters.Text="0   /   0";Status.Text="正在连接游戏窗口，请不要最小化游戏。";Badge.Text="●  连接中";
   Notify(CaptureSignal.Connecting,audible:false);
   Session? live=null;
   live=new Session(opt,r=>Dispatcher.InvokeAsync(()=>ProgressReport(live!,opt,r)),shared,cuts);
   session=live;
   var result=await Task.Run(()=>live.Live(target,()=>stopped,default));
   Bar.Value=100;Badge.Text=result.Count>0?"●  已保存":"●  已保存 · 未剪辑";
   Status.Text=result.Count>0?($"{result.Count} 段   ·   {result.Saved:F2} 秒   ·   {Path.GetFileName(result.Path)}\n"+result.Note).TrimEnd():
    $"{result.SavedLabel}。{result.Note}\n点「打开目录」找到 {Path.GetFileName(result.Path)}，可导入越刺剪辑台。";
   MovieSaved(result);
   Notify(CaptureSignal.Saved,result.SavedLabel);
  }catch(Exception ex){
   Badge.Text="●  已停止";
   Status.Text=ex.Message+(session?.OriginalPath is string path?"\n已保存原片  "+path:"")+(session!=null?"\n缓存目录  "+session.Folder:"");
   Notify(CaptureSignal.Failed,receiving?"录制或合成异常，请检查越刺":"未能开录，请检查越刺");
  }
  finally{
   Bar.IsIndeterminate=false;session=null;busy=false;receiving=false;waitingForPicture=null;Pin.IsEnabled=false;
   UpdateActions();if(closing)host.Close();
  }
 }
}
