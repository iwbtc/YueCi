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
CounterChecks.Run();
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
Check(Media.HudSize(widescreen,new(0,0,1,widescreen.W/(1.6*widescreen.H)))==(336,720) &&
      Media.HudSize(widescreen,new(0,0,1))==(302,720) &&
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
static Sample Hud(int counters,bool dead,bool scenery=false,byte level=255,bool labels=true,bool limited=false,bool hundreds=false,int icons=0,Reader.RowTracker? tracker=null,bool missingYLabel=false)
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
        One(66,top+20,ink);
        if (hundreds)
        {
            // Draw two outlined zeroes. The second digit's right edge
            // can fall inside the search strip for a challenge slash.
            foreach (int x in new[]{82,99})
            {
                for (int i=3;i<=21;i++)
                {
                    int inset = Math.Max(0, Math.Abs(i-12)-5);
                    Box(x+3+inset/2,top+20+i,2,1);
                    Box(x+13-inset/2,top+20+i,2,1);
                }
                Box(x+5,top+22,8,2);
                Box(x+5,top+40,8,2);
            }
            // The top of a scrolling comment touches the empty fourth cell.
            Box(120,top+23,8,5);
        }
        else One(82,top+20,ink);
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
    for(int i=0;i<icons;i++)
    {
        // A camera icon or background can look like a perfectly valid digit.
        One(44,top+71); One(60,top+71); One(76,top+71);
        top+=Reader.Row;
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
        if(!missingYLabel)Box(27,top+134,1,6);
    }
    if(level<255)for(int i=0;i<image.Length;i++)image[i]=(byte)(image[i]*level/255);
    return Reader.Read(image,tracker);
}
foreach(int counters in new[]{0,1,2})
{
    Check(Hud(counters,true)==new Sample(11,1,11),$"death and coordinates below {counters} counters");
    Check(Hud(counters,false)==new Sample(0,1,11),$"clock and coordinates below {counters} counters");
    Check(Hud(counters,true,level:36)==new Sample(-1,-1,-1,36)&&
          Hud(counters,false,level:123)==new Sample(-1,-1,-1,123),$"dim Esc skull and Tab timer below {counters} counters");
}
var followRows=new Reader.RowTracker();
foreach(int extra in new[]{0,1,2,0})
    foreach(int items in new[]{0,2,1})
        foreach(bool dead in new[]{false,true})
        {
            var sample=Hud(items,dead,icons:extra,tracker:followRows);
            Check(sample.Count==(dead?11:0)&&sample.X==1&&sample.Y==11,
                $"track X/Y past {extra} decoy icons and {items} collectibles, skull={dead}");
        }
Check(Hud(2,true,level:36,icons:2).DimLevel==36 && Hud(0,false,level:123,icons:1).DimLevel==123,
    "recognize menus even when extra icons move both axes");
Check(Hud(0,true,labels:false,icons:1) is {Count:11,Valid:false},
    "numbers without X/Y labels cannot fake a coordinate pair");
var rowLock=new Reader.RowTracker();
Check(Hud(0,true,icons:1,tracker:rowLock).Valid &&
      Hud(1,true,icons:1,tracker:rowLock,missingYLabel:true) is {X:1,Y:11} &&
      !Hud(1,true,icons:1,missingYLabel:true).Valid,
    "briefly occluded Y can use a confirmed layout only in this stream");
for(int i=0;i<Reader.Hz/2;i++)Reader.Read(new byte[Reader.Size],rowLock);
Check(!Hud(0,true,icons:1,tracker:rowLock,missingYLabel:true).Valid,
    "do not keep a stale row across loading screens");
Check(Hud(2,true,true)==new Sample(11,1,11),"ignore dim shapes behind the death counter");
Check(Hud(2,true,limited:true)==new Sample(11,1,11),"read both digits before a coloured challenge limit");
Check(Hud(0,true,hundreds:true).Count==100,"zeroes after 99 are digits, not challenge dividers");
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
List<Sample> arrivedDead=[..transition,landing with {Count=0},landing with {Count=44},
    ..Enumerable.Repeat(landing with {Count=2},55)];
Check(Planner.Build(arrivedDead,[7.1],noTail).Clips is [{Reason:"换房通过",End:6}] &&
      Planner.Build(arrivedDead,[7.1],noTail with{UseAudio=false}).Clips.Count==0 &&
      Planner.Build(arrivedDead.Select(p=>p.Count==2?p with{Count=3}:p).ToList(),[7.1],noTail).Clips.Count==0,
    "save during the fade and a single immediate death preserve the previous room");
// A room entry can go straight from a stationary portal to the first
// death of the next room. Reproduce the unreadable edge digits and weak
// audio without including a screen recording or any sound in the tests.
byte[] levels=[161,149,149,132,132,115,115,103,103,87,75,75,58,58,41,41,29,
    0,0,0,0,0,23,23,39,39,55,55,67,67,84,96,96,112,112,130,130,140,140,158];
int[] blurry=[77,77,78,78,74,74,7,7,7,7,7,78,7,7,7,7,74,7,7,7];
List<Sample> fadedPortal=[..run.Select(p=>p with{Count=6}),..Enumerable.Repeat(new Sample(6,6,12),8),
    ..levels.Select(v=>blank with {DimLevel=v}),
    ..blurry.Select((n,i)=>new Sample(n,i>=2 && i<=6?3:6,5.1)),
    ..Enumerable.Repeat(new Sample(7,6,5.1),34)];
var muted=noTail with {UseAudio=false};
Check(Planner.Build(fadedPortal,[],muted).Clips is [{Start:0,Reason:"换房通过"} recovered] &&
    recovered.End==188/30d,"keep the portal approach without audio when the first landing already shows a death");
Check(Planner.Build(fadedPortal.Select(f=>f.Count==7?f with{Count=8}:f).ToList(),[],muted).Clips.Count==0 &&
    Planner.Build(fadedPortal.Select((f,i)=>i>=210&&i<228?blank:f).ToList(),[],muted).Clips.Count==0,
    "neither a larger count jump nor a one-way blackout confirms a silent arrival");
List<Sample> lateGlitch=[..run.Select(p=>p with{Count=163}),..Enumerable.Repeat(new Sample(163,6,12),7),
    new Sample(0,6,12),..levels.Select(v=>blank with {DimLevel=v}),
    ..Enumerable.Range(0,60).Select(i=>new Sample(163,2+i*.08,10)),
    ..Enumerable.Repeat(new Sample(164,7,10),9),..Enumerable.Repeat(new Sample(164,1,3),35)];
Check(Planner.Build(lateGlitch,[],muted).Clips is [{Start:0,Reason:"换房通过"} crossed] &&
    crossed.End==188/30d && lateGlitch[187].Count==0,
    "a one-frame zero before the fade cannot erase a room clear or modify the raw samples");
List<Sample> edgeRoom=[..transition,..Enumerable.Repeat(landing with{Y=-1},8),..Enumerable.Repeat(landing,35),
    ..Enumerable.Repeat(landing with {Count=2},50)];
Check(Planner.Build(edgeRoom,[],noTail).Clips is [{End:6}],"large stable X shift across fade when Y is off-screen");
List<Sample> clear=[..transition,..Enumerable.Range(0,7).Select(i=>new Sample(1,7.68,5.01+.08*i)),
    ..Enumerable.Repeat(rating,5),..Enumerable.Repeat(blank,78),..Enumerable.Repeat(rating,33),..Enumerable.Repeat(blank,31)];
Check(Planner.Build(clear,[],noTail,true).Clips is [{Keep:true,Reason:"通关界面",Start:0} pass,{Keep:true,Reason:"通关结算"} score] &&
    pass.End==231/30d && score.Start==311/30d && score.End==341/30d,"retain first completion and unobstructed result only");
List<Sample> flash=[..transition,landing,blank,landing,landing,landing with{Count=16},
    ..Enumerable.Repeat(rating,9),..Enumerable.Repeat(blank,270),..Enumerable.Repeat(rating,18)];
flash[run.Count-1]=run[^1] with{X=-1};
Check(Planner.Build(flash,[],noTail).Clips is [{Start:0,Reason:"通关界面"} first,{Reason:"通关结算"} second] &&
    first.End==233/30d && second.Start==505/30d,"fragmented trophy HUD after an off-screen portal");
Check(Planner.Build([..run,rating],[],noTail,true).Clips.Count==0 && !ResultScreen.Match(new byte[150*150]) &&
      !ResultScreen.Match(Enumerable.Repeat((byte)255,150*150).ToArray()),"single noisy frame and blank overlay rejected");
List<Sample> browser=[..run,..Enumerable.Repeat(rating,60),..Enumerable.Repeat(new Sample(0,6,3),55)];
Check(Planner.Build(browser,[]).Clips is [{End:7}],"end before stationary level browser");
Check(Planner.Build([..browser,..run,..Enumerable.Repeat(rating,25)],[],noTail,true).Clips.Count==2,"a second real clear is kept");
List<Sample> waiting=[..run,..Enumerable.Repeat(new Sample(2,6,12),9),..Enumerable.Repeat(new Sample(2,52,227),4),
    ..Enumerable.Repeat(new Sample(2,6,12),30),..Enumerable.Repeat(new Sample(2,0,12),36)];
Check(Planner.Build(waiting,[]).Clips.Count==0,"OCR jump inside a frozen death does not invent a respawn");
List<Sample> manualRestart=[..run,..Enumerable.Repeat(new Sample(2,6,12),144),..Enumerable.Repeat(new Sample(2,0,12),36)];
Check(Planner.Build(manualRestart,[]).Clips.Count==0,"a 4.8 second wait before restarting is not a flag");
List<Sample> walkedBack=[..run,..Enumerable.Repeat(new Sample(2,6,12),144),
    ..Enumerable.Range(0,18).Select(i=>new Sample(2,2-i*.1,12)),..Enumerable.Repeat(new Sample(2,0,12),36)];
Check(Planner.Build(walkedBack,[]).Clips.Count>0,"passing the previous flag after moving is not a delayed restart");
List<Sample> noisyImpact=[..run,new(2,9,1),..Enumerable.Repeat(new Sample(2,9,3),8),new(2,34,12),
    ..Enumerable.Repeat(new Sample(2,0,12),12),..Enumerable.Repeat(new Sample(3,4,2),9),
    ..Enumerable.Repeat(new Sample(3,0,12),32)];
Check(Planner.Build(noisyImpact,[],noTail).Clips.Count==0,"a noisy freeze followed by a respawn is not a portal");
List<Sample> newPoint=[..run,..Enumerable.Repeat(new Sample(2,7,9),4),..Enumerable.Repeat(new Sample(2,7,802),2),
    ..Enumerable.Repeat(new Sample(2,5,12),12),..Enumerable.Repeat(new Sample(3,7,9),10),
    ..Enumerable.Repeat(new Sample(3,5,12),36)];
Check(Planner.Build(newPoint,[],noTail).Clips is [{Start:0,Reason:"复活坐标"}],
    "two broken Y readings cannot hide a new checkpoint");
// The player crosses a portal and touches a silent new flag, then waits on
// the skull longer than the normal restart search before pressing restart.
List<Sample> delayedFlag=[
    ..Enumerable.Range(0,90).Select(i=>new Sample(1,i*.04,6)),
    ..Enumerable.Range(0,90).Select(i=>new Sample(1,9+i*.05,6)),
    ..Enumerable.Repeat(new Sample(2,13.5,6),37),
    ..Enumerable.Repeat(new Sample(2,11,6),24),
    ..Enumerable.Range(0,30).Select(i=>new Sample(2,11+i*.08,6)),
    ..Enumerable.Repeat(new Sample(3,8,4),9),
    ..Enumerable.Repeat(new Sample(3,11,6),40)];
Check(Planner.Build(delayedFlag,[],noTail).Clips is [{Start:0,Reason:"复活坐标"} lateSave] &&
    lateSave.End==137/30d,"a 1.23 second death freeze at a new flag retains the portal approach, not the skull");
// The same route must work without a later death, even when the recording
// stops directly after the first restart. Cut times are source times.
List<Sample> WaitForFlag(int ticks) => [..delayedFlag.Take(180),
    ..Enumerable.Repeat(new Sample(2,13.5,6),ticks),..Enumerable.Repeat(new Sample(2,11,6),24)];
bool KeptApproach(List<Sample> data)
{
    var p=Planner.Build(data,[],noTail);
    return p.PendingAttempt==null && p.Clips is [{Start:0,Reason:"复活坐标"} c] && c.End==137/30d;
}
Check(new[]{5,10,35,36,37,130,30*60,30*600}.All(n=>KeptApproach(WaitForFlag(n))),
    "identical new checkpoint with waits from five readings to ten minutes and no later death");
var heldDeath=WaitForFlag(30*60);
heldDeath.RemoveRange(heldDeath.Count-24,24);
var pending=Planner.Build(heldDeath,[]);
Check(pending.Clips.Count==0 && pending.PendingAttempt is {Start:0,End:6},
    "stopping on a frozen skull marks only the approach as pending");
List<Sample> crossedDeath=[..run.Take(135),..Enumerable.Range(0,45).Select(i=>new Sample(1,4.5-i/30d,12)),
    ..Enumerable.Repeat(new Sample(2,3,12),1800)];
Check(Planner.Build(crossedDeath,[]).Clips.Count==0,
    "dying at a position previously crossed cannot invent a silent flag");
Check(Planner.Build([..crossedDeath,..Enumerable.Repeat(new Sample(3,0,12),30)],[]).Clips.Count==0,
    "the next death ends the search without borrowing the next life");
foreach (int noise in new[]{1,2,3,4,7,12,30})
{
    var test=WaitForFlag(900);
    for (int j=0;j<noise;j++) test[410+j]=new(2,10,6);
    test[300]=new(2,-1,6); test[612]=new(2,13.5,-1);
    test[760]=new(2,111,6); test[879]=new(2,13.5,60);
    Check(KeptApproach(test),"ignore an apparent earlier flag for "+noise+" OCR readings during a long freeze");
}
var delayedAxis=middleFlag.Take(46).Concat(Enumerable.Repeat(middleFlag[45],900)).Concat(middleFlag.Skip(46)).ToList();
Check(Planner.Build(delayedAxis,[],noTail).Clips is [{Reason:"复活坐标"}],
    "a single readable axis still resolves a restart after a long wait");
var portalAfterWait=WaitForFlag(180);
portalAfterWait.AddRange(Enumerable.Repeat(new Sample(2,11,6),900));
portalAfterWait.AddRange(Enumerable.Repeat(new Sample(2,1,6),60));
Check(KeptApproach(portalAfterWait),"do not chase a portal after a confirmed stationary landing");
var closeFlag=WaitForFlag(130);
for(int i=180;i<310;i++)closeFlag[i]=new(2,11.54,5.88);
Check(KeptApproach(closeFlag),"a nearby flag 0.55 tiles away is a real restart after 4.33 seconds");
var firstDigit=WaitForFlag(90);
firstDigit[180]=new(2,11,6);
firstDigit[270]=new(2,11.22,6);
Check(KeptApproach(firstDigit),"first-frame OCR errors at impact and landing do not shift the flag");
var fakeLanding=WaitForFlag(900);
for (int i=370;i<400;i++) fakeLanding[i]=new(2,10,6);
fakeLanding.RemoveRange(1080,24);
Check(Planner.Build(fakeLanding,[],noTail) is {Clips.Count:0,PendingAttempt:not null},
    "a stationary false plateau returning to the skull cannot promote a pending attempt");
// A long A -> B detour is removable only with repeated B respawns and a
// direct return to A, followed by a successful run from A.
List<Sample> RewindFixture(bool back=true,bool pause=true,bool revisit=false,bool pickup=false)
{
    List<Sample> path=[];
    void Hold(int n,double x,int len) => path.AddRange(Enumerable.Repeat(new Sample(n,x,4,Item1:(short)(pickup && n>=4?1:0)),len));
    void Walk(int n,double x,double y,int len) => path.AddRange(Enumerable.Range(0,len).Select(i=>
        new Sample(n,x+(y-x)*i/len,4,Item1:(short)(pickup && (n>=4||n==3&&i>=272)?1:0))));
    Walk(1,1,3,60); Hold(2,1,15); Walk(2,1,3,60);
    Hold(3,1,12); Walk(3,1,10,300); // reach B at 9
    Hold(4,9,12); Walk(4,9,12,36);
    Hold(5,9,12); Walk(5,9,revisit?1:12,75);
    Hold(5,revisit?1:12,pause?32:1);
    double dest=back?1:14;
    Hold(6,dest,12); Walk(6,dest,dest+2,45);
    Hold(7,dest,12); Walk(7,dest,dest+5,90);
    Hold(8,dest+4,40);
    return path;
}
Check(Planner.Build(RewindFixture(),[],noTail).Clips is [{Start:>17}],
    "discard a long wrong flag after the player restores the previous checkpoint");
Check(Planner.Build(RewindFixture(false),[],noTail).Clips.Any(c=>c.Start<6),
    "keep a long success followed by a distinct third flag");
Check(Planner.Build(RewindFixture(pause:false),[],noTail).Clips.Any(c=>c.Start<6) &&
      Planner.Build(RewindFixture(revisit:true),[],noTail).Clips.Any(c=>c.Start<6),
    "ordinary gameplay or walking back to a flag is not a confirmed rollback");
Check(Planner.Build(RewindFixture(pickup:true),[],noTail).Clips.Any(c=>c.Start<6),
    "a lasting pickup protects a detour even when the checkpoint is undone");
// Keep raw samples reusable by the live recorder, the editor and the
// automatic recovery check. Corrupt both sides of each decision in turn.
List<Sample> Disturb(List<Sample> input,int index,Sample value)
{
    var changed=input.ToList();
    changed[index]=value;
    return changed;
}
bool SavedRoom(List<Sample> input) =>
    Planner.Build(input,[],muted).Clips is [{Start:0,Reason:"换房通过"} c] && Math.Abs(c.End-188/30d)<.04;
Check(new[]{184,186,187,228,229,231}.All(i=>
    SavedRoom(Disturb(fadedPortal,i,blank)) &&
    SavedRoom(Disturb(fadedPortal,i,fadedPortal[i] with{X=-1})) &&
    SavedRoom(Disturb(fadedPortal,i,fadedPortal[i] with{Y=-1}))),
    "one lost frame or axis on either side of a silent portal");
Check(new[]{194,208,222}.All(i=>SavedRoom(Disturb(fadedPortal,i,new(0,-1,-1)))),
    "one spurious digit in a fade does not split the room transition");
var blinking=midRoom.ToList();
blinking[220]=blinking[220] with{Count=0};
blinking[221]=blank with{DimLevel=152};
blinking[224]=blinking[225]=blinking[224] with{Count=0};
Check(Planner.Build(blinking,[],muted).Clips is [{End:6,Reason:"换房通过" or "连续通过"}],
    "a dim flicker at the new room followed by misread zeros");
Check(Planner.Build([..transition,..Enumerable.Repeat(landing with{Count=2},24)],[],muted).Clips.Count==0 &&
      Planner.Build([..run,..Enumerable.Repeat(esc,40),..Enumerable.Repeat(landing,40)],[],muted).Clips.Count==0,
    "no room clear for a death without a confirmed portal or a flat menu");
var comment=run.Select((v,i)=>i>=30 && i<130?v with{Count=0}:v).ToList();
comment[89]=blank;
var commentRaw=comment.ToArray();
Check(Planner.Build(comment,[5],muted with{UseAudio=true}) is {Deaths:0,Clips:[{Start:0}]} &&
    comment.SequenceEqual(commentRaw),"ignore a clock-only reading across an occlusion without modifying the recording");
Check(Planner.Build([..run.Take(20),..run.Take(75).Select(v=>v with{Count=0,X=v.X+9}),
    ..run.Skip(95)],[],muted).Deaths==1,"real zero-to-one counter change survives a position reset");
Check(Planner.Build([..run.Take(80),..run.Take(5).Select(v=>v with{Count=2}),
    ..run.Skip(85).Select(v=>v with{Count=3})],[],muted).Deaths==2,"two rapid consecutive deaths remain separate");
Check(new[]{180,181,183,186,187,188,189}.All(i=>
    Planner.Build(Disturb(newPoint,i,newPoint[i] with{Y=-1}),[],noTail).Clips is [{Start:0,Reason:"复活坐标"}]),
    "one further lost coordinate near a noisy impact or landing");
Check(Planner.Build(Disturb(newPoint,180,newPoint[180] with{Count=0}),[],noTail).Clips is [{Start:0,Reason:"复活坐标"}],
    "backdating a death to an unreadable count keeps the verified landing");
List<Sample> noisyDeparture=[..run,..Enumerable.Repeat(new Sample(2,9,4),9),
    ..Enumerable.Repeat(new Sample(2,5,12),10),new(2,4.94,120),new(2,4.88,120),
    ..Enumerable.Range(0,35).Select(i=>new Sample(2,4.8-.06*i,12))];
Check(Planner.Build(noisyDeparture,[],noTail).Clips is [{Start:0,Reason:"复活坐标"}],
    "a two-frame spike after a stable landing cannot move the spawn");
List<Sample> crossing=[..run.Take(120),new(1,5,12),blank,..Enumerable.Repeat(new Sample(1,4.7,12),45),
    new(1,5.05,12),new(1,5.16,12),..Enumerable.Repeat(new Sample(1,7,12),20),
    ..Enumerable.Repeat(new Sample(2,9,4),9),..Enumerable.Repeat(new Sample(2,5,12),20),
    ..Enumerable.Repeat(new Sample(3,8,5),9),..Enumerable.Repeat(new Sample(3,5,12),35)];
Check(Planner.Build(crossing,[],noTail).Clips is [{Start:0,End:>5.5,Reason:"复活坐标"}],
    "a dropout near the flag does not outrank two consecutive readings");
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
