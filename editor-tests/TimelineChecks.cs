using System.IO;
using System.Reflection;
using System.Windows;
using SpikeCut;

static partial class Program
{
    static void CheckTimeline(string dir,string file,string sample)
    {
        var original=new FileInfo(sample);var before=(original.Length,original.LastWriteTimeUtc);
        var win=new MainWindow(file);
        const BindingFlags flags=BindingFlags.Instance|BindingFlags.NonPublic;
        bool State(string name)=>(bool)typeof(MainWindow).GetField(name,flags)!.GetValue(win)!;
        Cut Item(int row)=>(Cut)win.Rows.Items[row];
        void Drag(double from,double to,bool commit=true){
            var track=win.Track;
            win.BeginDrag(new Point(track.ScreenX(from),32));
            win.MoveDrag(new Point(track.ScreenX(to),32));win.EndDrag(commit);
            Layout(win);
        }
        try{
            ShowOffscreen(win);
            win.UsePreferences(new ExportPreferences{Automatic=false,Height=720,CustomFolder=true,Folder=dir});
            win.Player.Volume=0;
            win.LoadFiles([sample]);
            Until(()=>win.LiveButton.IsEnabled,120);Layout(win);
            Console.WriteLine("Import: "+win.Status.Text);
            Check(win.Rows.Items.Count>=3&&win.EditControls.IsVisible,"Import detects HUD and creates an editable timeline");
            Until(()=>!State("opening"),40);
            Console.WriteLine($"Source preview fallback={win.Fallback.IsVisible}, cover={win.Cover.IsVisible}, time={win.Seek.Value}");
            Console.WriteLine(string.Join(" / ",win.Rows.Items.Cast<Cut>().Select(c=>c.Range)));
            if(win.Seek.Maximum>47){
                var cuts=win.Rows.Items.Cast<Cut>().ToArray();
                var row=Array.FindIndex(cuts,c=>c.Start<=46&&c.End>46);
                if(row>=0){
                    win.Rows.SelectedIndex=row;
                    win.Seek.Value=46;Click(win,win.Sequence);
                    Until(()=>win.Seek.Value>46.25||!State("playing"),20);
                    Check(State("playing")&&win.Rows.SelectedIndex==row,"Continue playing from an actual source position");
                    Click(win,win.Play);
                }
            }
            foreach(var skin in new[]{Skin.Ink,Skin.Summer,Skin.Paper}){
                Switch.Invoke(win,[skin]);
                foreach(var width in new[]{940,1260}){
                    win.Width=width;win.Height=width==940?620:868;Layout(win);
                    var controls=new FrameworkElement[]{win.Play,win.Position,win.Sequence,win.InMark,win.OutMark,win.SplitCut,win.DeleteCut,win.UndoEdit,win.RedoEdit};
                    Check(controls.All(c=>Fits(c,win.TimelinePanel))&&controls.Zip(controls.Skip(1)).All(pair=>
                        Bounds(pair.First,win.TimelinePanel).Right<=Bounds(pair.Second,win.TimelinePanel).Left+1),
                        $"{skin}-{width} tools visible and do not overlap");
                    Save(win.Shell,$"{skin}-{width}-timeline");
                }
            }
            var first=Item(0);var second=Item(1);
            win.Rows.SelectedIndex=1;
            win.Track.FrameClip(second);Layout(win);
            Check(win.Track.Zoomed,"Zoom into a clip");
            var start=second.Start;var end=second.End;
            double delta=Math.Min(.3,second.Length*.2);
            Drag(start,start+delta);
            Check(Item(1).Start>start&&Item(1).End==end&&win.UndoEdit.IsEnabled,"Shorten start with timeline handle");
            var shortened=Item(1).Start;
            Drag(shortened,first.Start);
            Check(Item(1).Start==first.End,"Extend to the previous clip without overlapping");
            Click(win,win.UndoEdit);
            Check(Item(1).Start==shortened&&win.RedoEdit.IsEnabled,"Undo handle drag");
            Click(win,win.RedoEdit);
            Check(Item(1).Start==first.End,"Redo handle drag");
            Click(win,win.UndoEdit);Click(win,win.UndoEdit);
            win.Track.FrameClip(second);Layout(win);
            Drag(end,end-delta,false);
            Check(Item(1)==second,"Cancel in-progress drag");
            Drag(end,end-delta);Check(Item(1).End<end&&Item(1).Start==start,"Trim end with handle");
            Drag(Item(1).End,Item(2).End);
            Check(Item(1).End==Item(2).Start,"Extending the end respects the next boundary");
            Click(win,win.UndoEdit);Click(win,win.UndoEdit);
            win.Seek.Value=(start+end)/2;
            int n=win.Rows.Items.Count;
            Click(win,win.SplitCut);
            Check(win.Rows.Items.Count==n+1&&Item(1).End==Item(2).Start&&Item(1).Start==start&&Item(2).End==end,"Split at cursor without changing duration");
            double seam=win.Track.ScreenX(Item(1).End);
            Check(win.Track.Hit(new Point(seam-2,31))==(1,1)&&win.Track.Hit(new Point(seam+2,31))==(2,-1),
                "Both sides of a shared split boundary are draggable");
            Save(win.Shell,"split");
            Click(win,win.DeleteCut);
            Check(win.Rows.Items.Count==n&&Item(2).Start>=end&&win.Export.IsEnabled,"Remove a clip while keeping the source");
            Click(win,win.UndoEdit);Click(win,win.UndoEdit);Click(win,win.FitAll);
            Check(!win.Track.Zoomed&&Item(1)==second,"Restore original cut and overview");
            if(first.End+.1<second.Start){
                var gap=(first.End+second.Start)*.5;
                win.Seek.Value=gap;
                win.Track.FrameClip(new Cut(first.End,second.Start,""));
                win.BeginDrag(new Point(win.Track.ScreenX(gap),32));win.EndDrag(true);
                Check(win.Rows.SelectedIndex==-1&&!win.DeleteCut.IsEnabled,"Empty lane click clears the delete target");
                win.Rows.SelectedIndex=1;
                Click(win,win.FitAll);
            }
            win.Seek.Value=first.Start;
            Click(win,win.ZoomIn);Check(win.Track.Zoomed,"Zoom-in control");
            Click(win,win.FitAll);
            foreach(var _ in Enumerable.Range(0,n))Click(win,win.DeleteCut);
            Check(win.Rows.Items.Count==0&&!win.Export.IsEnabled&&win.Add.IsEnabled,"Deleting the last cut leaves the source editable");
            win.Seek.Value=0;Click(win,win.Add);
            Check(win.Rows.Items.Count==1&&Item(0).Reason=="手动补入"&&!win.RedoEdit.IsEnabled,"Insert after deleting all clips");
            original.Refresh();
            Check(before==(original.Length,original.LastWriteTimeUtc),"Original media unchanged");
            Check(!win.Fallback.IsVisible&&!win.Cover.IsVisible,"Windows can preview source frames");
            win.PlayClip(0);
            Until(()=>win.Seek.Value>.3||!State("playing"),18);
            Check(win.Seek.Value>.3,"Imported file plays on click");
        }finally{win.Close();}
    }
}
