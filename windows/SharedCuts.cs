using System.Windows;
using System.Windows.Threading;

namespace SpikeCut;

public partial class MainWindow
{
    readonly DispatcherTimer saveCuts=new(){Interval=TimeSpan.FromMilliseconds(320)};
    CutProfile? lastSaved;
    bool restoringCuts, pendingMigration;
    string CaptureSettingsPath=>liveSettingsPath??PanelWindow.SettingsFile;
    internal CutProfile CurrentCuts()=>new(Options,LayoutMode.SelectedIndex,Fast.IsChecked==true,Cache.IsChecked==true,effect);

    void InitializeCuts()
    {
        var profile=CutProfile.Load(CaptureSettingsPath,out var warning);
        SetCuts(profile);
        lastSaved=CurrentCuts();
        pendingMigration=warning==null&&!File.Exists(CutProfile.FileFor(CaptureSettingsPath));
        if(warning!=null)StatusText(warning);
        saveCuts.Tick+=(_,_)=>FlushCuts();
        foreach(var box in new[]{Audio,Coords,Tail,Fast,Cache}){
            box.Checked+=(_,_)=>CutsChanged();
            box.Unchecked+=(_,_)=>CutsChanged();
        }
    }
    void SetCuts(CutProfile p)
    {
        restoringCuts=true;
        var rules=p.Rules;
        Score.Value=Math.Round(rules.Threshold*100);Radius.Value=rules.Radius;
        Pad.Value=rules.Pad;Minimum.Value=rules.Minimum;MenuSeconds.Value=Math.Round(rules.MenuSeconds,1);
        Audio.IsChecked=rules.UseAudio;Coords.IsChecked=rules.UseCoords;Tail.IsChecked=rules.Tail;
        LayoutMode.SelectedIndex=p.Layout;Fast.IsChecked=p.Fast;Cache.IsChecked=p.Cache;
        SetSample(p.Effect);
        restoringCuts=false;
        Labels();CutsChanged();
    }
    void CutsChanged()
    {
        if(restoringCuts||lastSaved==null)return;
        Labels();
        recorder?.UpdateCutSummary();
        saveCuts.Stop();saveCuts.Start();
    }
    internal bool FlushCuts()
    {
        saveCuts.Stop();
        var profile=CurrentCuts();
        if(!pendingMigration&&lastSaved==profile)return true;
        try{
            profile.Save(CaptureSettingsPath);lastSaved=profile;pendingMigration=false;return true;
        }catch(Exception e)when(e is IOException or UnauthorizedAccessException){
            CutNotice("剪辑参数仅本次生效，无法写入设置文件。"+e.Message);
            return false;
        }
    }
    void CutNotice(string text)
    {
        if(InLive&&recorder!=null)recorder.Status.Text=text;
        else StatusText(text);
    }
    void SetSample(SaveSample? sample)
    {
        effect=sample;
        EffectName.Text=sample?.Name??"内置存档音";
        EffectName.ToolTip=sample==null?null:sample.Name+"　·　仅用于识别，已提取声音特征";
        UseBuiltIn.Visibility=sample==null?Visibility.Collapsed:Visibility.Visible;
        CutsChanged();
    }
    internal async Task LoadSample(string path)
    {
        if(Busy||recorder?.IsRecording==true)return;
        loadingSample=true;
        SetUI();
        CutNotice("正在提取存档音效特征…");
        try{
            var sample=await Task.Run(()=>Media.LoadSaveSample(path,default));
            SetSample(sample);
            if(FlushCuts())CutNotice("已保存存档音效「"+sample.Name+"」，导入和实时剪辑共用。");
        }catch(Exception e){CutNotice("未更换存档音效。"+e.Message);}
        finally{
            loadingSample=false;SetUI();
            if(closing)Close();
        }
    }
    bool loadingSample;
}
