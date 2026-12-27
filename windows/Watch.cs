using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace SpikeCut;
public partial class MainWindow
{
    readonly PreviewPool pool=new();
    MediaElement? watch;
    bool watching=>watch!=null;
    bool watchReady,watchRunning,movingHead,dragWasPlaying;
    int currentPart=-1,cueIndex=-1,singlePart=-1;
    double cursor;
    record Part(int Row,Cut Clip,double Start,double Length);
    Part[] timeline=[];
    EffectFinder.Hit[] markers=[];
    double WatchRate=>prefs.Rate>0?prefs.Rate:movies[0].Fps;
    int PartAt(double t)=>Math.Max(0,Array.FindLastIndex(timeline,p=>p.Start<=t+.000001));
    async Task WatchMix(bool fromStart,int singleRow=-1)
    {
        if(Busy || movies.Length==0 || !prefs.Remix)return;
        if(watching){
            singlePart=-1;
            if(singleRow>=0){
                int i=Array.FindIndex(timeline,p=>p.Row==singleRow);
                if(i<0)return;
                MoveHead(timeline[i].Start);
                singlePart=i;
            }else if(fromStart)MoveHead(0);
            RunWatch(true);return;
        }
        var selected=clips.Where(c=>c.Keep).ToList();
        if(selected.Count==0){StatusText("请先勾选要检查的片段。");return;}
        double offset=0;
        var parts=new List<Part>();
        for(int i=0;i<clips.Count;i++){
            if(!clips[i].Keep)continue;
            double len=Media.TakeLength(clips[i],WatchRate);
            parts.Add(new(i,clips[i],offset,len));offset+=len;
        }
        var at=SequenceStart(clips,source,Seek.Value);
        var part=parts.First(x=>x.Row==(singleRow>=0?singleRow:at.Row));
        double start=fromStart?0:part.Start;
        if(singleRow<0 && !fromStart)
            start+=Math.Min(at.Time-part.Clip.Start,Math.Max(0,part.Length-1/WatchRate));
        var snapshot=movies;var options=prefs;
        PreviewPool.MovieMix? ready=null;
        await Work(async ct=>{
            StatusText("正在准备重配预览，可随时取消…");
            var built=await Task.Run(()=>pool.Prepare(snapshot,selected,options,Report,ct),ct);
            ct.ThrowIfCancellationRequested();ready=built;
        });
        if(ready==null || !IsVisible || closing || !ReferenceEquals(snapshot,movies))return;
        timeline=parts.ToArray();
        markers=ready.Track.Events.Where(h=>h.Kind==EffectFinder.Save?prefs.SaveVolume>0:prefs.JumpVolume>0).ToArray();
        currentPart=cueIndex=-1;
        watch=new MediaElement{LoadedBehavior=MediaState.Manual,UnloadedBehavior=MediaState.Close,
            Stretch=Stretch.Uniform,ScrubbingEnabled=true,Volume=Player.Volume};
        watch.MediaOpened+=WatchOpened;watch.MediaEnded+=WatchEnd;watch.MediaFailed+=WatchFailed;
        Player.Pause();Player.IsMuted=true;
        MixViewport.Child=watch;MixViewport.Visibility=MixDeck.Visibility=Visibility.Visible;
        EditControls.Visibility=Visibility.Collapsed;
        movingHead=true;MixSeek.Maximum=offset;movingHead=false;
        NextCue.IsEnabled=LastCue.IsEnabled=markers.Length>0;
        MoveHead(start);
        if(singleRow>=0)singlePart=currentPart;
        PlotMix();SetUI();
        StatusText("正在打开重配预览…");
        watch.Source=new Uri(ready.Path);watch.Pause();RunWatch(true);
    }
    async void WatchOpened(object sender,RoutedEventArgs e)
    {
        if(sender!=watch)return;
        var player=watch!;
        // Let WPF complete the first pause before seeking. No audio until the seek settles.
        await Task.Delay(65);
        for(int i=0;i<5;i++){
            if(player!=watch)return;
            double t=cursor;
            player.IsMuted=true;
            if(watchRunning)player.Play();else player.Pause();
            player.Position=TimeSpan.FromSeconds(t);
            await Task.Delay(80+i*40);
            if(player!=watch)return;
            if(t!=cursor){i=-1;continue;}
            double diff=player.Position.TotalSeconds-t;
            if(diff<-.08 || diff>(watchRunning ? .55 : .15)){
                if(i<4)continue;
                LeaveWatch(true);StatusText("无法定位到这个切点，请重新选择起播位置。");return;
            }
            watchReady=true;
            RunWatch(watchRunning);
            player.IsMuted=false;
            StatusText($"重配预览　·　{timeline.Length} 段　·　跳跃 {markers.Count(h=>h.Kind!=EffectFinder.Save)} 次　·　存档 {markers.Count(h=>h.Kind==EffectFinder.Save)} 次");
            return;
        }
    }
    void WatchFailed(object? sender,ExceptionRoutedEventArgs e)
    {
        if(sender!=watch)return;
        LeaveWatch(true);StatusText("系统播放器无法打开重配预览。请检查视频解码支持或重新生成预览。");
    }
    void WatchEnd(object sender,RoutedEventArgs e)
    {
        if(sender!=watch || !watchReady)return;
        if(singlePart>=0){FinishMixPart();return;}
        RunWatch(false);DisplayTime(MixSeek.Maximum);
    }
    void TickMix(double time)
    {
        if(singlePart>=0){
            var part=timeline[singlePart];
            if(time>=part.Start+part.Length-.015){FinishMixPart();return;}
        }
        DisplayTime(time);
    }
    void FinishMixPart()
    {
        var index=singlePart;
        singlePart=-1;
        var part=timeline[index];
        var end=part.Start+part.Length;
        RunWatch(false);
        watch!.Position=TimeSpan.FromSeconds(Math.Max(part.Start,end-1/WatchRate));
        DisplayTime(end,index);
    }
    void RunWatch(bool run)
    {
        if(watch==null)return;
        if(run && cursor>=MixSeek.Maximum-.001)MoveHead(0);
        watchRunning=run;MixPlay.Content=run?"\uE769":"\uE768";
        if(!watchReady)return;
        if(run){
            watch.Play();
            watch.Position=TimeSpan.FromSeconds(cursor);
        }else watch.Pause();
    }
    void DisplayTime(double t,int? holdPart=null)
    {
        cursor=Math.Clamp(t,0,MixSeek.Maximum);
        movingHead=true;MixSeek.Value=cursor;movingHead=false;
        MixTime.Text=$"{Cut.Stamp(cursor)} / {Cut.Stamp(MixSeek.Maximum)}";
        int i=holdPart??PartAt(cursor);
        if(i!=currentPart){
            currentPart=i;var part=timeline[i];
            MixPart.Text=$"片段 {i+1} / {timeline.Length}";
            updating=true;Rows.SelectedIndex=part.Row;Rows.ScrollIntoView(part.Clip);updating=false;
            PlotMix();
        }
        int j=Array.FindLastIndex(markers,m=>m.Time<=cursor+.005);
        var cue=j<0?null:markers[j];
        MixCue.Text=cue==null || cursor-cue.Time>.48?"":cue.Kind switch{2=>"二段跳",3=>"蹬墙跳",4=>"存档",_=>"跳跃"};
    }
    void MoveHead(double value)
    {
        if(watch==null)return;
        singlePart=cueIndex=-1;
        DisplayTime(value);
        if(watchReady)watch.Position=TimeSpan.FromSeconds(cursor);
    }
    void DragMix(object sender,MouseButtonEventArgs e)
    {
        dragWasPlaying=watchRunning;RunWatch(false);
    }
    void DropMix(object sender,MouseEventArgs e)
    {
        if(dragWasPlaying && watching)RunWatch(true);
        dragWasPlaying=false;
    }
    void SeekMix(object sender,RoutedPropertyChangedEventArgs<double> e)
    {
        if(watching && !movingHead)MoveHead(e.NewValue);
    }
    void RestartMix(object sender,RoutedEventArgs e){MoveHead(0);RunWatch(true);}
    void ReplayCue(object sender,RoutedEventArgs e)
    {
        if(!watching || markers.Length==0)return;
        bool next=sender==NextCue;
        bool recent=cueIndex>=0 && cursor<=markers[cueIndex].Time+.35;
        int i=recent ? cueIndex+(next?1:-1) : next ?
            Array.FindIndex(markers,h=>h.Time>cursor+.02) : Array.FindLastIndex(markers,h=>h.Time<cursor-.02);
        if(i<0)i=next && !recent?0:markers.Length-1;
        if(i>=markers.Length)i=0;
        ReplayAt(i);
    }
    int FindMarker(Point pt)
    {
        if(!watching || MixMarkers.ActualWidth<1)return -1;
        int best=-1;double distance=80;
        for(int i=0;i<markers.Length;i++){
            var m=markers[i];
            double x=m.Time*MixMarkers.ActualWidth/MixSeek.Maximum-pt.X;
            double y=(m.Kind==EffectFinder.Save?8:16)-pt.Y;
            double score=x*x+y*y;
            if(score<distance){distance=score;best=i;}
        }
        return best;
    }
    void InspectMarker(object sender,MouseEventArgs e)
    {
        var at=e.GetPosition(MixMarkers);int i=FindMarker(at);
        if(i<0){HideMarker(sender,e);return;}
        MarkerZone.Cursor=Cursors.Hand;
        MarkerText.Text=$"{(markers[i].Kind==EffectFinder.Save?"存档":"跳跃")}   {Cut.Stamp(markers[i].Time)}   ·   点击回放";
        MarkerTip.Visibility=Visibility.Visible;
        MarkerTip.Measure(new Size(double.PositiveInfinity,double.PositiveInfinity));
        double w=MarkerTip.DesiredSize.Width;
        Canvas.SetLeft(MarkerTip,Math.Clamp(7+at.X-w/2,0,Math.Max(0,MixMarkers.ActualWidth+14-w)));
    }
    void HideMarker(object sender,MouseEventArgs e){MarkerZone.Cursor=Cursors.Arrow;MarkerTip.Visibility=Visibility.Collapsed;}
    void ClickMarker(object sender,MouseButtonEventArgs e)
    {
        var pt=e.GetPosition(MixMarkers);int i=FindMarker(pt);
        if(i>=0)ReplayAt(i);
        else if(MixMarkers.ActualWidth>0)MoveHead(pt.X*MixSeek.Maximum/MixMarkers.ActualWidth);
        e.Handled=true;
    }
    void ReplayAt(int i)
    {
        var hit=markers[i];MoveHead(Math.Max(0,hit.Time-.55));cueIndex=i;RunWatch(true);
        StatusText($"音效 {i+1} / {markers.Length}　·　{(hit.Kind==EffectFinder.Save?"存档":"跳跃")}　·　{TimeSpan.FromSeconds(hit.Time):hh\\:mm\\:ss\\.fff}");
    }
    void PlotMix(object? sender=null,SizeChangedEventArgs? e=null)
    {
        if(!watching || timeline.Length==0 || MixMarkers.ActualWidth<1)return;
        MixMarkers.Children.Clear();
        double unit=MixMarkers.ActualWidth/MixSeek.Maximum;
        foreach(var part in timeline){
            var rect=new Rectangle{Height=8,Width=Math.Max(1,part.Length*unit-1),RadiusX=2,RadiusY=2,
                Fill=part==timeline[currentPart]?Accent:Palette.Get("Dim"),Opacity=part==timeline[currentPart] ? .9 : .3};
            Canvas.SetLeft(rect,unit*part.Start);Canvas.SetTop(rect,22);MixMarkers.Children.Add(rect);
        }
        foreach(bool save in new[]{false,true}){
            var geo=new GeometryGroup{FillRule=FillRule.Nonzero};
            double prev=-10;
            foreach(var m in markers){
                if((m.Kind==EffectFinder.Save)!=save)continue;
                double x=unit*m.Time;if(x-prev<2)continue;prev=x;
                if(save)geo.Children.Add(new RectangleGeometry(new Rect(x-3,5,6,6),.4,.4,new RotateTransform(45,x,8)));
                else geo.Children.Add(new EllipseGeometry(new Point(x,16),2.3,2.3));
            }
            geo.Freeze();
            MixMarkers.Children.Add(new System.Windows.Shapes.Path{Data=geo,Fill=save?Accent:Ready});
        }
    }
    void ReturnToSource(object sender,RoutedEventArgs e)=>LeaveWatch(true);
    void LeaveWatch(bool locate)
    {
        if(watch==null)return;
        var player=watch;watch=null;watchReady=watchRunning=dragWasPlaying=false;
        player.MediaOpened-=WatchOpened;player.MediaEnded-=WatchEnd;player.MediaFailed-=WatchFailed;
        player.Close();MixViewport.Child=null;
        MixDeck.Visibility=MixViewport.Visibility=Visibility.Collapsed;
        EditControls.Visibility=Visibility.Visible;
        Player.IsMuted=false;
        if(locate && currentPart>=0){
            var part=timeline[currentPart];var c=part.Clip;
            FocusSource(c.Source,Math.Clamp(c.Start+cursor-part.Start,c.Start,c.End));
            StatusText("已回到原片对应位置，可调整切点。");
        }
        singlePart=-1;timeline=[];markers=[];MarkerTip.Visibility=Visibility.Collapsed;MixMarkers.Children.Clear();SetUI();
    }
}
