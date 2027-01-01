using System.IO;
using SpikeCut;

static class PauseChecks
{
 public static void Run(string dir, Action<bool,string> check){
  var original=System.Text.Json.JsonSerializer.Deserialize<Options>("{\"Output\":\"local\",\"Fps\":50}")!;
  var graph=CaptureClock.Source((IntPtr)123,original.Fps,original.Cpu,original.Light50);
  check(!original.Light50&&graph.StartsWith("gfxcapture=hwnd=123:max_framerate=300:")&&
    graph.EndsWith("showinfo=checksum=0,fps=50")&&!graph.Contains("hwdownload"),
    "existing 50 fps settings use a faster input with GPU frame selection");
  check(CaptureClock.Source((IntPtr)123,50,false,true).Contains(":max_framerate=144:")&&
    CaptureClock.Source((IntPtr)123,60,false).EndsWith("fps=60")&&
    CaptureClock.Source((IntPtr)123,30,true).EndsWith("fps=30,hwdownload,format=bgra,format=yuv420p")&&
    CaptureClock.InputLimit(30,false)<CaptureClock.InputLimit(50,false,true),
    "lighter capture, 60 fps and CPU transfer retain their encoding rates");
  // One unique luma value per input. A cadence that straddles a 20 ms
  // rounding boundary should not create holds with a fast input stream.
  (int Frames,int Repeats) Cadence(int rate){
   var file=Path.Combine(dir,$"timing-{rate}.crc");
   Media.Command(["-f","lavfi","-i",$"nullsrc=size=24x24:rate={rate}:duration=8,geq=lum='mod(N,220)':cb=128:cr=128",
    "-vf","settb=AVTB,setpts='if(eq(N,0),0,PTS+10000+1000*sin(T*23))',"+CaptureClock.Filter(50),
    "-frames:v","400","-fps_mode","passthrough","-f","framecrc",file],default);
   var crcs=File.ReadLines(file).Where(s=>s.StartsWith("0,")).Select(s=>s.Split(',')[5].Trim()).ToArray();
   return (crcs.Length,crcs.Zip(crcs.Skip(1)).Count(p=>p.First==p.Second));
  }
  var prior=Cadence(50);
  check(prior.Frames==400&&prior.Repeats>0&&Cadence(240)==(400,0)&&Cadence(120)==(400,0),
        "two 200-frame blocks avoid cadence duplicates with both faster input rates");
  long origin=1200000000;
  bool expired=false;
  byte[] Audio(long start,long offset,int length){
   byte val=start==origin?(expired?(byte)0:(byte)11):start==origin+600000000?(byte)22:(byte)33;
   byte[] data=new byte[length*4];Array.Fill(data,val);return data;
  }
  var clock=new CaptureClock(50,4,Audio);
  clock.Observe(" n:   0 pts:     0 pts_time:0",origin);
  clock.Frame(1980000,origin+19800000);
  clock.Hold(origin+31000000);
  expired=true;
  check(clock.Time==1.98,"a long wait freezes the video clock and key position");
  clock.Frame(2000000,origin+620000000);
  clock.Frame(2980000,origin+629800000);
  clock.Frame(3000000,origin+650000000);
  var a=clock.Read(0)!;
  check(a.Length==4*48000*4&&a.Take(384000).All(x=>x==11)&&a.Skip(384000).Take(192000).All(x=>x==22)&&a.Skip(576000).All(x=>x==33),
    "audio before, between and after two pauses, including a 60s hidden window");
  check(clock.Read(1)!.All(x=>x==33),"subsequent blocks stay on the resumed audio clock");
  foreach(var (rate,input) in new[]{(30,30),(50,50),(60,60),(30,60),(50,144),(50,240),(60,240),(100,240),(120,240)}){
   string file=Path.Combine(dir,$"gap-{rate}-{input}.mkv");
   Media.Command(["-f","lavfi","-i",$"color=size=128x80:rate={input}:d=2","-vf",
    "setpts='PTS+if(gte(T,1),45/TB,0)',"+CaptureClock.Filter(rate),"-c:v","libx264","-preset","ultrafast",file],default);
   var v=Media.Probe(file,default);
   check(Math.Abs(v.Seconds-2)<.04,$"{input} to {rate} fps menu pause avoids 45s of duplicate frames");
  }
 }
}
