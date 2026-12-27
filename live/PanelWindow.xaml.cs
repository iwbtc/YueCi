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
  SourceInitialized+=(_,_)=>ConnectHotkeys();
  Closing+=(_,e)=>e.Cancel=!RequestClose();
 }
 partial void CaptureChanged(bool running)=>Toggle.Background=running?Brushes.LightSalmon:(Brush)FindResource("Mint");
 partial void RestoreLegacyCuts(Options value){
  Hud.SelectedIndex=Math.Clamp(value.Layout-1,0,2);
  Tail.IsChecked=value.Tail;
 }
 private partial CutProfile RecordingCuts()=>new(new Settings(Tail:Tail.IsChecked==true),Hud.SelectedIndex+1);
}
