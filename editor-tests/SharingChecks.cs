using System.IO;
using System.Text.Json;
using System.Windows.Controls;
using SpikeCut;

static partial class Program
{
    static void CheckMenuControl(MainWindow win)
    {
        Check(win.MenuSeconds is {Minimum:0,Maximum:5,TickFrequency:.1,SmallChange:.1,Value:2}&&
              win.CurrentCuts().Rules.MenuSeconds==2,"Short menu defaults to two seconds with 0.1-second steps");
        foreach(int width in new[]{940,1260}){
            win.Width=width;win.Height=width==940?620:868;
            foreach(var skin in new[]{Skin.Ink,Skin.Summer,Skin.Paper}){
                Switch.Invoke(win,[skin]);
                Layout(win);
                Click(win,win.Shortcuts.IsVisible?win.Short1:win.Chapter1);
                Check(Fits(win.MenuVal,win.ParamScroll)&&Fits(win.MenuSeconds,win.ParamScroll)&&Fits(win.ApplyCuts,win.SideRail),
                    $"{skin}-{width} short menu controls and Apply fit");
                Save(win.Shell,$"{skin}-{width}-menu");
            }
        }
        var nudges=((StackPanel)win.MenuVal.Parent).Children.OfType<Button>().ToArray();
        Click(win,nudges[0]);
        Check(win.CurrentCuts().Rules.MenuSeconds==1.9&&win.MenuVal.Text=="1.9 秒","Decrement the short menu limit");
        win.MenuSeconds.Value=5;
        Click(win,nudges[1]);
        Check(win.CurrentCuts().Rules.MenuSeconds==5,"Clamp the short menu limit at five seconds");
    }

    static void CheckSharing(string dir,string file)
    {
        var sample=Path.Combine(dir,"自定义存档.wav");
        Media.Command(["-f","lavfi","-i","sine=frequency=1400:duration=0.4","-ar","12000",sample],default);
        File.WriteAllText(file,JsonSerializer.Serialize(new Options(dir,Fps:30,Buffer:300,Cpu:true,Tail:false,Layout:2)));
        var win=new MainWindow(file);
        try{
            ShowOffscreen(win);
            Check(!win.CurrentCuts().Rules.Tail&&win.CurrentCuts().Layout==2,"Migrate legacy recorder tail and layout");
            var panel=OpenLive(win,win.LiveButton);
            panel.Profile.SelectedValue="60";
            Click(win,win.LiveButton);
            using var json=JsonDocument.Parse(File.ReadAllBytes(file));
            Check(!json.RootElement.TryGetProperty("Tail",out _)&&!json.RootElement.TryGetProperty("Layout",out _)
                &&CutProfile.Load(file,out _)==win.CurrentCuts(),"Changing only the recorder preserves migrated rules in a single file");
        }finally{win.Close();}
        SaveSample custom;
        win=new MainWindow(file);
        try{
            ShowOffscreen(win);
            Check(!win.CurrentCuts().Rules.Tail&&win.CurrentCuts().Layout==2,"Migrated settings survive a restart");
            CheckMenuControl(win);
            win.MenuSeconds.Value=1.7;
            win.Score.Value=86;win.Radius.Value=1.12;win.Pad.Value=.44;win.Minimum.Value=1.25;
            win.Fast.IsChecked=false;win.Cache.IsChecked=false;win.Coords.IsChecked=false;
            win.Tail.IsChecked=true;win.LayoutMode.SelectedIndex=3;
            Until(()=>CutProfile.Load(file,out _).Rules.Threshold==.86);
            Check(CutProfile.Load(file,out _)==win.CurrentCuts(),"Automatic save without clicking Apply");
            var panel=OpenLive(win,win.LiveButton);
            Check(panel.SharedSummary.Text.Contains("86%")&&panel.SharedDetail.Text.Contains("0.44")&&panel.SharedDetail.Text.Contains("1.7"),
                "Recorder reflects offline changes before starting");
            Click(win,panel.SharedLink);
            var task=win.LoadSample(sample);
            Check(!panel.Toggle.IsEnabled&&!win.LiveButton.IsEnabled,"Prevent simultaneous jobs while loading a sample");
            Until(()=>task.IsCompleted);task.GetAwaiter().GetResult();
            custom=win.CurrentCuts().Effect!;
            Check(custom is {IsValid:true}&&panel.SharedSummary.Text.Contains(custom.Name),"Change the save sample from the live workspace");
            File.Delete(sample);
            task=win.LoadSample(sample);
            Until(()=>task.IsCompleted);task.GetAwaiter().GetResult();
            Check(win.CurrentCuts().Effect==custom,"Failed replacement preserves the current recognition template");
            win.Score.Value=89;
            win.MenuSeconds.Value=0;
            Click(win,win.ApplyCuts);
            Check(panel.RecorderPage.IsVisible&&panel.SharedSummary.Text.Contains("89%"),"Apply in live view returns to capture controls");
            Check(panel.SharedDetail.Text.Contains("短菜单已关")&&CutProfile.Load(file,out _).Rules.MenuSeconds==0,
                "Apply in live view persists the disabled short menu setting");
            Click(win,win.LiveButton);
            Check(win.Params.IsVisible&&win.Score.Value==89&&win.EffectName.Text==custom.Name,"Editor reflects live changes");
            win.Pad.Value=.48;
        }finally{win.Close();}
        win=new MainWindow(file);
        try{
            ShowOffscreen(win);
            var saved=win.CurrentCuts();
            Check(saved is {Layout:3,Fast:false,Cache:false}&&saved.Rules==new Settings(.89,1.12,.48,1.25,true,true,false,MenuSeconds:0)&&win.MenuVal.Text=="关",
                "Closing immediately flushes the final slider change");
            Check(saved.Effect?.Shape.SequenceEqual(custom.Shape)==true&&win.EffectName.Text==custom.Name,
                "Reload recognition without the original audio file");
            var panel=OpenLive(win,win.LiveButton);
            Click(win,win.ParamsTab);
            Click(win,win.ResetCuts);
            Check(win.CurrentCuts()==new CutProfile(new Settings())&&panel.SharedSummary.Text.Contains("内置存档音"),
                "Reset clears the custom sample and restores both workspaces");
            Check((string)panel.Profile.SelectedValue=="60"&&panel.BufferTime.SelectedIndex==2,
                "Reset does not change encoder, frame rate or replay buffer");
        }finally{win.Close();}
        Check(CutProfile.Load(file,out _)==new CutProfile(new Settings()),"Reset survives closing from live view");
        File.WriteAllText(CutProfile.FileFor(file),"""{"Rules":{"Threshold":0.83,"Tail":false},"Layout":2}""");
        Check(CutProfile.Load(file,out var warning)==new CutProfile(new Settings(.83,Tail:false,MenuSeconds:2),2)&&warning==null,
            "Load an older cutting profile without losing existing settings");
        foreach(double invalid in new[]{-.1,5.1}){
            new CutProfile(new Settings(MenuSeconds:invalid)).Save(file);
            Check(CutProfile.Load(file,out warning).Rules.MenuSeconds==2&&warning!=null,"Reject an out-of-range short menu setting");
        }
    }
}
