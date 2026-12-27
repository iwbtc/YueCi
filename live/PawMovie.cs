namespace SpikeCut;
static class PawMovie {
 // Preview, animation frames and the FFmpeg overlay use the same even-pixel rectangle.
 public static (int X,int Y,int W,int H) Layout(int width,int height,int corner,double percent,bool local,double x,double y,int desk){
  int w=2*(int)Math.Round(width*Math.Clamp(percent,5,50)/200);
  double ratio=local?360d/612:248d/420;
  w=Math.Clamp(w,2,Math.Max(2,(int)(height/ratio)&~1));
  int h=Math.Max(2,2*(int)Math.Round(w*ratio/2));
  int dx=width-w,dy=height-h,pad=desk==0?Math.Min(Math.Max(6,height/55),Math.Min(dx,dy)/2):0;
  int left=corner==4?(int)Math.Round(Math.Clamp(x,0,1)*dx):corner is 1 or 3?pad:dx-pad;
  int top=corner==4?(int)Math.Round(Math.Clamp(y,0,1)*dy):corner is 2 or 3?pad:dy-pad;
  return (left&~1,top&~1,w,h);
 }
 static (int X,int Y,int W,int H) Layout(Movie video,PawOptions cfg)
  =>Layout(video.W,video.H,cfg.Corner,cfg.Scale,cfg.Skin!=null,cfg.X,cfg.Y,cfg.Desk);
 static KeyStrip Labels(Movie video,PawOptions cfg){
  var box=Layout(video,cfg);
  return KeyStrip.Arrange(video.W,video.H,2*box.X+box.W<video.W,cfg.LabelMode,cfg.LabelX,cfg.LabelY,cfg.LabelScale);
 }
 public static OverlayParts? Parts(Movie video,PawOptions? cfg){
  if(cfg==null||cfg.LabelMode==KeyStrip.Hidden)return null;
  var box=Layout(video,cfg);var labels=Labels(video,cfg);
  return new(box.W,box.H,labels.W,labels.H,labels.X,labels.Y);
 }
 public static string Position(Movie video,PawOptions? cfg){
  if(cfg==null)return "0:0";
  var box=Layout(video,cfg);
  return $"{box.X}:{box.Y}";
 }
 public static void Write(string file,Movie video,List<Cut> cuts,List<double> starts,PawTrack track,PawOptions cfg,CancellationToken ct){
  Exception? failure=null;
  var worker=new Thread(()=>{
   try{Render(file,video,cuts,starts,track,cfg,ct);}
   catch(Exception ex){failure=ex;}
   finally{System.Windows.Threading.Dispatcher.CurrentDispatcher.InvokeShutdown();}
  }){IsBackground=true};
  worker.SetApartmentState(ApartmentState.STA);worker.Start();worker.Join();
  if(failure!=null)throw new InvalidOperationException("按键猫渲染失败。"+failure.Message,failure);
 }
 static void Render(string file,Movie video,List<Cut> cuts,List<double> starts,PawTrack track,PawOptions cfg,CancellationToken ct){
  // Pack two small images on one clock instead of rendering a transparent full-resolution video.
  var (_,_,cw,ch)=Layout(video,cfg);
  var labels=Labels(video,cfg);
  int w=Math.Max(cw,labels.W),h=ch+labels.H;
  var start=new ProcessStartInfo(Media.FF){CreateNoWindow=true,UseShellExecute=false,RedirectStandardInput=true,RedirectStandardError=true};
  foreach(var a in new[]{"-hide_banner","-loglevel","error","-n","-f","rawvideo","-pix_fmt","bgra","-s",$"{w}x{h}","-framerate",video.Fps.ToString(CultureInfo.InvariantCulture),"-i","pipe:0","-threads","1","-c:v","qtrle","-pix_fmt","argb",file})start.ArgumentList.Add(a);
  using var p=Process.Start(start)!;
  using var reg=ct.Register(()=>{try{if(!p.HasExited)p.Kill();}catch{}});
  var err=p.StandardError.ReadToEndAsync();
  try{
   Dictionary<string,byte[]> cache=[];
   using(var sink=p.StandardInput.BaseStream){
    for(int i=0;i<cuts.Count;i++){
     int n=Math.Max(1,(int)Math.Round(cuts[i].Length*video.Fps));
     foreach(var pose in track.Slice(starts[i],n,video.Fps)){
      ct.ThrowIfCancellationRequested();
      var key=cfg.Skin==null?$"{pose.Left}:{pose.Right}:{pose.Blink}:{pose.Sway}/{string.Join(',',pose.Lit)}":string.Join(',',pose.Lit);
      if(!cache.TryGetValue(key,out var pixels)){
       var image=cfg.Skin?.Draw(pose,cw,ch,cfg.Desk)??PawArt.Draw(pose,cw,ch,cfg.White,cfg.Desk);
       pixels=new byte[w*h*4];image.CopyPixels(pixels,w*4,0);
       if(labels.W>0&&pose.Lit.Length>0)labels.Draw(pose.Lit).CopyPixels(pixels,w*4,ch*w*4);
       for(int j=0;j<pixels.Length;j+=4){
        int alpha=pixels[j+3];if(alpha is 0 or 255)continue;
        for(int k=j;k<j+3;k++)pixels[k]=(byte)Math.Min(255,(pixels[k]*255+alpha/2)/alpha);
       }
       if(cache.Count>=Math.Clamp(32000000/pixels.Length,2,96))cache.Clear();cache.Add(key,pixels);
      }
      sink.Write(pixels);
     }
    }
   }
   p.WaitForExit();if(p.ExitCode!=0)throw new InvalidDataException(err.Result);
  }finally{if(!p.HasExited){p.Kill();p.WaitForExit();}}
 }
}
