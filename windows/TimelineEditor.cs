using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace SpikeCut;

public partial class MainWindow
{
    const double ShortestEdit=.08;
    // Undo stores cut decisions, never movie data. Retain source and playhead across files.
    record EditState(Cut[] Cuts,int Row,int Source,double Time,long Revision);
    readonly List<EditState> undo=[],redo=[];
    long revision,savedRevision,lastRevision;
    bool CanEdit => video!=null && !Busy && !watching && !InLive;
    bool SelectedCut => Rows.SelectedItem is Cut c && c.Source==source;
    void ClearEdits()
    {
        undo.Clear();redo.Clear();revision=savedRevision=lastRevision=0;
        dirty=false;Track.ResetView();
    }
    void TimelineButtons()
    {
        bool editable=CanEdit,selected=editable&&SelectedCut;
        InMark.IsEnabled=OutMark.IsEnabled=DeleteCut.IsEnabled=selected;
        UndoEdit.IsEnabled=editable&&undo.Count>0;RedoEdit.IsEnabled=editable&&redo.Count>0;
        Add.IsEnabled=Track.IsEnabled=editable;
        SplitCut.IsEnabled=editable&&clips.Count!=0;
        ZoomIn.IsEnabled=editable&&Track.CanZoom;
        FitAll.IsEnabled=ZoomOut.IsEnabled=editable&&Track.Zoomed;
        FitAll.Content=Track.Zoomed?$"{Track.Scale:0.#}×":"全览";
    }
    void FitTimeline(object sender,SizeChangedEventArgs e)
    {
        var w=e.NewSize.Width;
        Details.Visibility=w>=550?Visibility.Visible:Visibility.Collapsed;
        StartLabel.Visibility=EndLabel.Visibility=w>=535?Visibility.Visible:Visibility.Collapsed;
        SplitLabel.Visibility=DeleteLabel.Visibility=w>=630?Visibility.Visible:Visibility.Collapsed;
    }
    EditState Snapshot()=>new(clips.Select(c=>c with{}).ToArray(),Rows.SelectedIndex,source,Seek.Value,revision);
    void Remember(EditState before)
    {
        if(undo.Count>=50)undo.RemoveAt(0);
        undo.Add(before);redo.Clear();revision=++lastRevision;dirty=true;
    }
    void RestoreList(int selected,int file,double time)
    {
        Pause();
        updating=true;
        try{
            Rows.ItemsSource=null;Rows.ItemsSource=clips;Rows.SelectedIndex=selected;
            if(selected>=0)Rows.ScrollIntoView(clips[selected]);
        }finally{updating=false;}
        EmptyState.Visibility=clips.Count==0?Visibility.Visible:Visibility.Collapsed;
        if(clips.Count==0){
            EmptyHeading.Text="没有保留片段";
            Empty.Text="可在时间轴补片段，或按 Ctrl + Z 撤销。";
        }
        FocusSource(file,time);Summarize();
    }
    void StepHistory(bool back)
    {
        if(!CanEdit||Track.IsMouseCaptured)return;
        var stack=back?undo:redo;
        if(stack.Count==0)return;
        (back?redo:undo).Add(Snapshot());
        var state=stack[^1];stack.RemoveAt(stack.Count-1);
        clips=state.Cuts.ToList();revision=state.Revision;dirty=revision!=savedRevision;
        RestoreList(state.Row,state.Source,state.Time);
        StatusText(back?"已撤销上一步剪辑。":"已重做剪辑。");
    }
    void UndoClick(object sender,RoutedEventArgs e)=>StepHistory(true);
    void RedoClick(object sender,RoutedEventArgs e)=>StepHistory(false);
    void KeepClick(object sender,RoutedEventArgs e)
    {
        if(sender is not CheckBox {DataContext:Cut c}||Busy)return;
        LeaveWatch(true);Pause();
        int i=clips.FindIndex(x=>ReferenceEquals(x,c));if(i<0)return;
        var previous=Snapshot();
        // The two-way checkbox binding ran before Click.
        previous.Cuts[i].Keep=!c.Keep;
        Remember(previous);Summarize();
    }
    void DeleteClick(object sender,RoutedEventArgs e)
    {
        if(!CanEdit||!SelectedCut||Track.IsMouseCaptured)return;
        int i=Rows.SelectedIndex;
        Remember(Snapshot());clips.RemoveAt(i);
        int next=i<clips.Count&&clips[i].Source==source?i:
            i>0&&clips[i-1].Source==source?i-1:-1;
        RestoreList(next,source,Seek.Value);
        StatusText($"已移除片段 {i+1}，原视频保留。按 Ctrl + Z 撤销。");
    }
    double FrameTime(double t)=>Math.Clamp(Math.Round(t*video!.Fps)/video.Fps,0,video.Seconds);
    void SplitClick(object sender,RoutedEventArgs e)
    {
        if(!CanEdit)return;
        double t=FrameTime(Seek.Value);
        int i=IndexAt(t);
        if(i<0 || t-clips[i].Start<ShortestEdit-1e-7 || clips[i].End-t<ShortestEdit-1e-7){
            StatusText("请将播放头移入片段内，两侧都要保留至少 0.08 秒。");return;
        }
        var c=clips[i];Remember(Snapshot());
        clips[i]=c with{End=t};clips.Insert(i+1,c with{Start=t});
        RestoreList(i+1,source,t);
        StatusText("已在播放头处分割，可分别拖动两段的边缘。");
    }
    void AddClick(object s,RoutedEventArgs e)
    {
        if(!CanEdit)return;
        double pos=Seek.Value;
        int i=clips.TakeWhile(c=>c.Source<source||c.Source==source&&c.Start<=pos).Count();
        double end=Math.Min(pos+3,i<clips.Count&&clips[i].Source==source?clips[i].Start:Seek.Maximum);
        if(i>0&&clips[i-1].Source==source&&clips[i-1].End>pos||end-pos<ShortestEdit){
            StatusText("请将播放头移到时间轴的空白处。");return;
        }
        Remember(Snapshot());
        clips.Insert(i,new(pos,end,"手动补入"){Source=source,Multi=movies.Length>1});
        RestoreList(i,source,pos);StatusText("已补入片段，拖动两端可调整长度。");
    }
    void TrimStart(object s,RoutedEventArgs e)=>Trim(true);
    void TrimEnd(object s,RoutedEventArgs e)=>Trim(false);
    Cut? EditedEdge(int i,bool left,double time,bool clamp)
    {
        var c=clips[i];
        double lo=left?(i>0&&clips[i-1].Source==source?clips[i-1].End:0):c.Start+ShortestEdit;
        double hi=left?c.End-ShortestEdit:(i+1<clips.Count&&clips[i+1].Source==source?clips[i+1].Start:video!.Seconds);
        if(lo>hi||!clamp&&(time<lo-1e-7||time>hi+1e-7))return null;
        double t=Math.Clamp(time,lo,hi);
        return left?c with{Start=t}:c with{End=t};
    }
    void Trim(bool left)
    {
        if(!CanEdit||!SelectedCut||Track.IsMouseCaptured)return;
        int i=Rows.SelectedIndex;
        var next=EditedEdge(i,left,Seek.Value,false);
        if(next==null){StatusText("切点超出范围，请避开相邻片段，并保留至少 0.08 秒。");return;}
        CommitTrim(i,next,Snapshot(),left);
    }
    void CommitTrim(int i,Cut next,EditState before,bool left)
    {
        if(clips[i]==next)return;
        Remember(before);clips[i]=next;
        RestoreList(i,source,left?next.Start:next.End);
        StatusText($"已调整片段 {i+1}　·　{next.Length:0.00} 秒　·　Ctrl + Z 撤销");
    }
    bool TimelineKey(KeyEventArgs e)
    {
        if(!CanEdit)return false;
        if(Keyboard.Modifiers==ModifierKeys.Control && e.Key is Key.Z or Key.Y){
            StepHistory(e.Key==Key.Z);return true;
        }
        if(Keyboard.Modifiers!=ModifierKeys.None || e.OriginalSource is TextBox || Params.IsKeyboardFocusWithin)return false;
        if(e.Key==Key.Delete){if(!e.IsRepeat)DeleteClick(this,e);return true;}
        if(e.Key==Key.S){if(!e.IsRepeat)SplitClick(this,e);return true;}
        return false;
    }
    void DrawTrack(object? sender=null,SizeChangedEventArgs? e=null)
    {
        if(Track==null)return;
        Track.Load(movie:video,file:source,cuts:clips,selected:Rows.SelectedIndex,at:Seek.Value);
        if(IsInitialized)TimelineButtons();
    }
    int IndexAt(double time)=>clips.FindIndex(c=>c.Source==source&&c.Start<=time&&time<c.End);
    void ChangeZoom(double factor,double x)
    {
        if(!CanEdit||Track.IsMouseCaptured)return;
        Track.ChangeZoom(factor,x);TimelineButtons();TimeHint.Visibility=Visibility.Collapsed;
    }
    void ZoomOutClick(object s,RoutedEventArgs e)=>ChangeZoom(.5,Track.ScreenX(Seek.Value));
    void ZoomInClick(object s,RoutedEventArgs e)=>ChangeZoom(2,Track.ScreenX(Seek.Value));
    void FitAllClick(object s,RoutedEventArgs e)=>ChangeZoom(0,0);
    void TimelineWheel(object s,MouseWheelEventArgs e){
        ChangeZoom(e.Delta>0?1.6:1/1.6,e.GetPosition(Track).X);e.Handled=true;
    }

    record DragEdit(int Row,bool Left,Point Down,EditState Before);
    DragEdit? dragEdit;
    Cut? pendingCut;
    bool scrubbing;
    void TimelineDown(object s,MouseButtonEventArgs e)
    {
        if(!CanEdit||Track.IsMouseCaptured)return;
        Track.Focus();e.Handled=true;
        var p=e.GetPosition(Track);
        int row=IndexAt(Track.TimeAt(p.X));
        if(e.ClickCount==2&&row>=0){
            Track.FrameClip(clips[row]);TimelineButtons();return;
        }
        if(Track.CaptureMouse())BeginDrag(p);
    }
    void SelectOnTrack(int row)
    {
        if(row>=0)SelectPlaybackRow(row);
        else{
            updating=true;
            try{Rows.SelectedIndex=-1;}
            finally{updating=false;}
        }
        DrawTrack();
    }
    internal void BeginDrag(Point p)
    {
        if(!CanEdit)return;
        Pause();
        double t=Track.TimeAt(p.X);
        var (row,edge)=Track.Hit(p);
        // Keep the ruler available to position the head for Set In / Set Out.
        // Clicking an empty part of the clip lane clears the deletion target.
        if(Track.InLane(p))SelectOnTrack(row);
        if(row>=0){
            if(edge!=0){
                dragEdit=new(row,edge<0,p,Snapshot());Track.Cursor=Cursors.SizeWE;
                return;
            }
        }
        scrubbing=true;Jump(t);
    }
    internal void MoveDrag(Point p)
    {
        if(dragEdit is { } d){
            if(pendingCut==null&&Math.Abs(p.X-d.Down.X)<2)return;
            var c=clips[d.Row];
            var t=(d.Left?c.Start:c.End)+(p.X-d.Down.X)*Track.SecondsPerPixel;
            var next=EditedEdge(d.Row,d.Left,FrameTime(t),true);
            if(next==null)return;
            pendingCut=next;
            Track.Preview(next);
            double boundary=d.Left?next.Start:next.End;
            Jump(boundary);
            ShowHint(p.X,$"{(d.Left?"起点":"终点")}  {ExactTime(boundary)}   ·   {next.Length:0.00} 秒");
        }else if(scrubbing)Jump(Track.TimeAt(p.X));
    }
    static string ExactTime(double time)=>TimeSpan.FromSeconds(time).ToString(time>=3600?@"h\:mm\:ss\.fff":@"mm\:ss\.fff");
    internal void EndDrag(bool commit)
    {
        var d=dragEdit;var next=pendingCut;
        scrubbing=false;dragEdit=null;pendingCut=null;
        if(Track.IsMouseCaptured)Track.ReleaseMouseCapture();
        Track.Preview(null);Track.Cursor=Cursors.Hand;TimeHint.Visibility=Visibility.Collapsed;
        if(d==null||!CanEdit)return;
        if(!commit){Jump(d.Before.Time);return;}
        if(next!=null)CommitTrim(d.Row,next,d.Before,d.Left);
        else Jump(d.Left?clips[d.Row].Start:clips[d.Row].End);
    }
    void TimelineUp(object s,MouseButtonEventArgs e)
    {
        if(!Track.IsMouseCaptured)return;
        MoveDrag(e.GetPosition(Track));EndDrag(true);e.Handled=true;
    }
    void TimelineLost(object s,MouseEventArgs e){
        if(dragEdit!=null||scrubbing)EndDrag(false);
    }
    void TimelineMove(object s,MouseEventArgs e)
    {
        if(!CanEdit)return;
        var p=e.GetPosition(Track);
        if(dragEdit!=null||scrubbing){MoveDrag(p);return;}
        var (row,edge)=Track.Hit(p);
        Track.Cursor=edge==0?Cursors.Hand:Cursors.SizeWE;
        string text=ExactTime(Track.TimeAt(p.X));
        if(row>=0)text+=$"   ·   片段 {row+1}   "+(edge!=0?"拖动调整"+(edge<0?"起点":"终点"):clips[row].Keep?"双击放大 · 右键编辑":"已跳过");
        ShowHint(p.X,text);
    }
    void ShowHint(double x,string text)
    {
        HoverStamp.Text=text;TimeHint.Visibility=Visibility.Visible;
        TimeHint.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));
        double w=TimeHint.DesiredSize.Width;
        Canvas.SetLeft(TimeHint,Math.Clamp(x+7-w/2,0,Math.Max(0,Track.ActualWidth+14-w)));
    }
    void HideTime(object s,MouseEventArgs e){if(dragEdit==null)TimeHint.Visibility=Visibility.Collapsed;}
    void TimelineMenu(object s,MouseButtonEventArgs e)
    {
        if(!CanEdit||Track.IsMouseCaptured)return;
        e.Handled=true;
        var p=e.GetPosition(Track);var (row,_)=Track.Hit(p);
        Pause();SelectOnTrack(row);
        Jump(Track.TimeAt(p.X));HideTime(s,e);
        var menu=new ContextMenu{PlacementTarget=Track};
        void Item(string name,Action callback,bool enabled=true){
            var item=new MenuItem{Header=name,IsEnabled=enabled};
            item.Click+=(_,_)=>callback();menu.Items.Add(item);
        }
        if(row>=0){
            Item("播放此片段",()=>PlayClip(row));
            Item("放大此片段",()=>{Track.FrameClip(clips[row]);TimelineButtons();});
            Item("在这里分割　S",()=>SplitClick(s,e));
            Item("删除此片段　Delete",()=>DeleteClick(s,e));
        }else Item("在这里补片段",()=>AddClick(s,e));
        menu.Items.Add(new Separator());
        Item("撤销　Ctrl + Z",()=>StepHistory(true),undo.Count>0);
        Item("重做　Ctrl + Y",()=>StepHistory(false),redo.Count>0);
        menu.IsOpen=true;
    }
}
