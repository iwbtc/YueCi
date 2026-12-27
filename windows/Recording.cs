using System.Windows;
using System.Windows.Controls;

namespace SpikeCut;

public partial class MainWindow
{
    readonly string? liveSettingsPath;
    PanelWindow? recorder;
    bool InLive=>LiveHost.Visibility==Visibility.Visible;
    bool previousSettings;
    internal void ShowLiveCuts(){if(InLive&&recorder?.IsRecording==false)Tab(true);}

    void ToggleLive(object sender,RoutedEventArgs e)
    {
        if(Busy || recorder?.IsRecording==true)return;
        if(InLive){ReturnToEditor();return;}
        FlushCuts();previousSettings=Params.Visibility==Visibility.Visible;
        Pause();timer.Stop();DropCue.Visibility=Visibility.Collapsed;
        if(recorder==null){
            recorder=new PanelWindow(this,liveSettingsPath,preferences);
            LiveHost.Child=recorder;
            SideGrid.Children.Add(recorder.RecorderPage);
        }
        SetWorkspace(true);
        recorder.Enter(preferences);
        Motion.Reveal(LiveHost,0,11,300);
    }
    void SetWorkspace(bool live)
    {
        var editing=live?Visibility.Collapsed:Visibility.Visible;
        EditorBody.Visibility=EditorFooter.Visibility=BatchButton.Visibility=Import.Visibility=RecordIcon.Visibility=editing;
        LiveHost.Visibility=BackIcon.Visibility=live?Visibility.Visible:Visibility.Collapsed;
        ClipsTab.Visibility=editing;CaptureTab.Visibility=LiveHost.Visibility;
        ApplyCuts.ToolTip=live?"保存共用剪辑参数，返回录制设置":"重新计算会替换手动调整的片段";
        ParameterHint.Text=live||movies.Length==0?"导入和实时剪辑共用参数，修改后自动保存":
            scans.Length==0?"应用参数会重新分析成片，并替换实时切点":"应用参数会重新计算片段，替换手动调整";
        Tab(!live&&previousSettings);
        LiveLabel.Text=live?"返回剪辑台":"实时剪辑";
        LiveButton.ToolTip=LiveLabel.Text+"　Ctrl + L";
        LiveButton.Focus();
        FitTitle();LiveStateChanged();TimelineButtons();UpdateMotion();
    }
    void ReturnToEditor()
    {
        if(!InLive||recorder==null||recorder.IsRecording||!recorder.Leave())return;
        FlushCuts();
        SetWorkspace(false);
        timer.Start();
        Motion.Reveal(EditorBody,0,9,275);
        Dispatcher.InvokeAsync(()=>PositionBeacon(false),System.Windows.Threading.DispatcherPriority.Loaded);
    }
    internal void LiveStateChanged()
    {
        bool enabled=!Busy&&recorder?.IsRecording!=true;
        LiveButton.IsEnabled=PickLive.IsEnabled=PreferencesButton.IsEnabled=enabled;
        ParamsTab.IsEnabled=CaptureTab.IsEnabled=enabled;
        if(recorder==null)return;
        if(recorder.IsRecording&&InLive&&Params.IsVisible)Tab(false);
        if(!recorder.IsRecording)recorder.Arm.IsEnabled=recorder.Toggle.IsEnabled=!Busy;
    }
    internal void LivePreferences(bool mixer)=>recorder?.Configure(preferences,mixer);
    internal void UsePreferences(ExportPreferences next)
    {
        LeaveWatch(true);preferences=next;UpdateExportUI();SetUI();
    }
    void ResetPlayer()
    {
        pool.Dispose();openId++;Pause();Player.Close();video=null;source=-1;output=null;opening=false;
        Welcome.Visibility=Fallback.Visibility=Demo.Visibility=Visibility.Collapsed;
        EditControls.Visibility=Visibility.Visible;
        ParameterHint.Text="应用参数会重新计算片段，替换手动调整";
    }

    // The live MP4 already contains the chosen takes. Opening it is a deliberate edit,
    // separate from ordinary import so neither OCR nor auto-export runs a second time.
    internal async Task OpenRecording(Result recording,bool retry=false)
    {
        if(!InLive||Busy||recorder?.IsRecording==true||!CanReplace())return;
        if(!File.Exists(recording.Path)){
            recorder!.Status.Text="找不到该视频，请确认文件是否已移动。";return;
        }
        ReturnToEditor();
        await Work(async ct=>{
            bool uncut=recording.Count==0;
            string title=uncut?"未剪辑录像":"实时成片";
            StatusText(uncut?"正在打开未剪辑录像…":"正在打开实时成片和切点…");
            var m=await Task.Run(()=>Media.Probe(recording.Path,ct),ct);
            ct.ThrowIfCancellationRequested();
            var timeline=recording.Cuts.Where(c=>c.Start<m.Seconds && c.End>c.Start)
                .Select(c=>new Cut(c.Start,Math.Min(c.End,m.Seconds),c.Reason)).ToList();
            if(timeline.Count==0)timeline.Add(new(0,m.Seconds,title));
            else if(Math.Abs(timeline[^1].End-m.Seconds)<.05)timeline[^1]=timeline[^1] with{End=m.Seconds};
            ResetPlayer();
            pendingPaths=[m.File];movies=[m];scans=[];layout=-1;
            clips=timeline;ClearEdits();useRecordedSound=true;output=m.File;
            switchPicker=true;
            SourcePicker.ItemsSource=new[]{"01   "+Path.GetFileName(m.File)};
            switchPicker=false;
            BatchLabel.Text="多段合剪";FitTitle();Deaths.Text="—";
            timing=title+"　·　"+timeline.Count+" 段";
            SoundCount.Text=uncut?"未剪辑":"沿用实时切点";SoundCount.ToolTip=recording.Path;
            ParameterHint.Text=uncut?"点「应用参数」重新识别录像，会替换手动调整":"应用参数会重新分析成片，并替换实时切点";
            UpdateExportUI();ShowClips();Refresh(0);
            if(uncut&&retry){
                StatusText("正在重新识别录像，原文件会保留。");
                await ProcessFiles(movies,false,ct,recover:true);
                if(scans.Length>0 && Auto.IsChecked==true && clips.Any(c=>c.Keep))
                    await Render(prefs.Destination(movies),ct);
                return;
            }
            StatusText(uncut?"可在时间轴上手动剪辑，或打开「剪辑参数」点「应用参数」重新识别。":
                timing+"　·　已保留成片声音。可微调切点，导出时另存。");
        });
    }
}
