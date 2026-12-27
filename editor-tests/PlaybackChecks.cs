using System.IO;
using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using SpikeCut;

static partial class Program
{
    // --playback exercises the window's real list template, media player and remix
    // renderer. The sole input is a silent, temporary H.264 video generated here.
    static void CheckPlayback(string dir,string file)
    {
        Cut[] span=[new(.3,1.5,"A"),new(2,2.8,"B"),new(3.1,4.5,"C"),new(5.1,6.2,"D")];
        Cut[] batch=[span[0],span[1] with{Keep=false},span[2] with{Source=1},span[3] with{Source=1}];
        Check(MainWindow.SequenceStart(batch,0,.91)==(0,.91),"Sequence preserves an in-clip source time");
        Check(MainWindow.SequenceStart(batch,0,1.5)==(2,3.1)&&MainWindow.SequenceStart(batch,0,2.4)==(2,3.1),
              "At an end or in a skipped clip, sequence advances to the next file");
        Check(MainWindow.SequenceStart(batch,1,4.7)==(3,5.1)&&MainWindow.SequenceStart(batch,1,6.2)==(0,.3),
              "Gaps skip forward, and only the final boundary wraps");
        Check(MainWindow.SequenceStart([batch[1]],0,0).Row==-1,"No sequence when every clip is unchecked");

        string path=Path.Combine(dir,"playback.mp4");
        Media.Command(["-f","lavfi","-i","testsrc2=size=320x200:rate=30:duration=7",
            "-f","lavfi","-i","anullsrc=r=48000:cl=stereo:d=7","-c:v","libx264","-preset","ultrafast",
            "-g","10","-bf","0","-pix_fmt","yuv420p","-c:a","aac",path],default);
        var win=new MainWindow(file);
        const BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic;
        bool State(string name)=>(bool)typeof(MainWindow).GetField(name,flags)!.GetValue(win)!;
        static FrameworkElement? Find(DependencyObject view,string name)
        {
            if(view is FrameworkElement element&&element.Name==name)return element;
            for(int i=0;i<VisualTreeHelper.GetChildrenCount(view);i++)
                if(Find(VisualTreeHelper.GetChild(view,i),name) is {} match)return match;
            return null;
        }
        FrameworkElement PressRow(int index,string name="ClipDetails")
        {
            win.Rows.ScrollIntoView(win.Rows.Items[index]);
            Layout(win);
            var item=win.Rows.ItemContainerGenerator.ContainerFromIndex(index);
            var hit=Find(item,name)??throw new Exception("Missing clip control "+name);
            // This is a direct routed event, with the hit element as its original source.
            win.Rows.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice,Environment.TickCount,MouseButton.Left)
                {RoutedEvent=UIElement.PreviewMouseLeftButtonDownEvent,Source=hit});
            return hit;
        }
        try{
            ShowOffscreen(win);
            var settings=new ExportPreferences{Automatic=false,Height=0,Cpu=true};
            win.UsePreferences(settings);
            OpenLive(win,win.LiveButton);
            win.UsePreferences(settings with{Automatic=true,CustomFolder=true,Folder=dir});
            var failedRetry=win.OpenRecording(new Result(path,0,0,7,""),retry:true);
            Until(()=>failedRetry.IsCompleted);failedRetry.GetAwaiter().GetResult();
            Until(()=>!State("opening"));
            Check(win.Rows.Items.Count==1 && win.Rows.Items[0] is Cut {Start:0,End:7} &&
                  Directory.GetFiles(dir,"*.mp4").Length==1 && win.OutMark.IsEnabled,
                  "No HUD on retry leaves the uncut file editable without exporting it");
            win.UsePreferences(settings);
            OpenLive(win,win.LiveButton);
            var open=win.OpenRecording(new Result(path,4,0,7,""){Cuts=span});
            Until(()=>open.IsCompleted);open.GetAwaiter().GetResult();
            Until(()=>!State("opening"));
            Check(!win.Fallback.IsVisible&&!State("playing")&&win.Rows.SelectedIndex==0,
                  "Initial selection loads the player without autoplay");
            win.Rows.SelectedIndex=2;
            Check(!State("playing"),"Programmatic selection remains paused");
            var include=(CheckBox)PressRow(1,"Include");
            Check(!State("playing")&&win.Rows.SelectedIndex==2,"Checkbox press does not launch row preview");
            include.IsChecked=false;
            include.RaiseEvent(new RoutedEventArgs(CheckBox.ClickEvent,include));
            Check(!((Cut)win.Rows.Items[1]).Keep,"Checkbox still toggles export inclusion");
            Click(win,win.UndoEdit);
            Check(((Cut)win.Rows.Items[1]).Keep,"Undo checkbox");
            Click(win,win.RedoEdit);
            Check(!((Cut)win.Rows.Items[1]).Keep,"Redo checkbox");
            PressRow(0);
            Check(State("playing")&&!State("sequence")&&win.Rows.SelectedIndex==0,"Click starts exactly the requested clip");
            Until(()=>win.Seek.Value>.55);
            PressRow(0);
            Check(State("playing")&&Math.Abs(win.Seek.Value-.3)<.01,"Clicking the active row restarts its preview");
            Until(()=>!State("playing"));
            Check(win.Rows.SelectedIndex==0&&Math.Abs(win.Seek.Value-1.5)<.01,"Single preview stops on its end cut");

            win.Seek.Value=.9;
            Click(win,win.Sequence);
            Check(State("sequence")&&win.Rows.SelectedIndex==0&&win.Seek.Value>=.89,"Play sequence starts mid-clip");
            Until(()=>win.Rows.SelectedIndex==2);
            Check(State("playing")&&win.Seek.Value>=3.09,"Sequence skips unchecked clips and intervening footage");
            Click(win,win.Play);
            Check(!State("playing"),"Pause stops sequence playback");
            win.Seek.Value=2.3;
            Click(win,win.Sequence);
            Check(win.Rows.SelectedIndex==2&&win.Seek.Value>=3.09,"Starting on skipped footage moves forward");
            Click(win,win.Play);

            // OpenRecording protects an already mixed soundtrack until the user
            // explicitly changes sound settings. Mirror accepting that dialog.
            typeof(MainWindow).GetField("useRecordedSound",flags)!.SetValue(win,false);
            win.UsePreferences(settings with{Remix=true,Music=path});
            win.Seek.Value=1.85;
            Click(win,win.Sequence);
            Until(()=>State("watchReady")||win.Status.Text.StartsWith("系统播放器")||win.LiveButton.IsEnabled&&!win.MixDeck.IsVisible,60);
            Check(State("watchReady"),"Remix preview enabled  "+win.Status.Text);
            Check(win.Rows.SelectedIndex==2&&win.MixSeek.Value>=1.19&&State("watchRunning"),
                  "Remix sequence maps a source gap to the next kept interval");
            Click(win,win.MixPlay);
            win.Width=940;win.Height=620;Layout(win);
            Check(Fits(win.MixSequence,win.MixDeck)&&Fits(win.NextCue,win.MixDeck),"Small-window remix playback controls fit");
            Save(win.Shell,"mix-940");
            PressRow(0);
            Until(()=>!State("watchRunning"));
            Check(win.Rows.SelectedIndex==0&&Math.Abs(win.MixSeek.Value-1.2)<.02,
                  "A clicked remix row stops at its boundary without selecting the following row");
            Click(win,win.MixSequence);
            Until(()=>win.Rows.SelectedIndex==2);
            Check(State("watchRunning")&&win.MixSeek.Value>=1.19,"Remix sequence resumes at the current head");
            Click(win,win.MixPlay);
            Check(!State("watchRunning"),"Remix playback can pause");
            win.UsePreferences(settings);
            Check(!win.MixDeck.IsVisible&&win.EditControls.IsVisible&&win.Seek.Value>=3.09,
                  "Leaving remix restores the matching source time for edits");
        }finally{win.Close();}
    }
}
