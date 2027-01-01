using System.Windows;
using System.Windows.Media;
namespace SpikeCut;

public partial class PanelWindow:Window {
 public PanelWindow():this(SettingsFile){}
 internal PanelWindow(string preferencesPath){
  isolated=!string.Equals(preferencesPath,SettingsFile,StringComparison.OrdinalIgnoreCase);
  InitializeComponent();
  Height=Math.Min(Height,SystemParameters.WorkArea.Height-12);
  InitializePanel(this,preferencesPath);
  if(!isolated)Loaded+=(_,_)=>UpdateUi.Watch(this,()=>!busy&&!gate.Armed&&!confirming,label=>Updates.Content=label);
  SourceInitialized+=(_,_)=>ConnectHotkeys();
  Closing+=(_,e)=>e.Cancel=!RequestClose();
 }
 void UpdatesClick(object sender,RoutedEventArgs e){
  if(busy||gate.Armed||confirming){Status.Text="请在录制结束后检查更新。";return;}
  UpdateUi.Show(this);
  Updates.Content=UpdateUi.Label;
 }
 partial void CaptureChanged(bool running)=>Toggle.Background=running?Brushes.LightSalmon:(Brush)FindResource("Mint");
 partial void RestoreLegacyCuts(Options value){
  Hud.SelectedIndex=Math.Clamp(value.Layout-1,0,2);
  Tail.IsChecked=value.Tail;
 }
 private partial CutProfile RecordingCuts()=>new(new Settings(Tail:Tail.IsChecked==true),Hud.SelectedIndex+1);
}
