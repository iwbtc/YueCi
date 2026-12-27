using System.Windows;
using System.Windows.Controls;

namespace SpikeCut;

// This build hosts the shared recorder directly in the editor's visual tree.
public partial class PanelWindow : UserControl
{
    readonly MainWindow editor;
    Result? latest;
    bool entered;
    CancellationTokenSource? stream;
    internal bool IsRecording => busy||gate.Armed;
    private partial CutProfile RecordingCuts()=>editor.CurrentCuts();
    internal PanelWindow(MainWindow owner, string? settingsPath, ExportPreferences defaults)
    {
        editor=owner;
        isolated=settingsPath!=null;
        InitializeComponent();
        // Dock the recording controls in the editor's existing side panel.
        LiveGrid.Children.Remove(RecorderPage);
        InitializePanel(owner,settingsPath??SettingsFile,defaults);
        owner.StateChanged+=(_,_)=>{if(owner.WindowState==WindowState.Minimized)StopPreview();};
    }
    internal void Enter(ExportPreferences options)
    {
        shared=options;
        if(entered)Refresh();
        entered=true;
        UpdateCutSummary();
        ConnectHotkeys();
    }
    void OpenSharedSettings(object sender,RoutedEventArgs e)=>editor.ShowLiveCuts();
    internal void UpdateCutSummary()
    {
        var p=editor.CurrentCuts();var r=p.Rules;
        string sound=!r.UseAudio?"音效匹配已关":Audio.IsChecked!=true?"未录游戏声":(p.Effect?.Name??"内置存档音")+$" {r.Threshold*100:0}%";
        string layout=p.Layout switch{1=>"靠左",2=>"居中",3=>"按宽缩放",_=>"自动定位"};
        string menu=r.MenuSeconds==0?"短菜单已关":$"菜单≤{r.MenuSeconds:0.0}秒";
        SharedSummary.Text="共用剪辑参数  ·  "+sound;
        SharedDetail.Text=$"{layout} · 存档+{r.Pad:0.00}秒 · {menu} · "+(r.Tail?"保留待确认末轮":"跳过待确认末轮");
        SharedSummary.ToolTip=SharedSummary.Text;
        SharedDetail.ToolTip=SharedDetail.Text;
    }
    partial void FieldsUpdated()=>UpdateCutSummary();
    internal bool Leave()
    {
        StopPreview();
        return RequestClose();
    }
    internal void StopPreview()
    {
        var old=stream;stream=null;
        old?.Cancel();
        ReadFrame.Content="读取画面";
        Frame.Source=null;PreviewFrame.Visibility=Visibility.Collapsed;
    }
    void TargetChanged(object sender,SelectionChangedEventArgs e)
    {
        StopPreview();
        NoGame.Visibility=Targets.SelectedIndex<0?Visibility.Visible:Visibility.Collapsed;
    }
    async void PreviewGame(object sender,RoutedEventArgs e)
    {
        if(stream!=null){StopPreview();Status.Text="已停止预览。";return;}
        if(Targets.SelectedItem is not Target target||!target.Active){
            Refresh();Status.Text="请先启动或还原游戏，再选择要预览的窗口。";return;
        }
        using var active=new CancellationTokenSource();
        stream=active;ReadFrame.Content="停止预览";Status.Text="正在读取所选窗口…";
        try{
            await Task.Run(()=>GamePreview.Read(target,(image,w,h)=>Dispatcher.Invoke(()=>{
                if(stream!=active||busy)return;
                if(Frame.Source==null)Status.Text=$"预览中　·　{w} × {h}　·　开始录制时自动关闭预览";
                Frame.Source=image;PreviewFrame.Visibility=Visibility.Visible;
            }),active.Token));
        }catch(Exception ex)when(!active.IsCancellationRequested){if(stream==active)Status.Text=ex.Message;}
        catch(Exception)when(active.IsCancellationRequested){}
        finally{if(stream==active)StopPreview();}
    }
    partial void BeforePawSettings()=>StopPreview();
    partial void CaptureChanged(bool running)
    {
        StopPreview();
        CaptureTitle.Text=gate.Armed?"等待游戏":"实时剪辑";
        CaptureHint.Text=gate.Armed?"切回要录制的游戏窗口，\n自动开录，无需再次按键。":
            running?"请保持游戏窗口展开，\n停止后自动合成视频。":"全屏先点「回游戏开录」，\n切回游戏即可自动开始。";
        if(running){
            Toggle.Tag=null;
            Toggle.SetResourceReference(BackgroundProperty,"RowActive");
            Toggle.SetResourceReference(ForegroundProperty,"Remove");
        }else{
            Toggle.ClearValue(TagProperty);
            Toggle.ClearValue(BackgroundProperty);
            Toggle.ClearValue(ForegroundProperty);
        }
        SavedRow.Visibility=!running&&latest!=null?Visibility.Visible:Visibility.Collapsed;
        editor.LiveStateChanged();
    }
    partial void MovieSaved(Result result)
    {
        latest=result;
        bool uncut=result.Count==0;
        Status.Text=uncut?$"{result.SavedLabel}。{result.Note}\n点「一键重剪」重新识别已保存的录像，原文件会保留。":
            $"已保留 {result.Count} 段，共 {result.Saved:F2} 秒。{result.Note}";
        RetryCut.Visibility=uncut?Visibility.Visible:Visibility.Collapsed;
        PlayLatest.Content=uncut?result.Path==result.OriginalPath?"播放原片":"播放录像":"播放成片";
        EditResult.Content=uncut?"手动剪辑":"带切点继续编辑";
        EditResult.ToolTip=uncut?"直接打开已保存的录像。若要重新识别，在「剪辑参数」中点「应用参数」。":"使用已生成的 MP4，保留本次切点，不再自动分析或导出";
        LatestFile.Text=(uncut?"未剪辑":"最近成片")+"  ·  "+Path.GetFileName(result.Path);
        LatestFile.ToolTip=result.Path;
    }
    async void ContinueEdit(object sender,RoutedEventArgs e)
    {
        if(latest!=null&&!busy)await editor.OpenRecording(latest,sender==RetryCut);
    }
    void PlayResult(object sender,RoutedEventArgs e)
    {
        if(latest==null||busy)return;
        try{
            if(!File.Exists(latest.Path))throw new FileNotFoundException("成片已移动或被删除。");
            Process.Start(new ProcessStartInfo(latest.Path){UseShellExecute=true});
        }catch(Exception ex){Status.Text="不能打开成片。"+ex.Message;}
    }
    void Mixer(object sender,RoutedEventArgs e)=>editor.LivePreferences(true);
    internal void Configure(ExportPreferences current,bool mixer)
    {
        if(IsRecording)return;
        StopPreview();
        var start=mixer?current with{Audio=Audio.IsChecked==true,Remix=Remix.IsChecked==true,Music=music}:current;
        var dialog=new PreferencesWindow(editor,start,[],false,audioPage:mixer);
        if(dialog.ShowDialog()!=true)return;
        var p=dialog.Result;
        editor.UsePreferences(p);
        shared=p;
        if(p.CustomFolder&&(p.Folder!=current.Folder||!current.CustomFolder))output=p.Folder;
        if(mixer||p.Audio!=current.Audio||p.Remix!=current.Remix||p.Music!=current.Music){
            Audio.IsChecked=p.Audio||p.Remix;Remix.IsChecked=p.Remix;music=p.Music;
        }
        UpdateFields();SaveOptions(Current());
        Status.Text="已更新设置。实时剪辑沿用导出画质、音频码率和混音参数，按采集帧率和游戏原尺寸输出。";
    }
}
