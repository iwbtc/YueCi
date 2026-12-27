using System.Windows;

namespace SpikeCut;

public partial class RecordingWarning : Window
{
    internal RecordingWarning(Window owner,int seconds,bool arm=false)
    {
        Owner=owner;
        Resources.MergedDictionaries.Add(owner.Resources);
        InitializeComponent();
        if(seconds==0){
            Heading.Text="将保留完整录屏";
            Risk.Text="录制越久，缓存越大。停录合并原片和导出成片时，还需要额外空间。";
            During.Text="　保留全部视频块。";
            Expiration.Text="空间不足时会提前停录。";
            After.Text="　先保存原片 MKV，再合成剪辑视频。原片不加按键猫或配乐，开启「只录游戏声」才有原声。";
            Advice.Text="需要重新剪辑时，可从输出目录导入原片。";
            Hint.Text="越刺不会自动删除原片，请定期检查磁盘空间。";
            AcceptStart.Content="保留原片，开始录制";
        }else BufferSeconds.Text=$" {seconds} 秒";
        if(arm){
            Hint.Text="确认后，2 分钟内切回前台的游戏将自动开录。多个游戏窗口时，以切回的那个为准。等待时可点「取消待录」。";
            AcceptStart.Content=seconds==0?"保留原片，回游戏开录":"了解风险，回游戏开录";
        }
        MaxWidth=SystemParameters.WorkArea.Width-12;
        MaxHeight=SystemParameters.WorkArea.Height-12;
        // The shortcut can originate in the game while YueCi is minimized.
        if(owner.WindowState==WindowState.Minimized)
            WindowStartupLocation=WindowStartupLocation.CenterScreen;
        if(!owner.IsActive && owner.ShowActivated) Topmost=true;
    }

    void Accept(object sender,RoutedEventArgs e)=>DialogResult=true;
}
