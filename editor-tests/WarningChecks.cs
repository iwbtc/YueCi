using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Threading;
using SpikeCut;

static partial class Program
{
    enum Answer { Accept, Cancel, Close, NoPrompt }
    static void TryStart(MainWindow win,PanelWindow panel,Answer answer,bool remember=false,string? shot=null)
    {
        bool shown=false,correct=false;
        var reply=win.Dispatcher.InvokeAsync(()=>{
            var dialog=win.OwnedWindows.OfType<RecordingWarning>().SingleOrDefault();
            if(dialog==null)return;
            shown=true;
            try{
                dialog.UpdateLayout();
                var view=(FrameworkElement)dialog.Content;
                int seconds=new[]{60,120,300}[panel.BufferTime.SelectedIndex];
                correct=dialog.BufferSeconds.Text.Contains(seconds.ToString())&&dialog.CancelStart.IsDefault&&
                    dialog.CancelStart.IsCancel&&!dialog.AcceptStart.IsDefault&&dialog.SkipUntilExit.IsChecked==false&&
                    Fits(dialog.Risk,view)&&Fits(dialog.AcceptStart,view)&&Fits(dialog.SkipUntilExit,view);
                if(shot!=null)Save(view,shot);
                dialog.SkipUntilExit.IsChecked=remember;
                if(answer is Answer.Accept or Answer.Cancel){
                    var button=answer==Answer.Accept?dialog.AcceptStart:dialog.CancelStart;
                    typeof(Button).GetMethod("OnClick",BindingFlags.NonPublic|BindingFlags.Instance)!.Invoke(button,null);
                }
            }finally{if(dialog.IsVisible)dialog.Close();}
        },DispatcherPriority.Loaded);
        Click(win,panel.Toggle);
        reply.Task.GetAwaiter().GetResult();
        Check(answer==Answer.NoPrompt?!shown:shown&&correct,$"Recording prompt {answer} with the current buffer and safe default");
    }
    static void CheckWarnings(string dir,string file)
    {
        File.WriteAllText(file,JsonSerializer.Serialize(new Options(dir)));
        var win=new MainWindow(file);
        try{
            ShowOffscreen(win);
            var panel=OpenLive(win,win.LiveButton);
            panel.Targets.ItemsSource=new[]{new Target(Environment.ProcessId,new WindowInteropHelper(win).Handle,"Test")};
            panel.Targets.SelectedIndex=0;
            foreach(var skin in new[]{Skin.Ink,Skin.Summer,Skin.Paper}){
                Switch.Invoke(win,[skin]);Layout(win);
                panel.BufferTime.SelectedIndex=(int)skin;
                TryStart(win,panel,Answer.Cancel,true,skin+"-warning");
                Check(!panel.IsRecording&&panel.Toggle.IsEnabled&&panel.Status.Text.Contains("取消")&&
                    Directory.GetDirectories(dir).Length==0&&Directory.GetFiles(dir,"*.mp4").Length==0,
                    "Cancelling creates no recording or cache");
                TryStart(win,panel,Answer.Close);
                Check(!panel.IsRecording&&!panel.Pin.IsEnabled&&panel.Toggle.IsEnabled,"Closing the prompt does not start recording");
            }
        }finally{win.Close();}
    }
}
