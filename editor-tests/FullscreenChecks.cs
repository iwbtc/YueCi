using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Windows;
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
            void Finish(int expected){
                Until(()=>panel.Pin.IsEnabled||!panel.IsRecording);
                Check(panel.Pin.IsEnabled&&panel.Badge.Text.Contains("采集")&&panel.Targets.SelectedItem is Target t&&
                    t.Hwnd==target.Hwnd,"confirmed capture on intended game before first scan");
                Key(83);
                Check(panel.IsRecording&&panel.Pin.IsEnabled,"status key never stops recording");
                Until(()=>panel.Clock.Text!="00:00:00"||!panel.IsRecording);
                Check(panel.IsRecording,"first full block captured");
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
