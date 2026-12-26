using SpikeCut;

static void Check(bool ok,string what)
{
    if (!ok) throw new Exception(what);
    Console.WriteLine("PASS " + what);
}

var run=Enumerable.Range(0,180).Select(i=>new Sample(1, i/30d, 12)).ToList();
var noTail=new Settings(Tail:false);
var sorted=Planner.Build(run,[.1,2,4],noTail);
var shuffled=Planner.Build(run,[4,.1,2],noTail);
Check(sorted.Clips.Count==1 && sorted.Clips.SequenceEqual(shuffled.Clips),"unordered saves");
Check(Planner.Build(run,[.1],noTail).Clips.Count==0,"same-position save");
Check(Planner.Build(run,[2],noTail with {UseAudio=false}).Clips.Count==0,"audio disabled");
Check(Planner.Build(run,[],reviewTail:true).Clips is [{Keep:false,Review:true}],"unconfirmed tail");
Check(Cut.Stamp(90123)=="25:02:03.0","long timeline");
Check(Reader.Read(new byte[Reader.Size]).Count==-1,"empty HUD");
Check(EffectFinder.Find(new MemoryStream(new byte[48000]),1,default).Count==0,"no effects in silence");
Check(Sound.Find(new MemoryStream(new byte[24000]),default).Count==0,"no saves in silence");
Check(EffectFinder.Playback(EffectFinder.Save).All(x => float.IsFinite(x) && Math.Abs(x)<1),"effect amplitude");
try {
    new ExportPreferences {Pattern="CON"}.FileName("clip.mp4",false,DateTime.Now);
    throw new Exception("reserved file name allowed");
} catch(InvalidDataException) {Console.WriteLine("PASS reserved file name");}
