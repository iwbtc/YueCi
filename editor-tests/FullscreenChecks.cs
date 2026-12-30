using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using SpikeCut;

static partial class Program
{
    // Real graphics capture of this process's own animated test surface only.
    // Supply the foreground changes here, without moving focus on the user's desktop.
    static void CheckFullscreen(string dir,string file,bool cpu)
    {
        File.WriteAllText(file,JsonSerializer.Serialize(new Options(dir,Fps:cpu?30:50,Cpu:cpu,Audio:false)));
        var win=new MainWindow(file);
        var sample=new Window{WindowStyle=WindowStyle.None,ResizeMode=ResizeMode.NoResize,ShowInTaskbar=false,
            ShowActivated=false,WindowStartupLocation=WindowStartupLocation.Manual,Left=-638,Top=6,Width=640,Height=400};
        var timer=new DispatcherTimer{Interval=TimeSpan.FromMilliseconds(16)};
        int frame=0;
        timer.Tick+=(_,_)=>sample.Background=new SolidColorBrush(Color.FromRgb(24,(byte)(frame++%220),80));
        try{
            ShowOffscreen(win);sample.Show();timer.Start();
            var panel=OpenLive(win,win.LiveButton);
            var first=new Target(Environment.ProcessId,new WindowInteropHelper(win).Handle,"Other");
            var target=new Target(Environment.ProcessId,new WindowInteropHelper(sample).Handle,"Test");
            IntPtr current=IntPtr.Zero;
            panel.Games=new(()=>current,h=>h==target.Hwnd?target:null,()=>[first,target]);
            panel.Targets.ItemsSource=new[]{first};panel.Targets.SelectedIndex=0;
            var hotkey=typeof(PanelWindow).GetMethod("Hotkey",BindingFlags.NonPublic|BindingFlags.Instance)!;
            void Key(int id){
                object[] args={IntPtr.Zero,0x312,(IntPtr)id,IntPtr.Zero,false};
                hotkey.Invoke(panel,args);
                if(!(bool)args[^1])throw new Exception("ignored shortcut");
            }
            void PauseMenu(bool hide){
                // Route Esc inside our synthetic window only. Never inject a
                // desktop key or send an input message to another process.
                void OpenMenu(object sender,KeyEventArgs e){
                    if(e.Key!=System.Windows.Input.Key.Escape)return;
                    timer.Stop();
                    sample.Background=Brushes.DarkSlateGray;
                }
                bool Running()=>panel.IsRecording&&panel.Toggle.IsEnabled;
                bool Waiting()=>Running()&&!panel.Pin.IsEnabled&&panel.Badge.Text.Contains("等待画面");
                sample.KeyDown+=OpenMenu;
                try{
                    var source=PresentationSource.FromVisual(sample)!;
                    sample.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice,source,Environment.TickCount,
                        System.Windows.Input.Key.Escape){RoutedEvent=Keyboard.KeyDownEvent});
                    Check(!timer.IsEnabled&&sample.IsVisible&&Running(),"Esc opened the synthetic game menu");
                    long since=Environment.TickCount64;
                    Until(()=>Environment.TickCount64-since>=1500||!Running());
                    Check(Running(),"frozen Esc menu keeps recording");
                    if(hide){
                        // Simulate opening Start over a fullscreen game. Hide
                        // the test surface without activating another window.
                        current=IntPtr.Zero;
                        sample.Hide();
                        long hiddenSince=Environment.TickCount64;
                        Until(()=>Waiting()||!Running(),5);
                        Check(Waiting(),"hidden game waits for picture with manual stop available");
                        Key(83);
                        Check(Waiting(),"Ctrl+F10 only reports the waiting state");
                        Until(()=>Environment.TickCount64-hiddenSince>=5500||!Running());
                        Check(Waiting(),"recording still waits after the game is hidden for 5.5 seconds");
                    }
                }finally{
                    sample.KeyDown-=OpenMenu;
                    if(!sample.IsVisible)sample.Show();
                    current=target.Hwnd;
                    timer.Start();
                }
                Until(()=>panel.Pin.IsEnabled&&target.Active||!Running());
                Check(Running()&&panel.Pin.IsEnabled&&panel.Badge.Text.Contains("采集")&&
                    target.Active&&new WindowInteropHelper(sample).Handle==target.Hwnd,
                    "same game window resumes capture and manual marking after Esc");
            }
            void Finish(int expected){
                Until(()=>panel.Pin.IsEnabled||!panel.IsRecording);
                Check(panel.Pin.IsEnabled&&panel.Badge.Text.Contains("采集")&&panel.Targets.SelectedItem is Target t&&
                    t.Hwnd==target.Hwnd,"confirmed capture on intended game before first scan");
                Key(83);
                Check(panel.IsRecording&&panel.Pin.IsEnabled,"status key never stops recording");
                PauseMenu(expected==1);
                Until(()=>panel.Clock.Text!="00:00:00"||!panel.Pin.IsEnabled);
                Check(panel.IsRecording&&panel.Pin.IsEnabled,"first full block captured");
                if(expected==2){
                    Until(()=>(TimeSpan.TryParse(panel.Clock.Text,out var time)&&time.TotalSeconds>=8)||!panel.Pin.IsEnabled);
                    Check(panel.IsRecording&&panel.Pin.IsEnabled,"two full blocks without HUD never stop recording");
                }
                Key(82);Key(81);Key(83);
                Check(panel.Badge.Text.Contains("收尾")&&!panel.Pin.IsEnabled,"status during export remains read-only");
                Until(()=>!panel.IsRecording,40);
                Check(Directory.GetFiles(dir,"*.mp4").Length==expected&&panel.Badge.Text.Contains("已保存"),"movie saved");
            }
            TryStart(win,panel,Answer.Accept,arm:true);
            Key(83);
            Check(panel.Badge.Text.Contains("待录")&&Directory.GetDirectories(dir).Length==0,"status cannot trigger an armed capture");
            current=target.Hwnd;
            Finish(1);
            Key(81);Key(83);
            Check(!panel.IsRecording&&panel.Badge.Text.Contains("待确认")&&panel.Status.Text.Contains("自动删除")&&
                !win.OwnedWindows.OfType<RecordingWarning>().Any(),"non-modal hotkey prompt, status never confirms");
            current=IntPtr.Zero;
            Until(()=>panel.Badge.Text.Contains("待机"));
            current=target.Hwnd;
            Key(81);
            Check(!panel.IsRecording&&panel.Badge.Text.Contains("待确认"),"losing foreground cancels the first key");
            panel.BufferTime.SelectedIndex=3;
            Key(81);
            Check(!panel.IsRecording&&panel.Status.Text.Contains("原片"),"changed retention needs fresh confirmation");
            Key(81);
            Finish(2);
            Check(Directory.GetFiles(dir,"*_原片.mkv").Length==1,"full recording preserved when using game shortcut");
        }finally{
            timer.Stop();sample.Close();
            if(win.IsVisible)win.Close();
        }
    }
}
