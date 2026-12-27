using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Input;
using System.Windows.Threading;
using System.Windows.Media.Animation;
using Microsoft.Win32;
using Rectangle = System.Windows.Shapes.Rectangle;
namespace SpikeCut;
public partial class MainWindow : Window
{
    readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(28) };
    CancellationTokenSource? job;
    Movie? video;
    Movie[] movies = [];
    Scan[] scans = [];
    int source = -1;
    string[] pendingPaths = [];
    bool opening, switchPicker;
    int openId;
    double pendingTime;
    int layout = -1;
    bool lastFast, lastCache, matchedAudio;
    string timing = "";
    SaveSample? effect, appliedEffect;
    string? output;
    ExportPreferences preferences=ExportPreferences.Load();
    bool useRecordedSound;
    // A finished recording may already contain the player's music and effects.
    ExportPreferences prefs=>useRecordedSound?preferences with {Audio=true,Remix=false}:preferences;
    List<Cut> clips = [];
    bool updating, playing, sequence, dirty;
    int preview = -1;
    Brush Accent => (Brush)FindResource("Accent");
    static Brush Ready => Palette.Get("Ready");
    void MinimizeWindow(object s, RoutedEventArgs e) => SystemCommands.MinimizeWindow(this);
    void MaximizeWindow(object s, RoutedEventArgs e)
    {
        if (WindowState == WindowState.Maximized) SystemCommands.RestoreWindow(this);
        else SystemCommands.MaximizeWindow(this);
    }
    void CloseWindow(object s, RoutedEventArgs e) => Close();
    public MainWindow():this(null){}
    internal MainWindow(string? liveSettingsPath)
    {
        this.liveSettingsPath=liveSettingsPath;
        Palette.Apply(Palette.Read());
        Motion.Install();
        InitializeComponent(); InitializeCuts(); OpenChapter(0); Labels(); Tab(true); Restyle(); UpdateExportUI();
        Shell.SizeChanged += (_,_) => {FitTitle(); if(Transition.IsVisible)EndTransition();};
        Loaded += (_,_) => {
            FitTitle(); UpdateMotion();
            Opening();
            Palette.WarmImages();
        };
        Activated += (_,_) => UpdateMotion();
        Deactivated += (_,_) => { Air.Run(false); SummerMotion(false); };
        Welcome.IsVisibleChanged += (_,_) => UpdateMotion();
        Seam.SizeChanged += (_,_) => PositionBeacon(false);
        ParamScroll.ScrollChanged += (_,_) => PositionBeacon(false);
        Height = Math.Min(Height, SystemParameters.WorkArea.Height);
        Width = Math.Min(Width, SystemParameters.WorkArea.Width);
        StateChanged += (_, _) =>
        {
            bool max = WindowState == WindowState.Maximized;
            Shell.Margin = max ? SystemParameters.WindowResizeBorderThickness : new Thickness(0);
            Maximize.Content = max ? "\uE923" : "\uE922";
            Maximize.ToolTip = max ? "还原" : "最大化";
        };
        timer.Tick += Tick; timer.Start();
        Closing += (_, e) => {
            if(loadingSample){e.Cancel=true;closing=true;return;}
            FlushCuts();
            if(InLive && recorder?.Leave()==false){e.Cancel=true;return;}
            if(job!=null){e.Cancel=true;job.Cancel();closing=true;}
            else{timer.Stop();LeaveWatch(false);Player.Close();pool.Dispose();}
        };
    }
    void Opening()
    {
        if (!Motion.Enabled || !Welcome.IsVisible || Busy) return;
        Motion.Reveal(Poem,-30,5,730,75);
        Motion.Reveal(Demo.Child,0,12,580,110);
        Motion.Reveal(Chapter0,30,0,540,75);
        Motion.Reveal(Sheet0,26,0,540,115);
        Motion.Reveal(Chapter1,28,0,540,180);
        Motion.Reveal(Chapter2,28,0,540,255);
        PositionBeacon(true,0);
        Motion.Glint(Pick);
    }
    void UpdateMotion()
    {
        if(!IsLoaded) return;
        MotionButton.ToolTip=Motion.Enabled?"关闭界面动效":"开启界面动效";
        MotionMark.Stroke=Motion.Enabled?Accent:Brushes.LightSlateGray;
        MotionText.Text=Motion.Enabled?"动效":"静止";
        Air.Run(!Palette.Paper && Motion.Enabled && IsActive && Welcome.IsVisible && !Busy);
        SummerMotion(Palette.Summer && Motion.Enabled && IsActive && !Busy);
    }
    bool twinkling;
    void SummerMotion(bool enabled)
    {
        if(!enabled)CharmTilt.BeginAnimation(RotateTransform.AngleProperty,null);
        bool shine=enabled && Welcome.IsVisible;
        if(shine==twinkling)return;
        twinkling=shine;
        Starlight.BeginAnimation(OpacityProperty,shine?new DoubleAnimation(.13,1,TimeSpan.FromMilliseconds(1430)){
            EasingFunction=new SineEase{EasingMode=EasingMode.EaseInOut},AutoReverse=true,RepeatBehavior=RepeatBehavior.Forever
        }:null);
    }
    void TiltCharm(double direction)
    {
        var tilt=new DoubleAnimationUsingKeyFrames{FillBehavior=FillBehavior.Stop};
        tilt.KeyFrames.Add(new LinearDoubleKeyFrame(CharmTilt.Angle,TimeSpan.Zero));
        foreach(var (ms,angle) in new[]{(135,12d),(313,-7d),(485,3d),(660,0d)})
            tilt.KeyFrames.Add(new EasingDoubleKeyFrame(angle*direction,TimeSpan.FromMilliseconds(ms),new SineEase{EasingMode=EasingMode.EaseInOut}));
        CharmTilt.BeginAnimation(RotateTransform.AngleProperty,tilt);
    }
    void ChangeMotion(object s,RoutedEventArgs e)
    {
        Motion.Enabled=!Motion.Enabled;
        UpdateMotion();
        if(Motion.Enabled) { Motion.Glint(Pick); PositionBeacon(true); }
    }
    int chapterIndex;
    double lastPosition=-1;
    void PositionBeacon(bool animate, double? start=null)
    {
        if(!IsLoaded || !Seam.IsVisible || Seam.ActualHeight<80 || !IsVisible)return;
        FrameworkElement target=chapterIndex==0 ? Chapter0 : chapterIndex==1 ? Chapter1 : Chapter2;
        if(!Params.IsVisible) target=ClipsTab;
        if(Shortcuts.IsVisible) target=Shortcuts;
        var y=target.TranslatePoint(new Point(0,target.ActualHeight/2),Seam).Y;
        if(target is Button && target.RenderTransform is TranslateTransform offset)y-=offset.Y;
        double pos=Math.Clamp(y-26,0,Seam.ActualHeight-52);
        if(!animate && Beacon.HasAnimatedProperties && Beacon.GetAnimationBaseValue(Canvas.TopProperty) is double dest && Math.Abs(Canvas.GetTop(Beacon)-dest)>.25)return;
        if(Math.Abs(pos-lastPosition)<.2 && !animate)return;
        var prev=start ?? Canvas.GetTop(Beacon);
        lastPosition=pos;
        Canvas.SetTop(Beacon,pos);
        if(animate && Motion.Enabled)
        {
            if(!double.IsFinite(prev))prev=0;
            if(Palette.Summer)TiltCharm(prev>pos?-1:1);
            var journey=Motion.Ease(prev,pos,480);
            journey.Completed+=(_,_)=>Dispatcher.InvokeAsync(()=>PositionBeacon(false),DispatcherPriority.Loaded);
            Beacon.BeginAnimation(Canvas.TopProperty,journey);
        }
    }
    bool exampleCut;
    void SwitchExample(object sender, RoutedEventArgs e)
    {
        bool cut=sender == Example1 || (sender == StoryboardStrip && !exampleCut);
        if (cut == exampleCut) return;
        exampleCut = cut;
        StyleExample(); LayoutExample(Motion.Enabled);
    }
    void ArrangeExample(object sender, SizeChangedEventArgs e) => LayoutExample(false);
    void LayoutExample(bool animate)
    {
        Border[] frames = [Frame0,Frame1,Frame2,Frame3,Frame4];
        double w = StoryboardStrip.ActualWidth;
        if (w<100) return;
        double skip = exampleCut ? 0 : w*.126;
        double keep = (w-2*skip-(exampleCut ? 12 : 24))/3;
        double x=0;
        foreach(var b in frames)
        {
            bool bad=b==Frame1 || b==Frame3;
            double width=bad ? skip : keep;
            void Slide(DependencyProperty p, double from, double to)
            {
                b.BeginAnimation(p,null);
                b.SetValue(p,to);
                if(animate && double.IsFinite(from))
                    b.BeginAnimation(p,new DoubleAnimation(from,to,TimeSpan.FromMilliseconds(320))
                    { EasingFunction=new CubicEase{EasingMode=EasingMode.EaseInOut},FillBehavior=FillBehavior.Stop });
            }
            Slide(WidthProperty,b.ActualWidth,width);
            Slide(OpacityProperty,b.Opacity,width==0 ? 0 : 1);
            if (b.RenderTransform is not TranslateTransform offset)
            {
                offset=new TranslateTransform();
                b.RenderTransform=offset;
            }
            double prev=offset.X;
            offset.BeginAnimation(TranslateTransform.XProperty,null);
            offset.X=x;
            if(animate) offset.BeginAnimation(TranslateTransform.XProperty,new DoubleAnimation(prev,x,TimeSpan.FromMilliseconds(320))
               {EasingFunction=new CubicEase{EasingMode=EasingMode.EaseInOut},FillBehavior=FillBehavior.Stop});
            if(width>0)x+=width+6;
        }
    }
    void InspectTime(object sender, MouseEventArgs e)
    {
        if (video==null || Track.ActualWidth<=0) return;
        double x=Math.Clamp(e.GetPosition(Track).X,0,Track.ActualWidth);
        double at=video.Seconds*x/Track.ActualWidth;
        int index=clips.FindIndex(c=>c.Source==source && c.Start<=at && at<c.End);
        HoverStamp.Text = Cut.Stamp(at)+(index<0?"":$"  ·  片段 {index+1}  "+(clips[index].Keep?"保留":"跳过"));
        TimeHint.Visibility=Visibility.Visible;
        TimeHint.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));
        double w=TimeHint.DesiredSize.Width;
        Canvas.SetLeft(TimeHint,Math.Clamp(x+7-w/2,0,Math.Max(0,Track.ActualWidth+14-w)));
    }
    void HideTime(object s,MouseEventArgs e) => TimeHint.Visibility=Visibility.Collapsed;
    bool closing;
    void FrameArt(object sender, SizeChangedEventArgs e) => FitCover();
    bool Busy => job != null || loadingSample;
    Settings Options => new(Score.Value / 100, Math.Round(Radius.Value,2), Math.Round(Pad.Value,2), Math.Round(Minimum.Value,2), Tail.IsChecked == true, Audio.IsChecked == true, Coords.IsChecked == true);
    void SliderChange(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if(!IsInitialized)return;
        CutsChanged();
        if(sender is Slider s && s.IsVisible && Motion.Enabled)
        {
            TextBlock value=s==Score ? ScoreVal : s==Radius ? RadVal : s==Pad ? PadVal : MinVal;
            value.RenderTransformOrigin=new Point(.5,.5);
            var scale=new ScaleTransform();value.RenderTransform=scale;
            scale.BeginAnimation(ScaleTransform.ScaleXProperty,Motion.Ease(1.15,1,220));
            scale.BeginAnimation(ScaleTransform.ScaleYProperty,Motion.Ease(1.15,1,220));
        }
    }
    void Labels()
    {
        Summary0.Text = (Audio.IsChecked == true, Coords.IsChecked == true) switch
        {
            (true,true) => "音效 + 坐标",
            (false,true) => "仅用复活坐标",
            (true,false) => "仅用存档音效",
            _ => "已关闭辅助识别"
        };
        Summary1.Text = $"存档后 +{Pad.Value:0.00} 秒";
        Summary2.Text = (Fast.IsChecked==true ? "快速" : "精确") + " · " + (Cache.IsChecked==true?"复用缓存":"重新扫描");
        SoundTools.IsEnabled = Audio.IsChecked == true;
        SoundTools.Opacity = SoundTools.IsEnabled ? 1 : .43;
        int layoutIndex = LayoutMode.SelectedIndex;
        ScanFrame.Margin = layoutIndex switch { 1=>new Thickness(3,0,3,0), 2=>new Thickness(9,0,9,0), 3=>new Thickness(0,4,0,4), _=>new Thickness(3) };
        LayoutTip.Text = layoutIndex switch {
            1 => "按录屏高度换算，适合游戏画面靠左且占满高度。",
            2 => "画面居中，左右留有黑边时选择此项。",
            3 => "按录屏宽度换算，适合游戏画面占满宽度。",
            _ => "自动寻找左上角的死亡次数、时钟和坐标。"
        };
        ScoreVal.Text = $"{Score.Value:0}%"; RadVal.Text = $"{Radius.Value:0.00}";
        PadVal.Text = $"{Pad.Value:0.00} 秒"; MinVal.Text = $"{Minimum.Value:0.00} 秒";
    }
    void RefreshSettings(object sender, RoutedEventArgs e) => Labels();
    void LayoutChanged(object sender, SelectionChangedEventArgs e) { if (IsInitialized) CutsChanged(); }
    void PlaceFlag(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        Canvas.SetLeft(FlagPin,280*e.NewValue);
        Canvas.SetLeft(FlagBase,280*e.NewValue);
    }
    void FitSettings(object sender, SizeChangedEventArgs e)
    {
        bool compact=e.NewSize.Height < 590;
        if(compact != (Shortcuts.Visibility==Visibility.Visible))
            Dispatcher.InvokeAsync(ParamScroll.ScrollToTop, DispatcherPriority.Loaded);
        Shortcuts.Visibility=compact ? Visibility.Visible : Visibility.Collapsed;
        Chapter0.Visibility=Chapter1.Visibility=Chapter2.Visibility=compact ? Visibility.Collapsed : Visibility.Visible;
        ParameterHint.Visibility=e.NewSize.Height<420 ? Visibility.Collapsed : Visibility.Visible;
    }
    void ChooseChapter(object sender, RoutedEventArgs e)
        => OpenChapter(sender == Chapter0 || sender == Short0 ? 0 : sender == Chapter1 || sender == Short1 ? 1 : 2);
    int foldRevision;
    void OpenChapter(int index)
    {
        Button[] buttons = [Chapter0,Chapter1,Chapter2];
        double from=Canvas.GetTop(Beacon);
        chapterIndex=index;
        bool changing=Params.IsVisible && buttons[index].Tag as string != "On";
        var heights=buttons.Select(b=>b.ActualHeight).ToArray();
        Button[] shortcuts = [Short0,Short1,Short2];
        Border[] sheets = [Sheet0,Sheet1,Sheet2];
        double[] old=sheets.Select(b=>b.IsVisible?b.ActualHeight:0).ToArray();
        int revision=++foldRevision;
        for(int i=0; i<buttons.Length; i++)
        {
            buttons[i].BeginAnimation(HeightProperty,null);
            sheets[i].BeginAnimation(HeightProperty,null);
            sheets[i].IsHitTestVisible=i==index;
            bool active=i==index;
            shortcuts[i].BorderBrush=active ? Accent : (Brush)FindResource("Line");
            shortcuts[i].Opacity=active ? 1 : .75;
            buttons[i].Tag = active ? "On" : null;
            buttons[i].Height = active ? 82 : 69;
            sheets[i].Visibility = active ? Visibility.Visible : Visibility.Collapsed;
        }
        if (!Params.IsVisible) return;
        var sheet=sheets[index];
        ParamScroll.UpdateLayout();
        PositionBeacon(changing,from);
        var button=buttons[index];
        double goal=sheet.ActualHeight;
        if(Shortcuts.IsVisible)
        {
            ParamScroll.ScrollToTop();
            if(Motion.Enabled && changing) Motion.Unroll(sheet);
            return;
        }
        var top=button.TranslatePoint(new Point(),ParamScroll).Y;
        var extent=button.ActualHeight+goal;
        double offset=ParamScroll.VerticalOffset;
        if(top<0 || extent>ParamScroll.ViewportHeight) offset+=top;
        else if(top+extent>ParamScroll.ViewportHeight) offset+=top+extent-ParamScroll.ViewportHeight;
        ParamScroll.ScrollToVerticalOffset(offset);
        if(!Motion.Enabled || !changing)return;
        // Match the closing and opening curves so the next heading rides the paper edge.
        for(int i=0;i<sheets.Length;i++)
        {
            var b=sheets[i];
            buttons[i].BeginAnimation(HeightProperty,Motion.Ease(heights[i],buttons[i].Height,395));
            if(i!=index && old[i]<=0)continue;
            b.Visibility=Visibility.Visible;
            bool close=i!=index;
            var fold=Motion.Ease(old[i],close?0:goal,395);
            fold.Completed+=(_,_)=>{
                if(revision!=foldRevision)return;
                if(close) b.Visibility=Visibility.Collapsed;
                b.BeginAnimation(HeightProperty,null);
                if(!close) Dispatcher.InvokeAsync(()=>PositionBeacon(false),DispatcherPriority.Loaded);
            };
            b.BeginAnimation(HeightProperty,fold);
        }
        Motion.Glint(buttons[index]);
        Motion.Reveal(sheet.Child,0,-9,350);
    }
    static void Nudge(object sender, int direction)
    {
        if (sender is Button {Tag: Slider s})
            s.Value=Math.Round(Math.Clamp(s.Value+direction*s.TickFrequency,s.Minimum,s.Maximum),3);
    }
    void NudgeUp(object sender, RoutedEventArgs e) => Nudge(sender,1);
    void NudgeDown(object sender, RoutedEventArgs e) => Nudge(sender,-1);
    void ResetValue(object sender, MouseButtonEventArgs e)
    {
        if(e.ClickCount==2 && sender is TextBlock {Tag: Slider s})
            s.Value=s == Score ? 75 : s == Radius ? .72 : s == Pad ? .23 : .65;
    }
    void StatusText(string t)
    {
        Status.Text = t;
        Status.Select(0, 0);
        Status.ScrollToHome();
    }
    void Report(double v, string text)
    {
        var owner = job;
        if (owner==null) return;
        Dispatcher.InvokeAsync(() => {
            if (job != owner || owner.IsCancellationRequested) return;
            Bar.Value = Math.Clamp(v, 0, 1);
            StatusText($"{text}    {Bar.Value:P0}");
        });
    }
    void SetUI()
    {
        Demo.IsEnabled = !Busy;
        Bar.Visibility = job != null ? Visibility.Visible : Visibility.Collapsed;
        Signal.Fill = Busy ? Accent : Ready;
        UpdateMotion();
        if (movies.Length == 0)
            EmptyHeading.Text = loadingSample ? "正在读取存档音效" : Busy ? "正在分析录屏" : "等待导入录屏";
        Params.IsEnabled = Import.IsEnabled = Pick.IsEnabled = Rows.IsEnabled = PreferencesButton.IsEnabled = SoundButton.IsEnabled = FormatButton.IsEnabled = Auto.IsEnabled = BatchButton.IsEnabled = SourcePicker.IsEnabled = !Busy;
        LiveStateChanged();
        Export.Visibility = job != null ? Visibility.Collapsed : Visibility.Visible; Cancel.Visibility = job != null ? Visibility.Visible : Visibility.Collapsed;
        Export.IsEnabled = Sequence.IsEnabled = !Busy && clips.Any(c => c.Keep);
        Folder.IsEnabled = output != null;
        Seek.IsEnabled = Play.IsEnabled = video != null && (!prefs.Remix || !Busy);
        Add.IsEnabled = !watching && !Busy && video != null; InMark.IsEnabled = OutMark.IsEnabled = !watching && !Busy && Rows.SelectedIndex >= 0;
    }
    async Task Work(Func<CancellationToken, Task> f)
    {
        if (Busy) return;
        LeaveWatch(true);Pause(); job = new(); SetUI(); Bar.Value = 0;
        bool failed = false;
        try { await f(job.Token); Bar.Value = 1; }
        catch (Exception ex) when (job.IsCancellationRequested || ex is OperationCanceledException) { StatusText("已取消，原视频未改动。"); Bar.Value = 0; }
        catch (Exception ex) { failed = true; StatusText(ex.Message); Bar.Value = 0; MessageBox.Show(this, ex.Message, "越刺 · 无法完成", MessageBoxButton.OK, MessageBoxImage.Warning); }
        finally
        {
            job.Dispose(); job = null;
            if (Cover.Visibility == Visibility.Visible && !opening) Cover.Visibility = Visibility.Collapsed;
            SetUI();
            if (failed) Signal.Fill = Brushes.Salmon;
            if (closing) Close();
        }
    }
    void StopTask(object s, RoutedEventArgs e) { job?.Cancel(); StatusText("正在取消…"); }
    void ShowClips(object? s = null, RoutedEventArgs? e = null) => Tab(false);
    void ShowSettings(object s, RoutedEventArgs e) => Tab(true);
    void Tab(bool settings)
    {
        double from=Canvas.GetTop(Beacon);
        bool changed = settings != (Params.Visibility==Visibility.Visible);
        Params.Visibility = settings ? Visibility.Visible : Visibility.Collapsed;
        Results.Visibility = !settings&&!InLive ? Visibility.Visible : Visibility.Collapsed;
        if(recorder!=null)recorder.RecorderPage.Visibility=InLive&&!settings?Visibility.Visible:Visibility.Collapsed;
        CaptureTab.Tag=ClipsTab.Tag = settings ? null : "On"; ParamsTab.Tag = settings ? "On" : null;
        if(changed && IsLoaded)
        {
            Side.UpdateLayout();
            Motion.Reveal(settings ? Params : InLive?recorder!.RecorderPage:Results,0,14,320);
            PositionBeacon(true,from);
        }
    }
    void Choose(object s, RoutedEventArgs e)
    {
        var d = new OpenFileDialog { Filter = QueueWindow.VideoFilter, Multiselect = true };
        if (d.ShowDialog(this) == true) ImportFiles(d.FileNames);
    }
    void OnDrop(object s, DragEventArgs e)
    {
        DropCue.Visibility=Visibility.Collapsed;
        if (!Busy && !InLive && e.Data.GetData(DataFormats.FileDrop) is string[] files)
        {
            e.Handled = true;
            ImportFiles(files);
        }
    }
    void DragExit(object sender, DragEventArgs e) => DropCue.Visibility=Visibility.Collapsed;
    void DragPreview(object sender, DragEventArgs e)
    {
        if(!e.Data.GetDataPresent(DataFormats.FileDrop)) return;
        e.Handled=true;
        e.Effects=Busy || InLive ? DragDropEffects.None : (e.AllowedEffects & DragDropEffects.Copy);
        if(e.Effects==DragDropEffects.None) return;
        if(DropCue.Visibility==Visibility.Visible) return;
        if(e.Data.GetData(DataFormats.FileDrop) is not string[] files || files.Length==0) return;
        DropHint.Text=files.Length>1 ? $"松开，排列 {files.Length} 份录屏" : "松开，导入录屏";
        DropNote.Text=files.Length>1 ? "可在多段合剪中调整顺序" : Auto.IsChecked==true ? "分析完成后自动导出 MP4" : "先预览，再决定如何导出";
        DropCue.Visibility=Visibility.Visible;
        Motion.Reveal(DropCue,0,12,220);
    }
    public void ImportFiles(string[] paths)
    {
        if (Busy || InLive) return;
        var files = paths.Where(File.Exists).Select(Path.GetFullPath).Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase).ToArray();
        if (files.Length == 1) LoadFiles(files);
        else if (files.Length > 1) QueueDialog(files);
    }
    void ManageBatch(object s, RoutedEventArgs e) => QueueDialog(pendingPaths);
    void QueueDialog(string[] paths)
    {
        var queue = new QueueWindow(this, paths, Auto.IsChecked == true);
        if (queue.ShowDialog() != true) return;
        Auto.IsChecked = queue.Automatic; ChangeAutomatic(this,new RoutedEventArgs()); LoadFiles(queue.Paths);
    }
    bool CanReplace() => !dirty || MessageBox.Show(this, "当前片段已经手动调整。要替换这些调整吗？已导出的文件不会受影响。", "越刺", MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;
    void UpdateExportUI()
    {
        Auto.IsChecked=prefs.Automatic;
        SequenceLabel.Text=prefs.Remix?"重配连播":"连播";
        Play.ToolTip=prefs.Remix?"从当前位置预览重配成片　空格":"播放 / 暂停　空格";
        Sequence.ToolTip=prefs.Remix?"从头预览全部勾选片段和重配音":"按顺序连播勾选片段";
        Auto.ToolTip=prefs.CustomFolder ? "默认保存到 " + prefs.Folder : "默认保存在第一段录屏旁边";
        FormatText.Text=prefs.SizeLabel+"  ·  "+prefs.RateLabel;
        FormatButton.ToolTip="修改导出规格  ·  MP4 / H.264  ·  "+(prefs.Remix?"重配音":prefs.Audio?"保留原声":"静音");
        AudioModeLabel.Text=prefs.Remix?"重配音":prefs.Audio?"原声":"静音";
        SoundButton.ToolTip=prefs.Remix?(prefs.Music.Length>0?"配乐  ·  "+Path.GetFileName(prefs.Music):"重配音  ·  仅音效"):"声音与配乐  ·  点击设置重配音";
        Export.ToolTip=prefs.CustomFolder ? "另存为 MP4，默认位置为 "+prefs.Folder : "另存为 MP4";
    }
    void ChangeAutomatic(object s,RoutedEventArgs e)
    {
        bool enabled=Auto.IsChecked==true;
        if(enabled==prefs.Automatic)return;
        preferences=preferences with { Automatic=enabled };
        try { preferences.Save(); }
        catch(Exception ex) when(ex is IOException or UnauthorizedAccessException) { StatusText("自动导出更改仅本次有效，请检查设置目录权限。"); }
    }
    void ShowPreferences(object s,RoutedEventArgs e)
    {
        if(Busy)return;
        if(InLive){LivePreferences(false);return;}
        Pause();
        var dialog=new PreferencesWindow(this,prefs,movies,s==FormatButton,clips.Where(c=>c.Keep).ToList(),s==SoundButton);
        if(dialog.ShowDialog()!=true)return;
        bool resumeMix=watching;
        useRecordedSound=false;UsePreferences(dialog.Result);
        if(prefs.Remix && (dialog.WatchRequested || resumeMix) && clips.Any(c=>c.Keep)) { _=WatchMix(false);return; }
        if(movies.Length==0) StatusText("已保存设置　·　"+(prefs.CustomFolder?prefs.Folder:"与第一段录屏保存在同一文件夹"));
    }

    internal async void LoadFiles(string[] paths)
    {
        if (Busy || InLive || paths.Length == 0 || !CanReplace()) return;
        pendingPaths = paths; ShowClips();
        await Work(async token =>
        {
            StatusText("正在读取录屏…");
            Cover.Visibility = Visibility.Visible; CoverText.Text = "正在检查录屏…";
            var next = await Task.Run(() => paths.Select(path =>
            {
                try { return Media.Probe(path, token); }
                catch (Exception ex) when (!token.IsCancellationRequested) { throw new Exception($"{Path.GetFileName(path)}\n{ex.Message}"); }
            }).ToArray(), token);
            await ProcessFiles(next, true, token);
            if (Auto.IsChecked == true && clips.Any(c => c.Keep))
                await Render(prefs.Destination(movies), token);
        });
    }
    async Task ProcessFiles(Movie[] next, bool fresh, CancellationToken token)
    {
        var profile=CurrentCuts();
        int index = profile.Layout;
        bool fast = profile.Fast, cache = profile.Cache;
        var opt = profile.Rules;
        var effect = profile.Effect;
        bool rebuild = fresh || scans.Length != next.Length || layout != index || lastFast != fast || lastCache != cache;
        var sw = Stopwatch.StartNew();
        Scan[] result = new Scan[next.Length];
        List<Cut> edited = [];
        double total = next.Sum(m => m.Seconds), elapsed = 0;
        int deaths = 0, sounds = 0;
        for (int i = 0; i < next.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            var m = next[i]; string file = Path.GetFileName(m.File);
            string part = next.Length > 1 ? $"{i + 1}/{next.Length}   ·   " : "";
            if (fresh) CoverText.Text = $"正在分析录屏  {i + 1} / {next.Length}\n\n{file}";
            double offset = elapsed;
            void Progress(double n, string t) => Report((offset + n * m.Seconds) / total, part + t);
            try
            {
                Scan scan;
                if (rebuild)
                {
                    scan = await Task.Run(() => Media.Analyze(m, Progress, token, index, effect, fast, opt.UseAudio, cache), token);
                }
                else
                {
                    scan = scans[i];
                    if (opt.UseAudio && (!matchedAudio || appliedEffect != effect))
                    {
                        StatusText(part + "重新匹配存档音效…");
                        scan = scan with { Sounds = await Task.Run(() => Media.MatchAudio(m, effect, token, cache), token) };
                    }
                }
                result[i] = scan;
                bool earlier = i + 1 < next.Length;
                var p = await Task.Run(() => scan.Edit(opt, earlier), token);
                deaths += p.Deaths; sounds += p.Sounds;
                edited.AddRange(p.Clips.Select(c => c with { Source = i, Multi = next.Length > 1 }));
                elapsed += m.Seconds;
            }
            catch (Exception ex) when (!token.IsCancellationRequested)
            {
                throw new Exception($"第 {i + 1} 段 · {file}\n{ex.Message}\n\n" + (next.Length > 1 ? "本次未合成。可在「多段合剪」中调整列表再试。" : "可更改剪辑参数后重新导入。"));
            }
        }
        token.ThrowIfCancellationRequested();
        var mode = !rebuild ? "参数重算" : result.All(t => t.FromCache) ? "复用缓存" : fast ? "快速识别" : "精确识别";
        timing = $"{mode} {sw.Elapsed.TotalSeconds:0.00} 秒";
        if (fresh)
        {
            ResetPlayer();
            useRecordedSound=false;UpdateExportUI();
        }
        scans = result; movies = next; layout = index; appliedEffect = effect;
        matchedAudio = opt.UseAudio; lastFast = fast; lastCache = cache;
        Deaths.Text = deaths.ToString(); SoundCount.Text = opt.UseAudio ? $"匹配存档音 {sounds} 次" : "已关闭存档音";
        SoundCount.ToolTip = timing;
        clips = edited; dirty = false;
        switchPicker = true;
        SourcePicker.ItemsSource = movies.Select((m, i) => $"{i + 1:D2}   {Path.GetFileName(m.File)}").ToArray();
        switchPicker = false;
        BatchLabel.Text = movies.Length > 1 ? $"多段合剪  ·  {movies.Length}" : "多段合剪";
        FitTitle();
        Refresh(); ShowClips();
        EmptyHeading.Text = "没有符合条件的片段";
        Empty.Text = "可以调低最短片段和同点判定距离，或手动补片段。";
        int first = clips.FindIndex(c => c.Keep);
        if (clips.Count > 0) Rows.SelectedIndex = Math.Max(0, first);
        else FocusSource(0, StartOfGame(0));
        int uncheckedTails = clips.Count(c => !c.Keep);
        int omitted = Enumerable.Range(0, movies.Length).Count(n => !clips.Any(c => c.Keep && c.Source == n));
        string note = (uncheckedTails > 0 ? $"　·　{uncheckedTails} 段收尾待确认" : "") + (omitted > 0 ? $"　·　{omitted} 个文件未选中片段" : "");
        timing += note;
        StatusText(first < 0 ? "没有勾选片段，请检查列表或调整参数。" : timing + "　·　可勾选片段或调整切点");
    }
    async void Apply(object sender, RoutedEventArgs e)
    {
        if(!FlushCuts())return;
        if(InLive){Tab(false);CutNotice("剪辑参数已保存，下次录制和导入时生效。");return;}
        if (movies.Length == 0) { StatusText("剪辑参数已保存，下次导入和录制时生效。"); return; }
        if (!CanReplace()) return;
        await Work(t => ProcessFiles(movies, false, t));
    }
    double StartOfGame(int index) => index>=scans.Length?0:Math.Max(0, scans[index].Frames.FindIndex(q => q.Count >= 0 && q.Valid)) / (double)Reader.Hz;
    void SourceSelected(object sender, SelectionChangedEventArgs e)
    {
        int i = SourcePicker.SelectedIndex;
        if (switchPicker || i < 0 || i >= movies.Length || i == source) return;
        Pause();
        int j = clips.FindIndex(c => c.Source == i);
        Rows.SelectedIndex = j;
        if (j < 0) FocusSource(i, StartOfGame(i));
    }
    void FocusSource(int index, double time)
    {
        var m = movies[index]; bool change = index != source;
        switchPicker = true;
        SourcePicker.Visibility = movies.Length > 1 ? Visibility.Visible : Visibility.Collapsed;
        FileLabel.Visibility = movies.Length > 1 ? Visibility.Collapsed : Visibility.Visible;
        SourcePicker.SelectedIndex = index; switchPicker = false;
        if (change)
        {
            openId++; Player.Close(); source = index; video = m; opening = true;
            Fallback.Visibility = Visibility.Collapsed;
            Cover.Visibility = Visibility.Visible; CoverText.Text = "正在定位游戏画面…";
            FileLabel.Text = Path.GetFileName(m.File); FileLabel.ToolTip = SourcePicker.ToolTip = m.File;
            Details.Text = $"{m.W} × {m.H}   ·   {m.Fps:0.##} fps   ·   {Cut.Stamp(m.Seconds)}";
            updating = true; Seek.Maximum = m.Seconds; updating = false;
            Player.Source = new Uri(m.File); Player.Pause();
        }
        Jump(time); SetUI(); DrawTrack();
    }
    async void Opened(object sender, RoutedEventArgs e)
    {
        if (!opening || video == null) return;
        int id = ++openId;
        // WPF may discard a seek issued inside MediaOpened before the initial pause settles.
        await Task.Delay(65);
        for (int pass = 0; pass < 5; pass++)
        {
            if (id != openId || !opening) return;
            var requested = pendingTime;
            if (playing) { Player.IsMuted = true; Player.Play(); }
            Player.Position = TimeSpan.FromSeconds(requested);
            await Task.Delay(100 + pass * 40);
            if (id != openId || !opening) return;
            var diff = Player.Position.TotalSeconds - requested;
            if (requested != pendingTime || diff < -.08 || diff > (playing ? .55 : .14)) continue;
            opening = false;
            Player.IsMuted = watching;
            Cover.Visibility = Visibility.Collapsed;
            return;
        }
        opening = false; Pause();
        CoverText.Text = "预览定位失败，请重新选择片段。导出会使用列表中的时间。";
    }
    void Ended(object sender, RoutedEventArgs e)
    {
        if (!playing || opening) return;
        if (sequence && preview >= 0) Advance(preview + 1); else Pause();
    }
    async void ChooseSound(object s, RoutedEventArgs e)
    {
        var d = new OpenFileDialog { Title = "选择单独的存档音效，建议从声音开始处截取 0.2 秒以上", Filter = "音效|*.wav;*.mp3;*.ogg;*.flac;*.aac;*.m4a;*.opus" };
        if (d.ShowDialog(this) == true)await LoadSample(d.FileName);
    }
    void ResetSound(object s, RoutedEventArgs e) { SetSample(null);if(FlushCuts())CutNotice("导入和实时剪辑已切换至内置存档音。"); }
    void ResetSettings(object s, RoutedEventArgs e)
    {
        SetCuts(new(new()));
        if(FlushCuts())CutNotice("剪辑参数已恢复默认，录制设置保持不变。");
    }
    void Refresh(int selected = -1)
    {
        Pause(); Rows.ItemsSource = null; Rows.ItemsSource = clips;
        EmptyState.Visibility = clips.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (selected >= 0 && selected < clips.Count) Rows.SelectedIndex = selected;
        Summarize();
    }
    void Summarize()
    {
        var list = clips.Where(c => c.Keep).ToList();
        Count.Text = list.Count.ToString();
        double length = list.Sum(c => c.Length); Duration.Text = $"{(int)(length / 60):00}:{(int)(length % 60):00}";
        SetUI(); DrawTrack();
    }
    void DrawTrack(object? sender = null, SizeChangedEventArgs? e = null)
    {
        Track.Children.Clear(); if (video == null) return;
        double ratio = Track.ActualWidth / video.Seconds;
        foreach (var c in clips.Where(c => c.Keep && c.Source == source))
        {
            bool current = ReferenceEquals(Rows.SelectedItem,c);
            var rect = new Rectangle { Width = Math.Max(current ? 3 : 1.5, c.Length * ratio), Height = 16, RadiusX = 2, RadiusY = 2, Fill = current ? Palette.Get("ClipNow") : Accent, Opacity = current ? 1 : .84 };
            Canvas.SetLeft(rect, ratio * c.Start); Track.Children.Add(rect);
        }
    }
    void KeepClick(object sender, RoutedEventArgs e) { dirty = true; LeaveWatch(true); Pause(); Summarize(); }
    void SelectClip(object s, SelectionChangedEventArgs e)
    {
        if (updating) return;
        if(watching && Rows.SelectedItem is Cut target){
            var part=timeline.FirstOrDefault(x=>ReferenceEquals(x.Clip,target));
            if(part!=null){MoveHead(part.Start);return;}
            LeaveWatch(false);
        }
        if (Rows.SelectedItem is Cut c) { Pause(); FocusSource(c.Source, c.Start); preview = Rows.SelectedIndex; Rows.ScrollIntoView(c); }
        SetUI();
    }
    void Pause() { RunWatch(false);playing = sequence = false; preview = -1; Player.Pause(); Play.Content = "\uE768"; }
    void Jump(double time)
    {
        updating = true; Seek.Value = Math.Max(0, time); Position.Text = Cut.Stamp(Seek.Value); updating = false;
        pendingTime = Seek.Value;
        if (!opening)
        {
            if (Cover.Visibility == Visibility.Visible && video != null) { opening = true; Opened(this, new RoutedEventArgs()); }
            else Player.Position = TimeSpan.FromSeconds(Seek.Value);
        }
    }
    void SeekChanged(object s, RoutedPropertyChangedEventArgs<double> e)
    {
        if (!updating && video != null) { Pause(); Jump(e.NewValue); }
    }
    void Start()
    {
        if (!opening)
        {
            Player.Play();
            Player.Position = TimeSpan.FromSeconds(Seek.Value);
        }
        playing = true; Play.Content = "\uE769";
    }
    void PlayClick(object? s = null, RoutedEventArgs? e = null)
    {
        if (video == null) return;
        if(watching){RunWatch(!watchRunning);return;}
        if(prefs.Remix){_=WatchMix(false);return;}
        if (playing) { Pause(); return; }
        if (Seek.Value >= Seek.Maximum - .05) Jump(0);
        if (Rows.SelectedItem is Cut c)
        {
            if (Math.Abs(Seek.Value - c.End) < .07) Jump(c.Start);
            if (Seek.Value >= c.Start - .04 && Seek.Value < c.End) preview = Rows.SelectedIndex;
        }
        Start();
    }
    void TogglePreview(object s, MouseButtonEventArgs e) => PlayClick();
    void PlaySequence(object s, RoutedEventArgs e) { if(prefs.Remix){_=WatchMix(true);return;}Pause(); sequence = true; Advance(0); }
    void Advance(int from)
    {
        int i = clips.FindIndex(from, c => c.Keep);
        if (i < 0) { Pause(); return; }
        preview = i; updating = true; Rows.SelectedIndex = i; Rows.ScrollIntoView(clips[i]); updating = false;
        FocusSource(clips[i].Source, clips[i].Start); Start();
    }
    void Tick(object? s, EventArgs e)
    {
        if(watch!=null){
            if(watchReady && watchRunning)DisplayTime(watch.Position.TotalSeconds);
            return;
        }
        if (!playing || opening) return;
        double t = Player.Position.TotalSeconds;
        updating = true; Seek.Value = t; Position.Text = Cut.Stamp(t); updating = false;
        if (preview >= 0 && preview < clips.Count && t >= clips[preview].End - .015)
        {
            if (sequence) Advance(preview + 1); else Pause();
        }
        else if (t >= Seek.Maximum - .025) Pause();
    }
    void PreviewFailed(object sender, ExceptionRoutedEventArgs e)
    {
        opening = false; Cover.Visibility = Visibility.Collapsed;
        Pause(); Fallback.Visibility = Visibility.Visible; Fallback.Text = "系统播放器无法预览这个格式，仍可使用时间线和 FFmpeg 导出。";
    }
    void KeyDownWindow(object s, KeyEventArgs e)
    {
        if(e.Key==Key.L && Keyboard.Modifiers==ModifierKeys.Control){e.Handled=true;ToggleLive(this,e);return;}
        if(e.Key==Key.OemComma && Keyboard.Modifiers==ModifierKeys.Control){e.Handled=true;ShowPreferences(this,e);return;}
        if(InLive)return;
        if (video == null || e.OriginalSource is ComboBox || Status.IsKeyboardFocusWithin) return;
        if (e.Key == Key.Space && e.OriginalSource is not CheckBox) { PlayClick(); e.Handled = true; }
        if (e.Key == Key.Left || e.Key == Key.Right)
        {
            if(watching){
                RunWatch(false);MoveHead(cursor+(e.Key==Key.Left?-1:1)/WatchRate);e.Handled=true;return;
            }
            if (Params.Visibility == Visibility.Visible) return;
            Pause(); Jump(Seek.Value + (e.Key == Key.Left ? -1 : 1) / video.Fps); e.Handled = true;
        }
    }
    void TrimStart(object s, RoutedEventArgs e) => Trim(true);
    void TrimEnd(object s, RoutedEventArgs e) => Trim(false);
    void Trim(bool left)
    {
        int i = Rows.SelectedIndex; if (i < 0) return; var c = clips[i];
        var next = left ? c with { Start = Seek.Value } : c with { End = Seek.Value };
        if (next.Length < .08 || i > 0 && clips[i - 1].Source == source && clips[i - 1].End > next.Start || i + 1 < clips.Count && clips[i + 1].Source == source && clips[i + 1].Start < next.End) { StatusText("切点超出范围，请避开相邻片段，并保留至少 0.08 秒。"); return; }
        clips[i] = next; dirty = true; Refresh(i); StatusText("已调整切点，点击导出生成新版。");
    }
    void AddClick(object s, RoutedEventArgs e)
    {
        double pos = Seek.Value;
        int i = clips.TakeWhile(c => c.Source < source || c.Source == source && c.Start <= pos).Count();
        double end = Math.Min(pos + 3, i < clips.Count && clips[i].Source == source ? clips[i].Start : Seek.Maximum);
        if (i > 0 && clips[i - 1].Source == source && clips[i - 1].End > pos || end - pos < .08) { StatusText("请将时间线移到未保留的空白处。"); return; }
        clips.Insert(i, new(pos, end, "手动补入") { Source = source, Multi = movies.Length > 1 }); dirty = true; Refresh(i); StatusText("已从当前位置补入片段，可用设为终点调整长度。");
    }
    async void Save(object s, RoutedEventArgs e)
    {
        if (video == null || Busy) return;
        string folder=prefs.DirectoryFor(movies[0].File);
        string name;
        try { name=prefs.FileName(movies[0].File,movies.Length>1,DateTime.Now); }
        catch(InvalidDataException) { name="越刺.mp4"; StatusText("文件名规则不可用，请在另存为窗口输入新名称。"); }
        if(!Directory.Exists(folder)) {
            StatusText("默认目录不可用，请在另存为窗口选择其他位置。");
            folder=Path.GetDirectoryName(movies[0].File)!;
        }
        var d = new SaveFileDialog { FileName = name, InitialDirectory = folder, DefaultDirectory=folder, DefaultExt=".mp4", Filter = "MP4 视频|*.mp4", OverwritePrompt = false };
        if (d.ShowDialog(this) == true) await Work(t => Render(d.FileName, t));
    }
    async Task Render(string path, CancellationToken token)
    {
        var options=prefs; var selected = clips.Where(c => c.Keep).ToList();
        string mixInfo="";
        Media.MixTrack? rendered=null;
        var key=options.Remix?PreviewPool.Fingerprint(movies,selected,options):null;
        output = await Task.Run(() => Media.Render(movies, selected, path, options, Report, token,info=>mixInfo=info+"　·　",null,t=>rendered=t), token);
        if(key!=null && rendered!=null)pool.Remember(output,options,key,rendered);
        dirty = false; StatusText(timing + "　·　"+mixInfo+"导出完成　·　" + output);
        if(options.Reveal) OpenFolder(this,new RoutedEventArgs());
    }
    void OpenFolder(object s, RoutedEventArgs e)
    {
        if(output==null)return;
        try { Process.Start("explorer.exe", "/select,\"" + output + "\""); }
        catch(System.ComponentModel.Win32Exception){ StatusText("无法打开文件夹，成片保存在 "+output); }
    }
    void Help(object s, RoutedEventArgs e) => new Guide(this).ShowDialog();
}
