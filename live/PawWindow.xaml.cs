using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
namespace SpikeCut;
public partial class PawWindow:Window{
 readonly HashSet<int> selected;
 readonly HashSet<int> held=[];
 readonly Dictionary<int,double> times=[];
 readonly Dictionary<int,Button> buttons=[];
 readonly Stopwatch clock=Stopwatch.StartNew();
 readonly DispatcherTimer tick=new(){Interval=TimeSpan.FromMilliseconds(40)};
 bool testing;
 LocalSkin? local;
 LocalSkin? Active=>SkinChoice.SelectedIndex==2?local:null;
 string? lastChord;
 double customX,customY,labelX,labelY;
 bool draggingLabel;
 KeyStrip strip;
 int[] displayed=[];
 int[] example=[];
 Rect labelBounds=Rect.Empty;
 Point? grab;
 readonly Target? game;
 CancellationTokenSource? stream;
 string backgroundName="示意图";
 internal PawOptions Result=>new(true,Corner.SelectedIndex,ScaleBar.Value switch{<16=>0,>22=>2,_=>1},Pad.All.Where(k=>selected.Contains(k.Id)).Select(k=>k.Id).ToArray(),local?.FileName,Active!=null,SkinChoice.SelectedIndex!=1,customX,customY,ScaleBar.Value,Desk.SelectedIndex,LabelChoice.SelectedIndex,labelX,labelY,LabelScaleBar.Value){Skin=Active};
 readonly Brush accent,keyBase,muted,pressed,keyText;
 internal PawWindow(Window owner,PawOptions initial,Target? target){
  Owner=owner;Resources.MergedDictionaries.Add(owner.Resources);InitializeComponent();
  accent=(Brush)FindResource("Accent");keyBase=(Brush)FindResource("ButtonDark");
  muted=(Brush)FindResource("Dim");pressed=(Brush)FindResource("TrackGold");keyText=(Brush)FindResource("PrimaryText");
  game=target;
  Height=Math.Min(Height,SystemParameters.WorkArea.Height-14);Width=Math.Min(Width,SystemParameters.WorkArea.Width-12);
  selected=initial.Selected.ToHashSet();
  customX=Math.Clamp(initial.X,0,1);customY=Math.Clamp(initial.Y,0,1);
  labelX=Math.Clamp(initial.LabelX,0,1);labelY=Math.Clamp(initial.LabelY,0,1);
  LabelChoice.SelectedIndex=Math.Clamp(initial.LabelMode,0,KeyStrip.Hidden);
  LabelScaleBar.Value=initial.LabelScale;
  Corner.SelectedIndex=Math.Clamp(initial.Corner,0,4);ScaleBar.Value=initial.Scale;Desk.SelectedIndex=Math.Clamp(initial.Desk,0,2);
  StackPanel row=new();
  foreach(var key in Pad.All){
   if(key.Id is 27 or 192 or 9 or 20 or 160 or 162 or 45 or 96){
    row=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Center};Rows.Children.Add(row);
   }
   var button=new Button{Content=key.Text,Tag=key.Id,Width=key.Id==32?166:key.Id is 27 or 8 or 9 or 13 or 20 or 160 or 161?78:key.Id>=96&&key.Id<=111?42:key.Text.Length>2?62:46,
    Height=35,Margin=new Thickness(2.5),Padding=new Thickness(0),FontSize=key.Id is >=37 and <=40?18:14,FontWeight=FontWeights.SemiBold,Focusable=false};
   if(Pad.Actions.TryGetValue(key.Id,out var action))button.ToolTip=$"游戏默认  ·  {key.Text}  {action}";
   button.Click+=(_,_)=>{if(!selected.Remove(key.Id))selected.Add(key.Id);UpdateKeys();};
   buttons[key.Id]=button;row.Children.Add(button);
  }
  SkinChoice.SelectedIndex=initial.White?0:1;
  SkinChoice.SelectionChanged+=(_,_)=>{EndTest();lastChord=null;Draw();Place();};
  if(initial.SkinFile!=null){
   try{SetLocal(initial.Skin??new LocalSkin(initial.SkinFile),initial.UseLocal);}
   catch{Hint.Text="找不到本地皮肤，可重新导入。";}
  }
  Corner.SelectionChanged+=(_,_)=>Place();
  LabelChoice.SelectionChanged+=(_,_)=>Place(false);
  ScaleBar.ValueChanged+=(_,_)=>Place(false);
  LabelScaleBar.ValueChanged+=(_,_)=>Place(false);
  Desk.SelectionChanged+=(_,_)=>{lastChord=null;Draw();Place();};
  UpdateKeys();Draw();Place(false);tick.Tick+=(_,_)=>Draw();tick.Start();
  Closed+=(_,_)=>{tick.Stop();StopStream();};
  StateChanged+=(_,_)=>{
   if(WindowState==WindowState.Minimized){tick.Stop();StopStream();}
   else tick.Start();
  };
  Deactivated+=(_,_)=>EndTest();
  PreviewKeyDown+=(_,e)=>OnPad(e,true);PreviewKeyUp+=(_,e)=>OnPad(e,false);
 }
 void Place(bool animate=true){
  var box=PawMovie.Layout((int)Scene.Width,(int)Scene.Height,Corner.SelectedIndex,ScaleBar.Value,Active!=null,customX,customY,Desk.SelectedIndex);
  void Move(DependencyProperty prop,double target){
   double from=(double)Placed.GetValue(prop);
   Placed.BeginAnimation(prop,null);Placed.SetValue(prop,target);
   if(animate&&IsLoaded&&grab==null&&SystemParameters.ClientAreaAnimation&&double.IsFinite(from)&&from!=target)
    Placed.BeginAnimation(prop,new DoubleAnimation(from,target,TimeSpan.FromMilliseconds(190)){
     EasingFunction=new CubicEase{EasingMode=EasingMode.EaseOut},FillBehavior=FillBehavior.Stop});
  }
  Move(Canvas.LeftProperty,box.X);Move(Canvas.TopProperty,box.Y);
  Move(WidthProperty,box.W);Move(HeightProperty,box.H);
  var next=KeyStrip.Arrange((int)Scene.Width,(int)Scene.Height,box.X*2+box.W<Scene.Width,LabelChoice.SelectedIndex,labelX,labelY,LabelScaleBar.Value);
  if(next!=strip){strip=next;ShowLabels(displayed,true);}
  LabelControls.IsEnabled=next.H!=0;
  LabelControls.Opacity=next.H!=0?1:.45;
  LabelSizeText.Text=next.H==0?"已隐藏":$"{LabelScaleBar.Value:0}%   ·   高 {next.H} px";
  FrameHint.Text=$"{backgroundName}  {Scene.Width:0} × {Scene.Height:0}   ·   点击切角，拖动定位，滚轮缩放";
  SizeLabel.Text=$"{ScaleBar.Value:0.#}%   ·   {box.W} × {box.H} px";
 }
 void ShowLabels(int[] keys,bool force=false){
  if(!force&&displayed.AsSpan().SequenceEqual(keys))return;
  displayed=keys;
  if(strip.W==0||keys.Length==0){
   Labels.Source=null;labelBounds=Rect.Empty;return;
  }
  labelBounds=strip.Bounds(keys);
  Labels.Width=strip.W;Labels.Height=strip.H;
  Canvas.SetLeft(Labels,strip.X);Canvas.SetTop(Labels,strip.Y);
  Labels.Source=strip.Draw(keys);
 }
 void Smaller(object sender,RoutedEventArgs e)=>ScaleBar.Value-=.5;
 void Bigger(object sender,RoutedEventArgs e)=>ScaleBar.Value+=.5;
 void SmallerLabels(object sender,RoutedEventArgs e)=>LabelScaleBar.Value-=5;
 void BiggerLabels(object sender,RoutedEventArgs e)=>LabelScaleBar.Value+=5;
 void ResetLabelScale(object sender,RoutedEventArgs e)=>LabelScaleBar.Value=100;
 void SceneWheel(object sender,MouseWheelEventArgs e){
  if(labelBounds.Contains(e.GetPosition(Scene))||draggingLabel)LabelScaleBar.Value+=Math.Sign(e.Delta)*5;
  else ScaleBar.Value+=Math.Sign(e.Delta)*.5;
  e.Handled=true;
 }
 void SceneDown(object sender,MouseButtonEventArgs e){
  Point p=e.GetPosition(Scene);
  var bounds=new Rect(Canvas.GetLeft(Placed),Canvas.GetTop(Placed),Placed.Width,Placed.Height);
  draggingLabel=labelBounds.Contains(p);
  if(draggingLabel)bounds=labelBounds;
  if(bounds.Contains(p)){
   grab=new Point((p.X-bounds.X)/bounds.Width,(p.Y-bounds.Y)/bounds.Height);
   if(!Scene.CaptureMouse())grab=null;
  }else Corner.SelectedIndex=(p.X<Scene.Width/2?1:0)+(p.Y<Scene.Height/2?2:0);
  e.Handled=true;
 }
 void SceneMove(object sender,MouseEventArgs e){
  if(grab is not Point offset||e.LeftButton!=MouseButtonState.Pressed)return;
  Point p=e.GetPosition(Scene);
  if(draggingLabel){
   if(labelBounds.IsEmpty)return;
   double w=labelBounds.Width,h=labelBounds.Height;
   labelX=Math.Clamp((p.X-offset.X*w)/Math.Max(1,Scene.Width-w),0,1);
   labelY=Math.Clamp((p.Y-offset.Y*h)/Math.Max(1,Scene.Height-h),0,1);
   if(LabelChoice.SelectedIndex==KeyStrip.Custom)Place(false);else LabelChoice.SelectedIndex=KeyStrip.Custom;
   return;
  }
  var box=PawMovie.Layout((int)Scene.Width,(int)Scene.Height,4,ScaleBar.Value,Active!=null,customX,customY,Desk.SelectedIndex);
  customX=Math.Clamp((p.X-offset.X*box.W)/Math.Max(1,Scene.Width-box.W),0,1);
  customY=Math.Clamp((p.Y-offset.Y*box.H)/Math.Max(1,Scene.Height-box.H),0,1);
  if(Corner.SelectedIndex==4)Place(false);else Corner.SelectedIndex=4;
 }
 void SceneUp(object sender,MouseButtonEventArgs e){if(Scene.IsMouseCaptured)Scene.ReleaseMouseCapture();}
 void SceneLost(object sender,MouseEventArgs e){grab=null;draggingLabel=false;}
 void ShowStatus(string text){
  GameStatus.Text=text;GameStatus.Visibility=text.Length==0?Visibility.Collapsed:Visibility.Visible;
 }
 void StopStream(){
  var prev=stream;stream=null;prev?.Cancel();
  ReadGame.Content="读取游戏";ShowStatus("");
  if(backgroundName=="实时"){backgroundName="定格";Place(false);}
 }
 void BackgroundFrame(BitmapSource image,int w,int h,string label){
  Still.Source=image;
  if(label==backgroundName&&w==Scene.Width&&h==Scene.Height)return;
  backgroundName=label;
  Still.Width=Scene.Width=w;Still.Height=Scene.Height=h;
  Landscape.Visibility=Visibility.Collapsed;ResetScene.Visibility=Visibility.Visible;Place(false);
 }
 async void ToggleGame(object sender,RoutedEventArgs e){
  if(stream!=null){StopStream();return;}
  var selectedGame=game??Target.Find().FirstOrDefault();
  if(selectedGame==null){ShowStatus("请先启动游戏，再读取画面。");return;}
  if(!selectedGame.Active){ShowStatus($"请还原游戏窗口 {selectedGame.Pid}，或在主界面刷新并选择可采集的窗口。");return;}
  using var source=new CancellationTokenSource();stream=source;
  ReadGame.Content="取消读取";ShowStatus($"正在连接游戏窗口 {selectedGame.Pid}…");
  string message="";
  try{
   await Task.Run(()=>GamePreview.Read(selectedGame,(bitmap,w,h)=>{
    Dispatcher.Invoke(()=>{
     if(stream!=source)return;
     if(backgroundName!="实时"){ReadGame.Content="定格画面";ShowStatus("");}
     BackgroundFrame(bitmap,w,h,"实时");
    });
   },source.Token));
  }catch(Exception ex){message=ex.Message;}
  finally{if(stream==source){StopStream();ShowStatus(message);}}
 }
 void DefaultFrame(object sender,RoutedEventArgs e){
  StopStream();backgroundName="示意图";
  Still.Source=null;Scene.Width=1280;Scene.Height=800;
  Landscape.Visibility=Visibility.Visible;ResetScene.Visibility=Visibility.Collapsed;Place(false);
 }
 void UseFrame(object sender,RoutedEventArgs e){
  StopStream();EndTest();
  var dialog=new Microsoft.Win32.OpenFileDialog{Title="选择游戏截图作为位置参考",Filter="游戏截图|*.png;*.jpg;*.jpeg;*.bmp"};
  if(dialog.ShowDialog(this)!=true)return;
  try{
   using var file=File.OpenRead(dialog.FileName);
   var src=BitmapFrame.Create(file,BitmapCreateOptions.DelayCreation,BitmapCacheOption.None);
   int w=src.PixelWidth,h=src.PixelHeight;
   if(w<128||h<128||w>16384||h>16384||w>5*h||h>5*w)throw new InvalidDataException("请选择正常比例的游戏截图。");
   file.Position=0;
   var image=new BitmapImage();image.BeginInit();image.CacheOption=BitmapCacheOption.OnLoad;
   image.StreamSource=file;image.DecodePixelWidth=Math.Min(w,1200);image.EndInit();image.Freeze();
   BackgroundFrame(image,w,h,"截图");
  }catch(Exception ex){MessageBox.Show(this,"无法读取截图。"+ex.Message,"成片预览",MessageBoxButton.OK,MessageBoxImage.Information);}
 }
 void SetLocal(LocalSkin skin,bool activate){
  local=skin;LocalItem.IsEnabled=true;LocalItem.Content=$"本地 · {skin.Count} 键";
  SkinChoice.ToolTip=skin.FileName;
  if(activate)SkinChoice.SelectedIndex=2;
  lastChord=null;
  if(activate)Hint.Text=$"已加载 {skin.Count} 个猫爪动作键位，搭配越刺键盘。";
 }
 void ImportSkin(object sender,RoutedEventArgs e){
  EndTest();
  var dialog=new Microsoft.Win32.OpenFileDialog{Title="选择 PNG 键盘皮肤目录中的 config.json",Filter="键盘皮肤|config.json|JSON 文件|*.json"};
  if(dialog.ShowDialog(this)!=true)return;
  try{SetLocal(new LocalSkin(dialog.FileName),true);Draw();}
  catch(Exception ex){MessageBox.Show(this,"无法载入此皮肤。请选择带有 img/keyboard 目录的 612 × 354 PNG 皮肤。\n"+ex.Message,"导入皮肤",MessageBoxButton.OK,MessageBoxImage.Information);}
 }
 void OnPad(KeyEventArgs e,bool pressed){
  if(!testing)return;
  Key k=e.Key==Key.System?e.SystemKey:e.Key==Key.ImeProcessed?e.ImeProcessedKey:e.Key;
  if(k==Key.F4&&Keyboard.Modifiers.HasFlag(ModifierKeys.Alt))return;
  int id=KeyInterop.VirtualKeyFromKey(k);
  if(!buttons.ContainsKey(id))return;
  e.Handled=true;
  if(pressed&&!e.IsRepeat){
   if(selected.Contains(id)){held.Add(id);times[id]=clock.Elapsed.TotalSeconds;Hint.Text="试按中  ·  "+string.Join("  +  ",held.Select(x=>Pad.ById[x].Text));}
   else Hint.Text=$"{Pad.ById[id].Text} 没有选中，点击下方键帽即可加入。";
  }
  if(!pressed)held.Remove(id);
  UpdateKeys();Draw();
 }
 void UpdateKeys(){
  held.IntersectWith(selected);
  foreach(int id in times.Keys.Where(id=>!selected.Contains(id)).ToArray())times.Remove(id);
  example=new int[]{'D','J'}.Concat(selected).Where(selected.Contains).Distinct().Take(2).ToArray();
  foreach(var pair in buttons){
   bool marked=selected.Contains(pair.Key);var b=pair.Value;
   b.Background=held.Contains(pair.Key)?pressed:marked?accent:keyBase;
   b.Foreground=marked?keyText:muted;
  }
  Count.Text=$"已选 {selected.Count} / {buttons.Count} 键";ApplyButton.IsEnabled=selected.Count>0;
 }
 void Draw(){
  double now=clock.Elapsed.TotalSeconds;
  var pose=PawTrack.State(held.ToArray(),now,times);
  ShowLabels(testing?pose.Lit:example);
  var key=Active!=null?string.Join(',',pose.Lit):$"{pose.Left}/{pose.Right}/{pose.Blink}/{pose.Sway}";
  if(key==lastChord)return;
  Sample.Source=Active?.Draw(pose,420,247,Desk.SelectedIndex)??PawArt.Draw(pose,420,248,SkinChoice.SelectedIndex==0,Desk.SelectedIndex);
  lastChord=key;
 }
 void TryKeys(object sender,RoutedEventArgs e){
  if(testing){EndTest();return;}
  testing=true;Try.Content="结束试按";Hint.Text="试按中  ·  可直接按 Tab、Esc、[、]、-、= 等键。";
 }
 void EndTest(){
  testing=false;Try.Content="试按键盘";Hint.Text="点击试按，看看双爪和组合键的效果。";
  times.Clear();held.Clear();UpdateKeys();
 }
 void GameDefault(object sender,RoutedEventArgs e){selected.Clear();selected.UnionWith(Pad.Game);UpdateKeys();}
 void Common(object sender,RoutedEventArgs e){selected.Clear();selected.UnionWith(Pad.Common);UpdateKeys();}
 void Every(object sender,RoutedEventArgs e){selected.UnionWith(buttons.Keys);UpdateKeys();}
 void Clear(object sender,RoutedEventArgs e){selected.Clear();times.Clear();UpdateKeys();}
 void Apply(object sender,RoutedEventArgs e){if(selected.Count!=0)DialogResult=true;}
 void Cancel(object sender,RoutedEventArgs e){DialogResult=false;}
}
