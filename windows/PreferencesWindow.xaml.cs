using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using static SpikeCut.ExportPreferences;
namespace SpikeCut;

public partial class PreferencesWindow : Window
{
    internal ExportPreferences Result { get; private set; }
    readonly Movie[] movies;
    bool ready;
    string customPath="";
    void UpdatesClick(object sender, RoutedEventArgs e)
    {
        UpdateUi.Show(this);
        Updates.Content=UpdateUi.Label;
    }
    string Sample => movies.Length>0 ? movies[0].File : "海边练习.mp4";
    internal PreferencesWindow(Window owner, ExportPreferences prefs, Movie[] inputs, bool videoPage,List<Cut>? selected=null,bool audioPage=false)
    {
        Owner=owner; Result=prefs; movies=inputs; selectedCuts=selected??[];
        InitializeComponent();
        Updates.Content=UpdateUi.Label;
        Width=Math.Min(Width,SystemParameters.WorkArea.Width);
        Height=Math.Min(Height,SystemParameters.WorkArea.Height);
        SizeBox.ItemsSource=Heights.Select(h=>h==0?"原尺寸":$"{h}p    ·    {h*16/9} × {h}").ToArray();
        FpsBox.ItemsSource=Rates.Select(r=>r==0?"原帧率":r+" fps").ToArray();
        QualityBox.ItemsSource=new[]{"标准  ·  文件较小","高清  ·  推荐","极清  ·  文件较大"};
        EncoderBox.ItemsSource=new[]{"自动  ·  优先显卡","CPU  ·  软件编码"};
        BitrateBox.ItemsSource=Bitrates.Select(k=>k+" kbps").ToArray();
        ModeBox.ItemsSource=new[]{"保留原声","重配音  ·  跳跃、存档与配乐","静音"};
        Fill(prefs); Page(videoPage,audioPage);
        Closed+=(_,_)=>StopListen();
        Loaded+=(_,_)=>Motion.Reveal(Body,0,10,260);
    }
    void Fill(ExportPreferences p)
    {
        ready=false;
        Custom.IsChecked=p.CustomFolder; customPath=p.Folder;
        Location.IsReadOnly=!p.CustomFolder;
        Location.Text=p.CustomFolder ? p.Folder : OriginalLocation();
        Pattern.Text=p.Pattern; Pattern.CaretIndex=Pattern.Text.Length;
        AutoOut.IsChecked=p.Automatic; ShowFile.IsChecked=p.Reveal;
        SizeBox.SelectedIndex=Array.IndexOf(Heights,p.Height); FpsBox.SelectedIndex=Array.IndexOf(Rates,p.Rate);
        QualityBox.SelectedIndex=Array.IndexOf(Qualities,p.Quality); EncoderBox.SelectedIndex=p.Cpu?1:0;
        StopListen();
        ModeBox.SelectedIndex=p.Remix?1:p.Audio?0:2;
        song=p.Music;LoopTrack.IsChecked=p.LoopMusic;
        MusicGain.Value=p.MusicVolume;JumpGain.Value=p.JumpVolume;SaveGain.Value=p.SaveVolume;
        BitrateBox.SelectedIndex=Array.IndexOf(Bitrates,p.Kbps);
        ready=true; Preview();
    }
    string OriginalLocation()=>movies.Length==0?"与第一段录屏保存在同一文件夹":Path.GetDirectoryName(Sample)!;
    ExportPreferences Draft()=>new() {
        Automatic=AutoOut.IsChecked==true, Reveal=ShowFile.IsChecked==true, CustomFolder=Custom.IsChecked==true,
        Folder=customPath.Trim().Trim('"'), Pattern=Pattern.Text.Trim(),
        Height=Heights[SizeBox.SelectedIndex],Rate=Rates[FpsBox.SelectedIndex],Quality=Qualities[QualityBox.SelectedIndex],
        Cpu=EncoderBox.SelectedIndex==1, Audio=ModeBox.SelectedIndex!=2, Remix=ModeBox.SelectedIndex==1, Music=song, LoopMusic=LoopTrack.IsChecked==true,
        MusicVolume=(int)MusicGain.Value,JumpVolume=(int)JumpGain.Value,SaveVolume=(int)SaveGain.Value, Kbps=Bitrates[BitrateBox.SelectedIndex]
    };
    void Page(bool video,bool mix=false)
    {
        StopListen(); if(mix)video=false;
        MixTab.Tag=mix?"On":null;
        MixPage.Visibility=mix?Visibility.Visible:Visibility.Collapsed;
        FileTab.Tag=video||mix?null:"On"; VideoTab.Tag=video?"On":null;
        Files.Visibility=video||mix?Visibility.Collapsed:Visibility.Visible;
        Video.Visibility=video?Visibility.Visible:Visibility.Collapsed;
        Body.ScrollToHome();
        if(IsLoaded)Motion.Reveal(mix?MixPage:video?Video:Files,video?12:-12,0,235);
    }
    void ChangePage(object sender,RoutedEventArgs e)=>Page(sender==VideoTab,sender==MixTab);
    void UpdateView(object sender,RoutedEventArgs e)
    {
        if(!ready)return;
        if(sender==Custom) {
            bool on=Custom.IsChecked==true;
            Location.IsReadOnly=!on;
            Location.Text=on?customPath:OriginalLocation();
            if(on) { Location.Focus();Location.SelectAll(); }
        }
        if(sender==Location && Custom.IsChecked==true)customPath=Location.Text;
        Preview();
    }
    void Preview()
    {
        Notice.Text=""; Notice.ToolTip=null;
        var p=Draft();
        try { Example.Text=p.FileName(Sample,movies.Length>1,DateTime.Now); }
        catch(InvalidDataException ex){ Example.Text=ex.Message; }
        RefreshMix(p);
        BitrateRow.IsEnabled=p.Audio; BitrateRow.Opacity=p.Audio?1:.5;
        Summary.Text=$"MP4   ·   H.264   ·   {p.SizeLabel}   ·   {p.RateLabel}   ·   "+
            (p.Remix?$"重配音 AAC {p.Kbps} kbps":!p.Audio || (movies.Length>0 && !movies.Any(m=>m.Audio)) ? "无声" : $"AAC {p.Kbps} kbps");
        Location.ToolTip=Location.Text;
    }
    void Insert(object sender,RoutedEventArgs e)
    {
        int pos=Pattern.SelectionStart;
        string token="{"+((Button)sender).Content+"}";
        Pattern.SelectedText=token;Pattern.Focus();
        Pattern.Select(Math.Min(pos+token.Length,Pattern.Text.Length),0);
    }
    void Browse(object sender,RoutedEventArgs e)
    {
        var dialog=new OpenFolderDialog{Title="选择默认导出文件夹",Multiselect=false};
        if(Directory.Exists(customPath))dialog.InitialDirectory=customPath;
        else if(movies.Length>0)dialog.InitialDirectory=OriginalLocation();
        if(dialog.ShowDialog(this)!=true)return;
        Custom.IsChecked=true; Location.IsReadOnly=false;
        customPath=Location.Text=dialog.FolderName; Preview();
    }
    void Reset(object sender,RoutedEventArgs e)
    {
        Fill(new()); Notice.Text="两页均已重置，保存后生效。";
    }
    void Commit(object sender,RoutedEventArgs e)
    {
        var p=Draft();
        if(p.Remix && p.MusicVolume>0 && !string.IsNullOrEmpty(p.Music) && !File.Exists(p.Music)){
            Page(false,true); Notice.Text="配乐文件不存在，请重选或移除。";return;
        }
        if(p.Remix && p.JumpVolume+p.SaveVolume==0 && (p.MusicVolume==0 || p.Music.Length==0)){
            Page(false,true); Notice.Text="请调高音量或选择配乐。";return;
        }
        try {
            p.FileName(Sample,movies.Length>1,DateTime.Now);
            p.CheckFolder();
        } catch(Exception ex) when(ex is InvalidDataException or IOException or UnauthorizedAccessException or ArgumentException) {
            Page(false); Notice.Text=ex.Message;
            if(ex is InvalidDataException) Pattern.Focus(); else Location.Focus();
            Notice.ToolTip=Notice.Text;
            return;
        }
        try { p.Save(); }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException) {
            Notice.Text="设置无法写入，请检查本机应用数据目录权限。";return;
        }
        WatchRequested=sender==SaveWatch;Result=p; DialogResult=true;
    }
}
