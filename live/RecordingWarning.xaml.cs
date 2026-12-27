using System.Windows;

namespace SpikeCut;

public partial class RecordingWarning : Window
{
    internal RecordingWarning(Window owner,int seconds)
    {
        Owner=owner;
        Resources.MergedDictionaries.Add(owner.Resources);
        InitializeComponent();
        BufferSeconds.Text=$" {seconds} 秒";
        MaxWidth=SystemParameters.WorkArea.Width-12;
        MaxHeight=SystemParameters.WorkArea.Height-12;
        // The shortcut can originate in the game while YueCi is minimized.
        if(owner.WindowState==WindowState.Minimized)
            WindowStartupLocation=WindowStartupLocation.CenterScreen;
        if(!owner.IsActive && owner.ShowActivated) Topmost=true;
    }

    void Accept(object sender,RoutedEventArgs e)=>DialogResult=true;
}
