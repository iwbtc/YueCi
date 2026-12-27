using Microsoft.Win32;
using System.Media;
using System.Windows;
namespace SpikeCut;
public partial class PreferencesWindow
{
    readonly List<Cut> selectedCuts;
    internal bool WatchRequested {get;private set;}
    void SaveAndWatch(object sender,RoutedEventArgs e)=>Commit(sender,e);
    string song="";
    CancellationTokenSource? listening;
    SoundPlayer? speaker;
    MemoryStream? wave;
    void RefreshMix(ExportPreferences p)
    {
        MixControls.Visibility=p.Remix?Visibility.Visible:Visibility.Collapsed;
        RemixIntro.Visibility=p.Remix?Visibility.Collapsed:Visibility.Visible;
        ModeHint.Text=p.Remix?(EffectFinder.HasOriginals?"移除录屏原声（含人声），按动作重放游戏原版跳跃和存档音效。配乐贯穿整条时间线。":"移除录屏原声（含人声），按动作时间重放内置音效。配乐贯穿整条时间线。"):
            p.Audio?"原录屏的声音和画面一起剪切。":"成片不包含音轨，不影响存档识别。";
        bool has=song.Length>0;
        TrackTitle.Text=has?Path.GetFileName(song):"未选择配乐  ·  仅重放音效";
        TrackTitle.ToolTip=has?song:null;
        ClearTrack.Visibility=has?Visibility.Visible:Visibility.Collapsed;
        ChooseTrack.Content=has?"更换音乐":"选择音乐";
        LoopTrack.IsEnabled=MusicGain.IsEnabled=has;
        LoopTrack.Opacity=MusicGain.Opacity=has?1:.48;
        MusicGainValue.Text=p.MusicVolume+"%";JumpGainValue.Text=p.JumpVolume+"%";SaveGainValue.Text=p.SaveVolume+"%";
        SaveWatch.IsEnabled=Audition.IsEnabled=selectedCuts.Count>0;
        if(listening==null)ListenHint.Text=ListenTip();
    }
    string ListenTip()=>selectedCuts.Count==0?"导入并勾选片段后，可预览完整成片。":"快速试听前 12 秒，或保存后看完整画面。";
    void UseRemix(object sender,RoutedEventArgs e)=>ModeBox.SelectedIndex=1;
    void MixChanged(object sender,RoutedEventArgs e)
    {
        if(!ready)return;
        StopListen();Preview();
    }
    void ChooseMusic(object sender,RoutedEventArgs e)
    {
        StopListen();
        var dialog=new OpenFileDialog{
            Title="选择本地背景音乐",
            Filter="音频文件|*.mp3;*.wav;*.flac;*.m4a;*.aac;*.ogg;*.opus;*.wma;*.mka;*.aiff|所有文件|*.*"
        };
        if(File.Exists(song))dialog.InitialDirectory=Path.GetDirectoryName(song);
        if(dialog.ShowDialog(this)!=true)return;
        song=dialog.FileName;Preview();
    }
    void ClearMusic(object sender,RoutedEventArgs e)
    {
        StopListen();song="";Preview();
    }
    void StopListen()
    {
        listening?.Cancel();listening=null;
        speaker?.Stop();speaker?.Dispose();speaker=null;wave?.Dispose();wave=null;
        Audition.Content="试听混音";ListenHint.Text=ListenTip();
    }
    async void Listen(object sender,RoutedEventArgs e)
    {
        if(listening!=null){ StopListen();return; }
        if(selectedCuts.Count==0)return;
        var p=Draft();
        using var request=new CancellationTokenSource();
        listening=request;
        Audition.Content="取消试听";ListenHint.Text="正在定位跳跃和存档…";
        try {
            var audio=await Task.Run(()=>Media.PreviewRemix(movies,selectedCuts,p,request.Token),request.Token);
            request.Token.ThrowIfCancellationRequested();
            wave=new MemoryStream(audio.Wav);speaker=new SoundPlayer(wave);
            speaker.Load();speaker.Play();
            Audition.Content="停止试听";ListenHint.Text=audio.Counts;
            await Task.Delay(TimeSpan.FromSeconds(audio.Seconds),request.Token);
            StopListen();ListenHint.Text="试听结束　·　"+audio.Counts;
        }catch(OperationCanceledException) {}
        catch(Exception ex){
            if(request.IsCancellationRequested)return;
            StopListen();ListenHint.Text=ex.Message.Length>100?"试听失败，请检查配乐和录屏文件。":ex.Message;
            ListenHint.ToolTip=ex.Message;
        }
    }
}
