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
ResultPanelChecks.Run();
List<Sample> late=[..run,..Enumerable.Repeat(new Sample(2,6,12),9),..Enumerable.Repeat(new Sample(2,6.7,12),32)];
Check(Planner.Build(late,[6.1],noTail).Clips is [{Reason:"极限存档"} lastFlag] && lastFlag.End==179/30d,
    "keep the approach when sound arrives after impact at a new checkpoint");
Check(Planner.Build(late,[6.3],noTail).Clips.Count==0 &&
    Planner.Build(late,[6.1],noTail with {UseAudio=false}).Clips.Count==0,
    "late or disabled audio cannot confirm a flag");
List<Sample> collected=[..run.Select((p,i)=>p with {Item1=(short)(i<140?6:7)}),
    ..Enumerable.Repeat(new Sample(2,6,12,Item1:7),9),..Enumerable.Repeat(new Sample(2,0,12,Item1:7),30)];
Check(Planner.Build(collected,[],noTail).Clips is [{Reason:"收集进度"} coin] && coin.End==147/30d,
    "keep a collectible that survives respawn");
List<Sample> lateCoin=[..run.Select((p,i)=>p with {Item1=(short)(i<178?6:7)}),
    ..Enumerable.Repeat(new Sample(2,6,12,Item1:7),9),..Enumerable.Repeat(new Sample(2,0,12,Item1:7),30)];
Check(Planner.Build(lateCoin,[],noTail).Clips is [{Reason:"收集进度"} finalCoin] && finalCoin.End==179/30d,
    "collectible two frames before death is confirmed after respawn");
var discontinuous=lateCoin.Select((p,i)=>i is 178 or 179 ? p with{Count=9} : p).ToList();
Check(!Planner.Build(discontinuous,[],noTail).Clips.Any(c=>c.Reason=="收集进度"),
    "a cut to another attempt cannot award a last-frame pickup to the previous run");
List<Sample> middleFlag=[..Enumerable.Range(0,44).Select(i=>new Sample(4,15.52+Math.Min(i,24)*.1,i<17?1.2:-1)),
    ..Enumerable.Repeat(new Sample(5,16.87,4.64),2),..Enumerable.Repeat(new Sample(5,17.92,-1),6),
    ..Enumerable.Range(0,60).Select(i=>new Sample(5,17.92+.05*i,2.53))];
Check(Planner.Build(middleFlag,[.8,2.7],noTail).Clips is [{Reason:"存档音 + 坐标"},var apple] &&
    apple.Start==46/30d,"a hidden Y label keeps the middle flag and skips the two impact samples");
Check(Planner.Build(middleFlag,[],noTail).Clips is [{Reason:"复活坐标"}] &&
      Planner.Build(middleFlag,[],noTail with{UseCoords=false}).Clips.Count==0,
    "one readable axis needs the new spawn and obeys the coordinate switch");
List<Sample> button=[..Enumerable.Range(0,90).Select(i=>new Sample(9,19+i*.11,4,Item1:(short)(i<65?2:3))),
    ..Enumerable.Repeat(new Sample(10,29,4,Item1:3),10),..Enumerable.Repeat(new Sample(10,19,4,Item1:3),30)];
Check(Planner.Build(button,[],noTail).Clips is [{Reason:"收集进度",End:>2.7 and <3}],
    "keep moving through the switch beyond the pickup without keeping impact");
List<Sample> shortCoin=[..Enumerable.Range(0,18).Select(i=>new Sample(16,1+i*.1,3,Item1:(short)(i<13?6:7))),
    ..Enumerable.Repeat(new Sample(17,3,3,Item1:7),9),..Enumerable.Repeat(new Sample(17,1,3,Item1:7),30)];
Check(Planner.Build(shortCoin,[],noTail).Clips is [{Reason:"收集进度",End:<.65}],
    "confirmed short coin attempt survives the default minimum");
List<Sample> portal=[..button.Take(90),..Enumerable.Range(0,30).Select(i=>new Sample(9,1.28,i*.13,Item1:3)),
    ..Enumerable.Repeat(new Sample(10,1.28,4,Item1:3),9),..Enumerable.Repeat(new Sample(10,1.28,0,Item1:3),45)];
Check(Planner.Build(portal,[],noTail).Clips is [{Reason:"换房通过",End:>3 and <4}],
    "retain the path past a switch when a portal leads to a new spawn without a fade");
var lostPoint=portal.Select((p,i)=>i is >=78 and <90 ? p with{X=1.2,Y=90.69} : p).ToList();
Check(!Planner.Build(lostPoint,[],noTail).Clips.Any(c=>c.Reason=="换房通过"),
    "a missing decimal point on one axis cannot prove a portal");
Check(Planner.ProgressGaps(button,[new(0,1.5,"存档音"),new(3.5,4,"存档音")]) is [{Reason:"收集进度变化"}] &&
      Planner.ProgressGaps(button,[new(0,2.8,"收集进度"),new(3.5,4,"存档音")]).Count==0,
    "audit a jump in inventory but do not duplicate an included pickup");
List<Sample> missingFlag=[..run,..Enumerable.Repeat(new Sample(2,6,12),9),..Enumerable.Repeat(new Sample(2,4,12),35)];
Check(Planner.ProgressGaps(missingFlag,[new(0,2,"存档音"),new(6.4,7,"存档音")]) is [{Reason:"复活点变化"}] &&
      Planner.ProgressGaps(missingFlag,[new(0,4.2,"存档音"),new(6.4,7,"存档音")]).Count==0,
    "audit a previously reached flag only if it is outside the selected take");
var widescreen=new Movie("",10,2560,1440,50,true,"h264");
Check(Media.HudSize(widescreen,new(0,0,1,widescreen.W/(1.6*widescreen.H)))==(336,540) &&
      Media.HudSize(widescreen,new(0,0,1))==(302,540) &&
      new ExportPreferences{Height=0}.Size(widescreen with{Stretched=true})==(2560,1600),
    "restore compressed 16:10 HUD and original export size without changing native 16:9");
Check(Planner.Build(collected.Select(p=>p.Count==2 ? p with {Item1=6} : p).ToList(),[],noTail).Clips.Count==0 &&
      Planner.Build(collected.Select((p,i)=>i>=141 && i<180 ? p with {Item1=-1} : p).ToList(),[],noTail).Clips.Count==0,
    "lost or unconfirmed collectibles do not keep a failed attempt");
List<Sample> retrace=[..collected.Take(189),..run.Take(147).Select(p=>p with {Count=2,Item1=7}),
    ..Enumerable.Repeat(new Sample(2,146/30d,12,Item1:7),12),..run.Skip(147).Select(p=>p with {Count=2,Item1=7})];
Check(Planner.Build(retrace,[]).Clips is [{Reason:"收集进度"},{Start:>11}],
    "a retraced route joins at the confirmed landing");
Check(Planner.Build(retrace.Select((p,i)=>i>289 && i<330?p with {Y=18}:p).ToList(),[]).Clips is [_,{Start:<7}] &&
    Planner.Build(retrace,[7.5]).Clips is [_,{Start:<7}],
    "preserve a different approach and any save en route");
Check(Reader.Read(new byte[Reader.Size]).Count==-1,"empty HUD");
// A minimal monochrome HUD, including the zero-death clock variant. Move
// the same symbols down to simulate collectible counters appearing mid-level.
static Sample Hud(int counters,bool dead,bool scenery=false,byte level=255,bool labels=true,bool limited=false)
{
    var image=new byte[Reader.Size];
    void Box(int x,int y,int width,int height,byte color=255)
    {
        for(int i=0;i<height;i++)Array.Fill(image,color,(y+i)*Reader.Width+x,width);
    }
    void One(int x,int y,byte ink=255)
    {
        Box(x+8,y+3,2,18,ink); Box(x+4,y+6,4,2,ink); Box(x+6,y+4,2,2,ink);
    }
    int top=counters*50;
    for(int i=0;i<counters;i++)Box(24,i*50+18,28,28,220);
    Box(26,top+20,24,26);
    if(dead)
    {
        Box(29,top+33,4,4,0); Box(44,top+33,4,4,0);
        byte ink=limited?(byte)150:(byte)255;
        One(66,top+20,ink); One(82,top+20,ink);
        if(limited)
        {
            for (int row=3;row<=22;row++) Box(99+(1630-27*row)/100,top+20+row,2,1,ink);
            One(128,top+20,ink);
        }
        if(scenery)One(99,top+20,140);
        top+=50;
    }
    else
    {
        Box(36,top+29,4,4,0); Box(36,top+41,4,4,0);
    }
    One(44,top+71); One(44,top+121); One(60,top+121);
    if (labels)
    {
        for (int i=0;i<13;i++)
        {
            int dx=(7*i+5)/10;
            Box(22+dx,top+76+i,1,1);
            Box(33-dx,top+76+i,1,1);
        }
        Box(27,top+134,1,6);
    }
    if(level<255)for(int i=0;i<image.Length;i++)image[i]=(byte)(image[i]*level/255);
    return Reader.Read(image);
}
foreach(int counters in new[]{0,1,2})
{
    Check(Hud(counters,true)==new Sample(11,1,11),$"death and coordinates below {counters} counters");
    Check(Hud(counters,false)==new Sample(0,1,11),$"clock and coordinates below {counters} counters");
    Check(Hud(counters,true,level:36)==new Sample(-1,-1,-1,36)&&
          Hud(counters,false,level:123)==new Sample(-1,-1,-1,123),$"dim Esc skull and Tab timer below {counters} counters");
}
Check(Hud(2,true,true)==new Sample(11,1,11),"ignore dim shapes behind the death counter");
Check(Hud(2,true,limited:true)==new Sample(11,1,11),"read both digits before a coloured challenge limit");
Check(Hud(1,true,level:36,labels:false).DimLevel==0,"dim icon without coordinates is not menu evidence");
var esc=Hud(1,true,level:36);
var tab=Hud(1,true,level:123);
var blank=new Sample(-1,-1,-1);
List<Sample> Pause(int frames,Sample sample)=>[..run.Take(90),..Enumerable.Repeat(sample,frames),..run.Skip(90)];
bool Continuous(List<Sample> frames,double seconds=2)=>
    Planner.Build(frames,[],new Settings(MenuSeconds:seconds)).Clips is [{Start:0} c] &&
    Math.Abs(c.End-frames.Count/30d)<.001;
var trick=Pause(60,esc);
Check(Continuous(trick)&&!Continuous(trick,0)&&Continuous(trick),"2 s inclusive, disabled, recomputed from untouched samples");
Check(!Continuous(Pause(61,esc))&&Continuous(Pause(61,esc),2.1),"longer pauses follow the selected limit");
Check(Continuous(Pause(150,tab),5)&&!Continuous(Pause(151,tab),5),"maximum menu duration");
Check(Continuous(Pause(20,tab).Select(q=>q.Valid?q with { Count=0 }:q).ToList()),"zero deaths with a clock");
Check(!Continuous(Pause(20,blank))&&Continuous(Pause(8,blank),0),"no bridging black screens beyond ordinary frame dropout tolerance");
List<Sample> sequence=[..run.Take(90),..Enumerable.Repeat(tab,12),..run.Skip(90).Take(18),..Enumerable.Repeat(esc,24),..run.Skip(108)];
Check(Continuous(sequence),"preserve a 0.6 s move between Tab and Esc");
var fade=Pause(40,esc);
for(int i=0;i<40;i++)fade[90+i]=esc with { DimLevel=(byte)(20+7*Math.Abs(i-20)) };
Check(!Continuous(fade),"scene fade with a matching position");
var interrupted=Pause(24,esc);
interrupted[98]=interrupted[99]=blank;
Check(Continuous(interrupted),"minor OCR losses in a menu");
Check(!Continuous([..trick.Take(150),..run.Skip(90).Select(q=>q with { Count=2 })]),"death while paused");
Check(!Continuous([..trick.Take(150),..run.Skip(90).Select(q=>q with { X=q.X+5 })]),"different position after a pause");
Check(Planner.Build([..trick.Take(151),..Enumerable.Repeat(blank,60)],[]).Clips is [{End:3}],"menu followed by one readable frame and exit");
Check(Planner.Build([..Enumerable.Repeat(tab,15),..run],[]).Clips is [{Start:.5}],"no menu before gameplay");
Check(Planner.Build(trick,[4,149/30d],noTail).Clips.Count==0,"menu audio does not count as a checkpoint");
Check(Planner.Build([..run.Take(2),..Enumerable.Repeat(esc,60),..run.Skip(2).Take(2)],[]).Clips.Count==0,
    "a menu alone is not a session");
var landing=new Sample(1,11.52,8.29);
var rating=blank with {Result=true};
List<Sample> opening=[blank,blank,new(3,6,3),landing,landing,landing,landing];
Check(Planner.FirstPosition(opening)==landing&&Planner.FirstPosition(opening[..^1])==null,"stable opening after pause");
List<Sample> paused=[..run,..Enumerable.Repeat(landing,10),..Enumerable.Repeat(blank,60)];
Check(Planner.Build(paused,[2],noTail,true,landing).Clips is [{Keep:true,Reason:"跨录屏接续"} handoff]&&handoff.End==190/30d,
    "identical counter and position confirm continuation beyond last save");
Check(Planner.Build(paused,[],noTail,true,landing with {Count=2}).Clips.Count==0 &&
      Planner.Build(paused,[],noTail,true,landing with {X=6}).Clips.Count==0,"different attempts cannot confirm continuation");
List<Sample> transition=[..run,..Enumerable.Range(0,18).Select(i=>blank with {DimLevel=(byte)(161-8*i)}),..Enumerable.Repeat(blank,22)];
List<Sample> room=[..transition,..Enumerable.Repeat(landing,25),..Enumerable.Repeat(blank,99)];
List<Sample> midRoom=[..transition,..Enumerable.Range(0,56).Select(i=>landing with {Y=8.29-.08*i}),
    ..Enumerable.Repeat(new Sample(2,11.52,3.8),9),..Enumerable.Repeat(landing with{Count=2},35)];
Check(Planner.Build(midRoom,[2],noTail).Clips is [{End:6,Reason:"换房通过" or "连续通过"}],
    "room clear survives a failed first try in the next room");
Check(Planner.Build(room,[2],noTail,true).Clips is [{Keep:true,Reason:"换房通过"} change] && change.End==245/30d,
    "short stable landing survives session filtering");
Check(Planner.Build([..transition,..Enumerable.Repeat(landing with {Count=2},25)],[],noTail,true).Clips.Count==0 &&
      Planner.Build([..run,..Enumerable.Repeat(tab,40),..Enumerable.Repeat(landing,25)],[],noTail,true).Clips.Count==0,
    "death and flat menu are not a room clear");
List<Sample> clear=[..transition,..Enumerable.Range(0,7).Select(i=>new Sample(1,7.68,5.01+.08*i)),
    ..Enumerable.Repeat(rating,5),..Enumerable.Repeat(blank,78),..Enumerable.Repeat(rating,33),..Enumerable.Repeat(blank,31)];
Check(Planner.Build(clear,[],noTail,true).Clips is [{Keep:true,Reason:"通关界面",Start:0} pass,{Keep:true,Reason:"通关结算"} score] &&
    pass.End==231/30d && score.Start==311/30d && score.End==341/30d,"retain first completion and unobstructed result only");
Check(Planner.Build([..run,rating],[],noTail,true).Clips.Count==0 && !ResultScreen.Match(new byte[150*150]) &&
      !ResultScreen.Match(Enumerable.Repeat((byte)255,150*150).ToArray()),"single noisy frame and blank overlay rejected");
List<Sample> browser=[..run,..Enumerable.Repeat(rating,60),..Enumerable.Repeat(new Sample(0,6,3),55)];
Check(Planner.Build(browser,[]).Clips is [{End:7}],"end before stationary level browser");
Check(Planner.Build([..browser,..run,..Enumerable.Repeat(rating,25)],[],noTail,true).Clips.Count==2,"a second real clear is kept");
List<Sample> waiting=[..run,..Enumerable.Repeat(new Sample(2,6,12),9),..Enumerable.Repeat(new Sample(2,52,227),4),
    ..Enumerable.Repeat(new Sample(2,6,12),30),..Enumerable.Repeat(new Sample(2,0,12),36)];
Check(Planner.Build(waiting,[]).Clips.Count==0,"OCR jump inside a frozen death does not invent a respawn");
var scratch=Directory.CreateTempSubdirectory("YueCi-Hud-");
try {
    var key=Path.Combine(scratch.FullName,"hud.scn");
    ScanCache.SaveFrames(key,sequence,"menu");
    var cached=ScanCache.Frames(key,new Movie("",9,1280,800,30,false,"h264"));
    Check(cached!=null&&cached.Frames.SequenceEqual(sequence)&&Continuous(cached.Frames),"cached menu evidence");
    clear[0]=clear[0] with {Item1=7,Item2=1};
    ScanCache.SaveFrames(key,clear,"result",true);
    var restored=ScanCache.Frames(key,widescreen);
    Check(restored!=null && restored.Video.Stretched && restored.Frames.SequenceEqual(clear) &&
        restored.Edit(noTail,true).Clips.Count==2,"cached result evidence and aspect correction");
} finally {scratch.Delete(true);}
Check(Reader.Read(Enumerable.Repeat((byte)255,Reader.Size).ToArray()).Count==-1,"bright blank frame");
Check(EffectFinder.Find(new MemoryStream(new byte[48000]),1,default).Count==0,"no effects in silence");
Check(Sound.Find(new MemoryStream(new byte[24000]),default).Count==0,"no saves in silence");
Check(EffectFinder.Playback(EffectFinder.Save).All(x => float.IsFinite(x) && Math.Abs(x)<1),"effect amplitude");
try {
    new ExportPreferences {Pattern="CON"}.FileName("clip.mp4",false,DateTime.Now);
    throw new Exception("reserved file name allowed");
} catch(InvalidDataException) {Console.WriteLine("PASS reserved file name");}
