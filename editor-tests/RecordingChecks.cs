using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using SpikeCut;

// Optional Windows Graphics Capture integration test. Uses a synthetic window from this
// process and a temporary project. Place ffmpeg.exe beside EditorChecks.exe and pass --capture.
static partial class Program
{
    static void Until(Func<bool> ready,int seconds=18)
    {
        var timer=Stopwatch.StartNew();
        while(!ready()){
            if(timer.Elapsed.TotalSeconds>seconds)throw new TimeoutException("Editor transition timed out");
            var frame=new DispatcherFrame();
            var tick=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(30)};
            tick.Tick+=(_,_)=>{tick.Stop();frame.Continue=false;};
            tick.Start();Dispatcher.PushFrame(frame);
        }
    }
    // Replay a real uncut recording through the integrated recovery controls.
    static void CheckRetry(string dir,string file,string sample)
    {
        var win=new MainWindow(file);
        try{
            ShowOffscreen(win);
            win.Width=940;win.Height=620;
            win.UsePreferences(new ExportPreferences{Automatic=true,CustomFolder=true,Folder=dir,Height=0});
            win.Cache.IsChecked=false;
            var before=Media.Probe(sample,default);
            var panel=OpenLive(win,win.LiveButton);
            var noCuts=new Result(sample,0,0,before.Seconds,"没能读到死亡次数或坐标。");
            var flags=BindingFlags.NonPublic|BindingFlags.Instance;
            typeof(PanelWindow).GetMethod("MovieSaved",flags)!.Invoke(panel,[noCuts]);
            typeof(PanelWindow).GetMethod("CaptureChanged",flags)!.Invoke(panel,[false]);
            Layout(win);
            Check(panel.RetryCut.IsVisible && panel.EditResult.IsVisible && panel.Status.Text.Contains("一键重剪"),
                "uncut recording offers one-click retry and manual editing");
            Save(win.Shell,"retry");
            Click(win,panel.RetryCut);
            Until(()=>win.EditorBody.IsVisible&&win.LiveButton.IsEnabled,180);
            var cuts=win.Rows.Items.Cast<Cut>().Where(c=>c.Keep).ToArray();
            var output=Directory.GetFiles(dir,"*.mp4").Single();
            var after=Media.Probe(output,default);
            Check(cuts.Length>0 && after.Seconds<before.Seconds && after.Audio==before.Audio &&
                !output.Contains("待检查") && !output.Contains("未剪辑") && File.Exists(sample),
                $"retry exported {cuts.Length} clips, {after.W} x {after.H}, {after.Seconds:F2} s");
            Save(win.Shell,"retry-edited");
        }finally{win.Close();}
    }
    static void CheckSample(string dir,string file,string sample,string? copyTo=null)
    {
        var win=new MainWindow(file);
        try{
            ShowOffscreen(win);
            win.UsePreferences(new ExportPreferences{Automatic=true,CustomFolder=true,Folder=dir,Height=0});
            win.Cache.IsChecked=false;
            win.ImportFiles([sample]);
            Check(!win.LiveButton.IsEnabled,"Recorder locked during offline analysis");
            Until(()=>win.LiveButton.IsEnabled,75);
            var original=win.Rows.Items.Cast<Cut>().Where(c=>c.Keep).ToArray();
            var exported=Directory.GetFiles(dir,"*.mp4").Single();
            var movie=Media.Probe(exported,default);
            Check(original.Length>0&&movie.Audio,"Offline import and export with game sound");
            var timeline=Session.OutputCuts(original,(int)Math.Round(movie.Fps));
            Console.WriteLine($"Sample {original.Length} cuts, {movie.Seconds} seconds, {movie.Fps} FPS");
            OpenLive(win,win.LiveButton);
            Click(win,win.LiveButton);
            Check(win.Rows.Items.Cast<Cut>().Where(c=>c.Keep).SequenceEqual(original),"Preserve analyzed game clips");
            OpenLive(win,win.LiveButton);
            var open=win.OpenRecording(new Result(exported,timeline.Count,0,timeline[^1].End,""){Cuts=timeline});
            Until(()=>open.IsCompleted);
            open.GetAwaiter().GetResult();
            Check(win.Rows.Items.Count==timeline.Count&&win.Rows.Items.Cast<Cut>().Zip(timeline).All(
                pair=>pair.First.Start==pair.Second.Start&&Math.Abs(pair.First.End-pair.Second.End)<.02)&&
                Directory.GetFiles(dir,"*.mp4").Length==1,"Keep every cut without a second export");
            Layout(win);
            Save(win.Shell,"editor-handoff");
            if(copyTo!=null)File.Copy(exported,copyTo,false);
        }finally{win.Close();}
    }
    static void CheckRecording(string dir,string file,bool cpu)
    {
        File.WriteAllText(file,JsonSerializer.Serialize(new Options(dir,Fps:cpu?30:50,Cpu:cpu,Audio:true,Tail:false,Paws:new PawOptions(true))));
        var win=new MainWindow(file);
        var sample=new Window{WindowStyle=WindowStyle.None,ResizeMode=ResizeMode.NoResize,ShowInTaskbar=false,
            ShowActivated=false,WindowStartupLocation=WindowStartupLocation.Manual,Left=-638,Top=6,Width=640,Height=400};
        var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(16)};
        int frame=0;
        timer.Tick+=(_,_)=>sample.Background=new SolidColorBrush(Color.FromRgb(24,(byte)(frame++%220),80));
        try{
            ShowOffscreen(win);
            sample.Show();timer.Start();
            var target=new Target(Environment.ProcessId,new WindowInteropHelper(sample).Handle,"Test");
            // Both flags used to cause the live movie to be processed a second time on import.
            win.UsePreferences(new ExportPreferences{Automatic=true,Remix=true,Height=0,Cpu=cpu});
            var panel=OpenLive(win,win.LiveButton);
            panel.Targets.ItemsSource=new[]{target};panel.Targets.SelectedIndex=0;
            Click(win,panel.ReadFrame);
            Until(()=>panel.Frame.Source!=null);
            Check(panel.PreviewFrame.IsVisible,"Game preview from synthetic window");
            Click(win,win.ParamsTab);
            win.Score.Value=87;win.Radius.Value=1.04;win.Coords.IsChecked=false;
            TryStart(win,panel,Answer.Accept,remember:true);
            var session=(Session)typeof(PanelWindow).GetField("session",BindingFlags.NonPublic|BindingFlags.Instance)!.GetValue(panel)!;
            Check(session.Rules==win.CurrentCuts().Rules&&session.Rules.Threshold==.87&&!session.Rules.UseCoords&&
                session.LayoutMode==win.CurrentCuts().Layout&&!win.ParamsTab.IsEnabled&&panel.RecorderPage.IsVisible,
                "Starting while editing takes current cut settings and locks them until stop");
            Check(!panel.PreviewFrame.IsVisible&&panel.IsRecording&&!win.LiveButton.IsEnabled&&!win.PreferencesButton.IsEnabled,
                "Recording takes over from preview and locks workspace switches");
            Until(()=>panel.Pin.IsEnabled&&panel.Clock.Text!="00:00:00"||!panel.IsRecording);
            Check(panel.IsRecording&&panel.Pin.IsEnabled,"First capture block analyzed  "+panel.Status.Text);
            Click(win,panel.Pin);
            TryStart(win,panel,Answer.NoPrompt);
            Until(()=>!panel.IsRecording,40);
            Check(panel.EditResult.IsVisible&&FileCount()==1,"Stop and finalize  "+panel.Status.Text);
            Save(win.Shell,"recorded");
            Click(win,panel.EditResult);
            Until(()=>win.EditorBody.IsVisible&&win.LiveButton.IsEnabled&&win.Rows.Items.Count>0);
            Check(win.Rows.Items.Count==1&&win.Rows.Items[0] is Cut {Start:0,Reason:"手动保留"} c&&c.End>=3&&
                win.AudioModeLabel.Text=="原声"&&FileCount()==1&&win.Auto.IsChecked==true,
                "Direct handoff with original audio, no second scan or export");
            Check(win.Export.IsEnabled&&win.OutMark.IsEnabled&&win.InMark.IsEnabled,"Original trim and export tools enabled");
            win.Seek.Value=1.5;
            Click(win,win.OutMark);
            var cut=(Cut)win.Rows.Items[0];
            Check(cut.End==1.5,"Editor accepts manual trim");
            OpenLive(win,win.LiveButton);
            Click(win,win.LiveButton);
            Check(ReferenceEquals(win.Rows.Items[0],cut)&&win.Export.IsEnabled,"Workspace switch retains manual edits");
            OpenLive(win,win.LiveButton);
            panel.Targets.ItemsSource=new[]{target};panel.Targets.SelectedIndex=0;
            if(cpu){
                panel.BufferTime.SelectedIndex=0;
                TryStart(win,panel,Answer.Cancel);
                Check(!panel.IsRecording&&FileCount()==1,"Changed buffer restores warning without altering previous export");
                TryStart(win,panel,Answer.Accept);
            }else TryStart(win,panel,Answer.NoPrompt);
            Until(()=>panel.Pin.IsEnabled&&panel.Clock.Text!="00:00:00"||!panel.IsRecording);
            Check(panel.IsRecording,"Second session active");
            Click(win,panel.Pin);
            win.Close();
            Check(win.IsVisible,"Close deferred while saving");
            Until(()=>!win.IsVisible,40);
            Check(FileCount()==2,"Closing the editor during recording still saves the movie");
            int FileCount()=>Directory.GetFiles(dir,"*.mp4").Length;
        }finally{
            timer.Stop();sample.Close();
            if(win.IsVisible)win.Close();
        }
    }
}
