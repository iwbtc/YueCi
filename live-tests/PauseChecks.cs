using System.IO;
using SpikeCut;

static class PauseChecks
{
 public static void Run(string dir, Action<bool,string> check){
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
  foreach(int rate in new[]{30,50,60}){
   string file=Path.Combine(dir,$"gap-{rate}.mkv");
   Media.Command(["-f","lavfi","-i",$"color=size=128x80:rate={rate}:d=2","-vf",
    "setpts='PTS+if(gte(T,1),45/TB,0)',"+CaptureClock.Filter(rate),"-c:v","libx264","-preset","ultrafast",file],default);
   var v=Media.Probe(file,default);
   check(Math.Abs(v.Seconds-2)<.04,$"{rate} fps menu pause avoids 45s of duplicate frames");
  }
 }
}
