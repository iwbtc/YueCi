using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;

namespace SpikeCut;

public partial class MainWindow
{
    // Selection also changes during import, timeline edits and playback. Only an
    // explicit click should start a clip, including a click on the current row.
    void ClickClip(object sender,MouseButtonEventArgs e)
    {
        if(Busy || InLive || e.OriginalSource is not DependencyObject node)return;
        while(node!=null && node!=Rows){
            if(node is ButtonBase)return;
            if(node is ListBoxItem item){
                int index=Rows.ItemContainerGenerator.IndexFromContainer(item);
                if(index<0)return;
                e.Handled=true;
                PlayClip(index);
                item.Focus();
                return;
            }
            node=node is Visual ? VisualTreeHelper.GetParent(node) : LogicalTreeHelper.GetParent(node);
        }
    }

    // Find the retained interval at the playhead or the next one in file order.
    // Gaps and unchecked rows never rewind to a stale list selection.
    internal static (int Row,double Time) SequenceStart(IReadOnlyList<Cut> clips,int source,double time)
    {
        int first=-1;
        for(int i=0;i<clips.Count;i++){
            var c=clips[i];
            if(!c.Keep)continue;
            if(first<0)first=i;
            if(c.Source>source)return (i,c.Start);
            if(c.Source==source && time<c.End)return (i,Math.Max(c.Start,time));
        }
        return first<0 ? (-1,0) : (first,clips[first].Start);
    }

    void SelectPlaybackRow(int index)
    {
        updating=true;
        try{
            Rows.SelectedIndex=index;
            Rows.ScrollIntoView(clips[index]);
        }finally{updating=false;}
    }

    internal void PlayClip(int index)
    {
        if(Busy || InLive || index<0 || index>=clips.Count)return;
        var c=clips[index];
        Pause();
        if(prefs.Remix && c.Keep){
            SelectPlaybackRow(index);
            // Keep the source player lined up even if preparing the mix is cancelled.
            if(!watching)FocusSource(c.Source,c.Start);
            _=WatchMix(false,index);
            return;
        }
        LeaveWatch(false);
        PlaySource(index,c.Start);
        if(prefs.Remix)StatusText("未勾选的片段仅预览原片，不会加入成片。");
    }

    void PlaySource(int index,double time)
    {
        SelectPlaybackRow(index);
        FocusSource(clips[index].Source,time);
        preview=index;
        Start();
    }

    void PlaySequence(object sender,RoutedEventArgs e)
    {
        if(Busy || InLive || video==null)return;
        if(prefs.Remix){_=WatchMix(false);return;}
        var start=SequenceStart(clips,source,Seek.Value);
        if(start.Row<0)return;
        Pause();
        sequence=true;
        PlaySource(start.Row,start.Time);
    }

    void FinishPreview()
    {
        if(preview<0 || preview>=clips.Count){Pause();return;}
        if(sequence){
            int next=clips.FindIndex(preview+1,c=>c.Keep);
            if(next>=0){PlaySource(next,clips[next].Start);return;}
        }
        var clip=clips[preview];
        Pause();
        // Keep the logical head on the cut for "continue", with the last frame
        // of the requested clip still visible rather than the next attempt.
        Jump(clip.End);
        if(!opening && video!=null)
            Player.Position=TimeSpan.FromSeconds(Math.Max(clip.Start,clip.End-1/video.Fps));
    }
}
