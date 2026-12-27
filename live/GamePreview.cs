using System.Text.RegularExpressions;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace SpikeCut;

// Mirrors the recorder's window-only input. No desktop fallback, audio or temporary file.
static class GamePreview {
 public static async Task Read(Target game,Action<BitmapSource,int,int> present,CancellationToken ct){
  if(!game.Active)throw new InvalidOperationException("请先还原所选游戏窗口，再读取画面。");
  if(!File.Exists(Media.FF))throw new FileNotFoundException("请将 ffmpeg.exe 放在越刺程序旁。");
  const int w=800,h=500;
  var info=new ProcessStartInfo(Media.FF){CreateNoWindow=true,UseShellExecute=false,RedirectStandardOutput=true,RedirectStandardError=true};
  string graph=$"gfxcapture=hwnd={game.Hwnd}:max_framerate=4:width=-2:height=-2:capture_cursor=0:display_border=1:resize_mode=scale_aspect,"+
   $"hwdownload,format=bgra,showinfo=checksum=0,scale={w}:{h}:flags=fast_bilinear,format=bgra";
  foreach(string arg in new[]{"-nostdin","-hide_banner","-nostats","-filter_complex_threads","1","-filter_complex",graph,
    "-an","-fps_mode","passthrough","-threads","1","-c:v","rawvideo","-pix_fmt","bgra","-f","rawvideo","pipe:1"})info.ArgumentList.Add(arg);
  using var job=new CaptureJob();
  using var proc=new Process{StartInfo=info};
  var size=new TaskCompletionSource<(int,int)>(TaskCreationOptions.RunContinuationsAsynchronously);
  proc.ErrorDataReceived+=(_,e)=>{
   if(size.Task.IsCompleted||e.Data is not string line||!line.Contains("Parsed_showinfo"))return;
   var dims=Regex.Match(line,@"\bs:\s*(\d+)x(\d+)");
   if(dims.Success&&int.TryParse(dims.Groups[1].Value,out int width)&&int.TryParse(dims.Groups[2].Value,out int height)&&width>=2&&height>=2)
    size.TrySetResult((width,height));
  };
  ct.ThrowIfCancellationRequested();
  proc.Start();
  void Stop(){try{if(!proc.HasExited)proc.Kill();}catch{}}
  using var timeout=CancellationTokenSource.CreateLinkedTokenSource(ct);
  using var cancel=timeout.Token.Register(Stop);
  try{
   job.Track(proc);proc.BeginErrorReadLine();
   var pixels=new byte[w*h*4];
   var stream=proc.StandardOutput.BaseStream;
   while(!ct.IsCancellationRequested){
    timeout.CancelAfter(6000);
    await stream.ReadExactlyAsync(pixels,timeout.Token).ConfigureAwait(false);
    var (width,height)=await size.Task.WaitAsync(timeout.Token).ConfigureAwait(false);
    if(!game.Active)throw new InvalidOperationException("游戏窗口已最小化或关闭，预览已停止。");
    // The pipe is always 800 x 500. Give WPF the original display ratio for
    // Uniform previews. The cat editor still sizes its canvas in capture pixels.
    double dpiY=96d*h*width/(w*height);
    var image=BitmapSource.Create(w,h,96,dpiY,PixelFormats.Bgr32,null,pixels,w*4);
    image.Freeze();present(image,width,height);
   }
  }catch(Exception)when(ct.IsCancellationRequested){}
  catch(Exception)when(timeout.IsCancellationRequested){throw new TimeoutException("读取超时，请还原游戏窗口并重试。");}
  catch(EndOfStreamException){throw new InvalidOperationException("没有收到游戏画面，请确认已选中可采集的游戏窗口。");}
  finally{Stop();proc.WaitForExit(1500);}
 }
}
