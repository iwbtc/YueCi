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
 void ConnectHotkeys(){
  if(hook!=null)return;
  if(isolated){Keys.Text="Ctrl + F8  开始或停止      Ctrl + F9  保留近 30 秒";return;}
  hwnd=new WindowInteropHelper(host).Handle;
  if(hwnd==IntPtr.Zero)return;
  hook=HwndSource.FromHwnd(hwnd);
  hook.AddHook(Hotkey);
  bool f8=RegisterHotKey(hwnd,81,0x4002,0x77),f9=RegisterHotKey(hwnd,82,0x4002,0x78);
  Keys.Text=(f8?"Ctrl + F8  开始或停止":"开始快捷键已被占用")+"      "+(f9?"Ctrl + F9  保留近 30 秒":"保留快捷键已被占用");
 }
 void DisconnectHotkeys(){
  if(hook==null)return;
  UnregisterHotKey(hwnd,81);UnregisterHotKey(hwnd,82);
  if(!hook.IsDisposed)hook.RemoveHook(Hotkey);
  hook=null;hwnd=IntPtr.Zero;
 }
 internal bool RequestClose(){
  if(busy){closing=true;Stop();return false;}
  var opt=Current();
  if(CaptureJson(opt)!=savedSettings)SaveOptions(opt);
  DisconnectHotkeys();return true;
 }
 void InitializePanel(Window window,string preferencesPath,ExportPreferences? defaults=null){
  host=window;prefs=Path.GetFullPath(preferencesPath);shared=defaults;
  if(defaults!=null&&!File.Exists(prefs)){
   if(defaults.CustomFolder&&Directory.Exists(defaults.Folder))output=defaults.Folder;
   Audio.IsChecked=defaults.Audio||defaults.Remix;
   Remix.IsChecked=defaults.Remix;
   if(File.Exists(defaults.Music))music=defaults.Music;
  }
  try{
   if(File.Exists(prefs)&&JsonSerializer.Deserialize<Options>(File.ReadAllText(prefs)) is Options p){
    if(Directory.Exists(p.Output))output=p.Output;
    Profile.SelectedValue=p.Cpu?"cpu":p.Fps switch{30=>"30",60=>"60",_=>"50"};
    RestoreLegacyCuts(p);
    BufferTime.SelectedIndex=p.Buffer==300?2:p.Buffer==60?0:1;
    Audio.IsChecked=p.Audio;Remix.IsChecked=p.Remix;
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
  BufferTime.SelectionChanged+=(_,_)=>skipWarning=false;
 }
 internal static string FormatClock(double seconds){
  var elapsed=TimeSpan.FromSeconds(seconds);
  return $"{(long)elapsed.TotalHours:D2}:{elapsed.Minutes:D2}:{elapsed.Seconds:D2}";
 }
 Options Current(CutProfile? snapshot=null){
  var mode=Profile.SelectedValue as string;
  var fps=mode switch{"30" or "cpu"=>30,"60"=>60,_=>50};
  var cuts=snapshot??RecordingCuts();
  return new(output,fps,new[]{60,120,300}[BufferTime.SelectedIndex],Audio.IsChecked==true,cuts.Rules.Tail,mode=="cpu",cuts.Layout,music,Remix.IsChecked==true,paws);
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
 void Refresh(){List<Target> list=isolated?[]:Target.Find();Targets.ItemsSource=list;Targets.SelectedIndex=list.Count>0?0:-1;
  if(list.Count==0)Status.Text="未发现游戏，请启动游戏后点刷新。";
  else if(list.Count>1)Status.Text="检测到多个游戏窗口。可在游戏中按开始快捷键，自动选择当前游戏。";
  else Status.Text="进入关卡后开始。请显示左上角死亡次数和 X、Y 坐标。";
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
  if(session==null||!Pin.IsEnabled||stopped)return;
  if(!session.Mark())return;
  lastMark=DateTime.UtcNow;Status.Text="已标记近 30 秒，停止时一起合成。";
 }
 IntPtr Hotkey(IntPtr window,int msg,IntPtr w,IntPtr l,ref bool handled){
  if(msg==0x312){
   if(confirming||(!busy&&(!host.IsEnabled||!IsEnabled||!IsWindowEnabled(hwnd))))return IntPtr.Zero;
   if((int)w==81){
    if(!busy){
     var list=Target.Find();var fg=GetForegroundWindow();
     var target=list.FirstOrDefault(t=>t.Hwnd==fg);
     if(target==null&&fg!=hwnd){Status.Text="请在游戏或越刺窗口里使用开始快捷键。";return IntPtr.Zero;}
     if(target!=null){Targets.ItemsSource=list;Targets.SelectedItem=target;}
    }
    ToggleClick(this,new());handled=true;
   }else if((int)w==82){Mark(this,new());handled=true;}
  }
  return IntPtr.Zero;
 }
 void Stop(){
  stopped=true;Pin.IsEnabled=Toggle.IsEnabled=false;Badge.Text="●  收尾中";Toggle.Content="正在收尾…";
 }
 // Both Ctrl+F8 and the start button reach this gate before creating any capture files.
 bool ConfirmStart(int seconds){
  if(skipWarning)return true;
  confirming=true;
  try{
   var dialog=new RecordingWarning(host,seconds);
   if(dialog.ShowDialog()!=true)return false;
   skipWarning=dialog.SkipUntilExit.IsChecked==true;
   return true;
  }finally{confirming=false;}
 }
 async void ToggleClick(object sender,RoutedEventArgs e){
  if(busy){Stop();return;}
  if(confirming||!Toggle.IsEnabled)return;
  if(Targets.SelectedItem is not Target target||!target.Active){Refresh();Status.Text="请恢复游戏窗口，刷新并选中要录制的游戏。";return;}
  CutProfile cuts; Options opt;
  try{
   cuts=RecordingCuts();
   opt=Current(cuts);
   if(!ConfirmStart(opt.Buffer)){Status.Text="已取消，本次没有开始录制。";return;}
  }catch(Exception ex){Status.Text="无法显示录制提醒，未开始录制。"+ex.Message;return;}
  if(!target.Active){Status.Text="未开始录制。请恢复游戏窗口并重新选择。";return;}
  try{
   Directory.CreateDirectory(output);
   SaveOptions(opt);
   if(new DriveInfo(Path.GetPathRoot(output)!).AvailableFreeSpace<2L*1024*1024*1024)throw new Exception("请换到至少剩余 2 GB 的磁盘。");
   busy=true;stopped=false;lastMark=default;SettingsCard.IsEnabled=false;Toggle.Content="停止并生成视频";CaptureChanged(true);
   Clock.Text="00:00:00";Bar.Value=0;Counters.Text="0   /   0";Status.Text="正在连接游戏窗口，请不要最小化游戏。";Badge.Text="●  连接中";
   var live=new Session(opt,r=>Dispatcher.InvokeAsync(()=>{
    if(!busy)return;bool exporting=r.Progress.HasValue;
    if(exporting&&!stopped)Stop();
    if(!stopped){Badge.Text="●  采集中";Pin.IsEnabled=true;}
    Clock.Text=FormatClock(r.Time);
    Counters.Text=$"{r.Deaths}   /   {r.Saves}";
    Bar.Value=100*Math.Clamp(r.Progress??(r.Time/opt.Buffer),0,1);
    if(exporting||DateTime.UtcNow-lastMark>TimeSpan.FromSeconds(3))
     Status.Text=exporting?r.Status:r.Status+$"    ·    已回收 {r.Removed*4} 秒";
   }),shared,cuts);
   session=live;
   var result=await Task.Run(()=>live.Live(target,()=>stopped,default));
   Bar.Value=100;Badge.Text="●  已保存";Status.Text=($"{result.Count} 段   ·   {result.Saved:F2} 秒   ·   {Path.GetFileName(result.Path)}\n"+result.Note).TrimEnd();
   MovieSaved(result);
  }catch(Exception ex){Badge.Text="●  已停止";Status.Text=ex.Message+(session!=null?"\n缓存目录  "+session.Folder:"");}
  finally{session=null;busy=false;Pin.IsEnabled=false;Toggle.IsEnabled=true;SettingsCard.IsEnabled=true;Toggle.Content="开始实时剪辑";CaptureChanged(false);if(closing)host.Close();}
 }
}
