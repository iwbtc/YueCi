namespace SpikeCut;
record Cut(double Start, double End, string Reason)
{
    public int Source { get; init; }
    public bool Multi { get; init; }
    public bool Keep { get; set; } = true;
    // WPF tracks selected items by hash, even while their checkboxes change.
    public override int GetHashCode() => HashCode.Combine(Start, End, Reason, Source, Multi);
    public double Length => End - Start;
    public string SourceLabel => Multi ? $"第 {Source + 1} 段 · " : "";
    public bool Review => Reason is "收尾待确认" or "末段 · 请确认";
    public string Range => $"{Stamp(Start)}  –  {Stamp(End)}";
    public string Label => (Multi ? $"第 {Source + 1} 段  ·  " : "") + $"{Reason}   ·   {Length:0.0} 秒";
    public static string Stamp(double n) => (n>=3600 ? $"{(long)(n/3600)}:" : "") + TimeSpan.FromSeconds(Math.Max(0,n)).ToString(@"mm\:ss\.f");
}
record Plan(List<Cut> Clips, int Deaths, int Sounds)
{
    // A rolling recorder may need the approach while the player is still
    // waiting to restart. This interval is not a selected clip.
    internal Cut? PendingAttempt { get; init; }
}
record Settings(double Threshold = .75, double Radius = .72, double Pad = .23, double Minimum = .65, bool Tail = true, bool UseAudio = true, bool UseCoords = true, double MenuSeconds = 2);
static class Planner
{
    const int H = Reader.Hz;
    internal const int ResultPopupFrames = 12 * H;
    record Node(int Start, int End, int Num, int Score, Node? Prev);
    record Event(int Death, int Spawn, Sample Pos, int Count);

    // Correct only a reading bracketed by the same count. A trailing
    // majority alone would move a genuine death several frames later.
    // The short-window ballot always sees the original frames.
    static List<Sample> CleanReadings(List<Sample> a)
    {
        List<Sample>? copy = null;
        void Correct(int index, int value)
        {
            copy ??= new List<Sample>(a);
            copy[index] = copy[index] with { Count = value };
        }
        for (int start = 0, end; start < a.Count; start = end)
        {
            int value = a[start].Count;
            end = start + 1;
            while (end < a.Count && a[end].Count == value) end++;
            if (start == 0 || end == a.Count) continue;
            if (value == -1)
            {
                // A single unreadable, undimmed frame between HUD samples
                // isn't a second scene. Keep it unknown, not a fabricated
                // position or death. Do not absorb menus or result cards.
                if (end-start == 1 && a[start].DimLevel == 0 && !a[start].Result &&
                    a[start-1].Count >= 0 && a[end].Count >= 0)
                    Correct(start, a[start-1].Count == a[end].Count ? a[end].Count : -2);
                continue;
            }
            if (end-start == 1 && start >= 2 && end+1 < a.Count &&
                a[start].X < 0 && a[start].Y < 0 && !a[start].Result &&
                a[start-2].Count == -1 && a[start-1].Count == -1 &&
                a[end].Count == -1 && a[end+1].Count == -1)
            {
                // Conversely a spurious digit without either coordinate
                // should not split one fade into two separate transitions.
                Correct(start,-1);
                continue;
            }
            if (end - start > 4) continue;
            if (end-start == 1 && value == 0 && a[start-1].Count > 0 && a[end].Count == a[start-1].Count &&
                !a[start].Result && a[start].DimLevel == 0 && a[start].Dist(a[start-1]) < .2)
            {
                Correct(start,a[end].Count);
                continue;
            }
            for (int i = start; i < end; i++)
            {
                int lo = Math.Max(0,i-4), hi = Math.Min(a.Count,i+5);
                int candidate = -1, balance = 0;
                for (int j = lo; j < hi; j++)
                {
                    int c = a[j].Count;
                    if (c == -1 || a[j].Result) { candidate = -1; break; }
                    if (balance == 0) candidate = c;
                    balance += candidate == c ? 1 : -1;
                }
                if (candidate < 0 || candidate == value) continue;
                int left = 0, right = 0;
                for (int j = lo; j < start; j++) if (a[j].Count == candidate) left++;
                for (int j = end; j < hi; j++) if (a[j].Count == candidate) right++;
                if (left > 0 && right > 0 && left+right >= 5) Correct(i,candidate);
            }
        }
        // Restore a single bad axis only on an otherwise smooth path.
        // Both neighbours must agree on life and position. Never
        // interpolate through a death or replace both axes at once.
        for (int i = 1; i+1 < a.Count; i++)
        {
            var left = a[i-1]; var here = a[i]; var right = a[i+1];
            if (here.Count < 0 || here.Count != left.Count || here.Count != right.Count ||
                here.Result || here.DimLevel != 0 || left.Dist(right) > .55) continue;
            double x = (left.X+right.X)/2, y = (left.Y+right.Y)/2;
            bool fixY = Math.Abs(here.X-x) < .22 && (here.Y < 0 || Math.Abs(here.Y-y) > 1.2);
            bool fixX = Math.Abs(here.Y-y) < .22 && (here.X < 0 || Math.Abs(here.X-x) > 1.2);
            if (!fixX && !fixY) continue;
            copy ??= new(a);
            copy[i] = fixX ? copy[i] with { X = x } : copy[i] with { Y = y };
        }
        // A comment covering the skull can leave only the clock visible
        // for several seconds. Require continuous movement at both edges
        // and the same nonzero count on both sides. Never cross a menu.
        var frames = copy ?? a;
        for (int start = 0, end; start < frames.Count; start = end)
        {
            end = start+1;
            if (frames[start].Count != 0 || frames[start].Result) continue;
            while (end < frames.Count && frames[end].Count == 0 && !frames[end].Result) end++;
            if (start == 0 || end == frames.Count || end-start <= 4 || end-start > H*8) continue;
            bool Connected(int i, int j, int step)
            {
                if (frames[i].Dist(frames[j]) <= .6) return true;
                return (uint)(j+step) < (uint)frames.Count && frames[j].Count != -1 &&
                       frames[i].Dist(frames[j+step]) <= .75;
            }
            if (!Connected(start,start-1,-1) || !Connected(end-1,end,1)) continue;
            int before = EdgeCount(frames,start-1,-1);
            if (before > 0 && before == EdgeCount(frames,end,1))
                for (int k = start; k < end; k++) Correct(k,before);
        }
        return copy ?? a;
    }
    // Link stable OCR runs. A real counter tends to increase one step at a time.
    static List<Node> Track(List<Sample> a, int start, int end)
    {
        var states = new Dictionary<int, Node>(); Node? top = null;
        for (int i = start, j; i < end; i = j)
        {
            int n = a[i].Count;
            for (j = i + 1; j < end && a[j].Count == n; j++) { }
            if (n < 0 || j - i < 2) continue;
            int score = Math.Max(0, (top?.Score ?? 0) - 70);
            Node? prev = score > 0 ? top : null;
            for (int gap = 0; gap <= 5; gap++)
            {
                if (!states.TryGetValue(n - gap, out var v)) continue;
                var s = v.Score - (gap == 0 ? 0 : gap == 1 ? 2 : 6 + gap);
                if (s >= score) { score = s; prev = v; }
            }
            var cur = new Node(i, j, n, score + Math.Min(j - i, 24), prev);
            states[n] = cur; if (top == null || cur.Score > top.Score) top = cur;
        }
        List<Node> path = [];
        while (top != null) { path.Add(top); top = top.Prev; }
        path.Reverse();
        List<Node> merged = [];
        foreach (var n in path)
        {
            if (merged.Count > 0 && merged[^1].Num == n.Num) merged[^1] = merged[^1] with { End = n.End };
            else merged.Add(n);
        }
        return merged;
    }
    // Positions are compared only on axes that are visible in both samples.
    // Missing OCR values must never look like a large coordinate change.
    static double Separation(Sample u, Sample v)
    {
        if (u.Valid && v.Valid) return u.Dist(v);
        if (u.X >= 0 && v.X >= 0) return Math.Abs(u.X-v.X);
        if (u.Y >= 0 && v.Y >= 0) return Math.Abs(u.Y-v.Y);
        return double.NaN;
    }
    static bool Visible(Sample s) => !s.Result && s.DimLevel == 0 && s.Count != -1;
    // Look ahead only to validate a transition. There is no deadline for it
    // to happen. A repeated bad digit often forms a brief second plateau and
    // snaps back to the impact point with no movement in between.
    static bool Landing(List<Sample> a, int i, int end, Sample impact, Sample checkpoint)
    {
        var pos = a[i];
        bool partial = !pos.Valid;
        int votes = 0, returns = 0, moving = 0;
        var prev = pos;
        for (int j = i+1; j < Math.Min(end,i+8); j++)
        {
            var cur = a[j];
            if (!Visible(cur)) continue;
            double step = Separation(prev,cur);
            double travel = Separation(pos,cur);
            if (Separation(impact,cur) < .08 && travel >= .14)
            {
                if (++returns >= 2 && moving < 2) return false;
                continue;
            }
            if (!(step < .57 || travel < .22 + .12*(j-i))) continue;
            if (step > .025 && step < .52 && travel >= .05) moving++;
            votes++;
            prev = cur;
        }
        // Two readings can be all that remain of a very short retry.
        if (pos.Dist(checkpoint) < .25 && votes >= 1) return true;
        return votes >= (partial ? 3 : 2);
    }
    // Resolve just the first departure from the frozen impact within this
    // life. A later movement, pause or portal cannot change a confirmed start.
    // A missing start has no position and is bounded by the next death.
    static int Respawn(List<Sample> a, int death, int limit, Sample checkpoint, Sample priorFlag, int previous)
    {
        if (death+1 >= limit) return -1;
        var impact = a[death];
        // A single bad read on the counter transition can otherwise turn
        // the entire freeze into an apparent departure.
        if (death>0 && death+2<limit && a[death-1].Dist(impact)>.65 &&
            a[death-1].Dist(a[death+1])<.4 && a[death+1].Dist(a[death+2])<.08)
            impact = a[death+1];
        bool instant = death > 0 && a[death-1].Valid && impact.Valid &&
            impact.Dist(a[death-1]) > .50 && impact.Dist(a[death+1]) < .32 &&
            (death < 2 || a[death-2].Dist(a[death-1]) < .46);
        // A covered counter may become legible just after the jump.
        if (death+2 < limit && impact.Dist(checkpoint) < .35 &&
            impact.Dist(a[death+1]) < .25 && impact.Dist(a[death+2]) < .35)
            for (int j = death-1; j >= Math.Max(3,death-3); j--)
                if (a[j].Valid && a[j].Dist(impact) > .8 && a[j].Dist(a[j-3]) < .15) return death;
        bool Reached(Sample pos)
        {
            if (pos.Dist(checkpoint) < .27) return true;
            for (int j = previous; j+1 < death-3; j++)
                if (pos.Dist(a[j]) < .46 && pos.Dist(a[j+1]) < .5) return true;
            return false;
        }
        if (instant && (impact.Dist(checkpoint) < .32 || impact.Dist(priorFlag) < .3))
            return death;

        // If the first jump is uncorroborated, keep its frame provisionally.
        // Contradictory digits on a stationary axis do not count as play.
        // Once motion resumes we must not scan ahead to a later portal.
        int candidate = -1, moves = 0;
        for (int i = death+1; i < limit; i++)
        {
            var pos = a[i];
            if (!Visible(pos)) continue;
            double delta = Separation(impact,pos);
            if (candidate >= 0)
            {
                double step = pos.Dist(a[i-1]);
                if (step is >.025 and <.5 && pos.Dist(a[candidate]) >= .05)
                {
                    if (++moves >= 3) return candidate;
                }
                if (pos.Dist(a[candidate]) < .55) continue;
                if (pos.Dist(checkpoint) >= .32 && (step < .6 || !pos.Valid)) continue;
            }
            if (double.IsNaN(delta))
            {
                if (!pos.Valid) continue;
                if (pos.Dist(checkpoint) >= .35) { impact = pos; continue; }
            }
            else if (delta < (pos.Valid ? .15 : .75)) continue;
            if (!Landing(a,i,limit,impact,checkpoint)) continue;
            // Sometimes an overlay locks a digit to another value for many
            // frames. If it returns directly to the same frozen position
            // without even a first step, discard the entire false excursion.
            if (pos.Valid && delta > .15 && a[i-1].Dist(pos) > .08)
            {
                int j = i+1;
                while (j < limit && a[j].Dist(pos) < .06) j++;
                if (j >= i+3 && j+1 < limit && a[j].Dist(impact) < .065 &&
                    a[j+1].Dist(impact) < .065 && a[j-1].Dist(a[j]) > .14)
                {
                    i = j+1;
                    continue;
                }
            }
            if (instant && delta < .48) return death;
            // A coherent jump of one readable axis can still recover the
            // exact first frame when the other coordinate is covered.
            if (!pos.Valid) return i;
            if (delta < .5 && impact.Dist(checkpoint) < .32 &&
                i >= death+2 && a[i-1].Dist(impact) is >.025 and <.15 && a[i-1].Dist(pos) < .32)
            {
                int j = i-1;
                while (j > death && a[j-1].Dist(impact) is >.025 and <.15 && a[j-1].Dist(a[j]) < .32) j--;
                return j;
            }
            bool continuedImpact = i <= death+2 && death>0 && pos.Dist(a[death-1]) < .32 && pos.Dist(checkpoint) > .4;
            if (!continuedImpact && Reached(pos) && (a[i].Dist(a[i+1]) < .55 || !a[i+1].Valid)) return i;
            if (candidate < 0) candidate = i;
        }
        // Keep an observed transition even when a nearby flag was activated
        // remotely. No observed transition means there is no new start.
        if (candidate < 0 && instant && Reached(impact)) return death;
        return candidate;
    }
    static Sample Stable(List<Sample> a, int index, int end)
    {
        if (index+5 < end && a[index].Dist(a[index+1]) > .9)
        {
            for (int i = index; i <= index+2; i++)
            {
                if (!a[i].Valid) continue;
                int hits = 0;
                for (int j = i+1; j < Math.Min(end,index+9) && a[j].Count == a[i].Count; j++)
                    if (a[i].Dist(a[j]) < .5 && ++hits >= 2) return a[i];
            }
        }
        if (index + 2 < end && (!a[index].Valid || (a[index].Dist(a[index + 1]) > 1 && a[index + 1].Dist(a[index + 2]) < .5))) return a[index + 1];
        return a[index];
    }
    static List<Event> Deaths(List<Sample> a, int start, int end)
    {
        var nodes = Track(a, start, end);
        List<(int death,int count)> hits = [];
        for (int j = 1; j < nodes.Count; j++)
        {
            var old = nodes[j-1]; var cur = nodes[j];
            if (cur.Num <= old.Num || cur.Num-old.Num > 5) continue;
            int d = cur.Start;
            // A missing counter reading alone does not prove a death. Look
            // for a frozen impact and a separate landing in the gap. Advance
            // by stationary runs so a long wait cannot cause quadratic work.
            for (int k = old.Num+1; k < cur.Num; k++)
            {
                int best = -1, resume = -1; double score = -1;
                for (int i = old.End; i < d-4; i++)
                {
                    if (!a[i].Valid || !Visible(a[i]) || i>start && a[i].Dist(a[i-1]) < .01) continue;
                    int z = i+1;
                    while (z < d && Visible(a[z]) && a[i].Dist(a[z]) < .15) z++;
                    if (z-i >= 3 && z < d && a[z].Valid && Visible(a[z]) &&
                        a[z].Dist(a[i]) >= .32 && Landing(a,z,d,a[i],new Sample(-1,-1,-1)))
                    {
                        double s = Math.Min(z-i,9)+Math.Min(4,a[z].Dist(a[i]));
                        if (s > score) { best=i; resume=z; score=s; }
                    }
                    i = z-1;
                }
                if (best < 0) break;
                hits.Add((best,k)); old=old with { End = resume+1 };
            }
            int low = Math.Max(old.End, d-26);
            while (d > low && a[d-1].Dist(a[d]) < .012) d--;
            hits.Add((d,cur.Num));
        }
        List<Event> result = [];
        var checkpoint = Stable(a,start,end);
        var priorFlag = new Sample(-1,-1,-1);
        int previous=start;
        for (int j=0; j<hits.Count; j++)
        {
            var (death,count) = hits[j];
            int limit=j+1 < hits.Count ? hits[j+1].death : end;
            int spawn = Respawn(a,death,limit,checkpoint,priorFlag,previous);
            var pos = spawn < 0 ? new Sample(-1,-1,-1) : Stable(a,spawn,limit);
            // Keep the first visible frame, but use the settled coordinate
            // if its first reading alone differs from the following three.
            if (spawn >= 0 && spawn+3 < limit && pos.Valid && pos.Dist(a[spawn+1]) > .16 &&
                a[spawn+1].Dist(a[spawn+2]) < .055 && a[spawn+1].Dist(a[spawn+3]) < .055)
                pos = a[spawn+1];
            result.Add(new(death,spawn < 0 ? limit : spawn,pos,count));
            if (pos.Valid)
            {
                if (checkpoint.Valid && pos.Dist(checkpoint) > .72) priorFlag = checkpoint;
                checkpoint=pos;
            }
            previous=spawn < 0 ? limit : spawn;
        }
        return result;
    }
    // Confirm A -> B -> A using actual respawns. The return must jump directly
    // from a stationary player to A, without walking back or saving there.
    // Suppression still requires the next selected run to start at A.
    static int Rollback(List<Sample> a, List<Event> events, int k, int[] cues, double radius)
    {
        if (k < 2 || k+3 >= events.Count) return -1;
        var home = events[k-1].Pos; var flag = events[k].Pos;
        if (!home.Valid || !flag.Valid || home.Dist(flag) < Math.Max(1.2, radius) ||
            home.Dist(events[k-2].Pos) > .35 || flag.Dist(events[k+1].Pos) > .35) return -1;
        int j = k+2;
        while (j < events.Count && flag.Dist(events[j].Pos) <= .35) j++;
        if (j+1 >= events.Count || home.Dist(events[j].Pos) > .3 || home.Dist(events[j+1].Pos) > .35) return -1;
        var back = events[j];
        int t = back.Death, from = events[j-1].Spawn;
        if (back.Spawn != t || t-from < H/2 || !a[t-1].Valid || a[t-1].Dist(home) < 1 ||
            a[t-1].Count != back.Count-1 || a[t].Count != back.Count || t+2 >= events[j+1].Death ||
            a[t+1].Dist(home) > .4 || a[t+2].Dist(home) > .5) return -1;
        for (int m = t-H/2; m < t; m++)
            if (a[m].Dist(a[t-1]) > .12 || a[m].Count != back.Count-1) return -1;
        for (int m = k; m <= j+1; m++)
            if (events[m].Count != events[m-1].Count+1) return -1;
        for (int m = events[k].Spawn; m < t; m++)
            if (a[m].Count == -1 || a[m].Result || a[m].DimLevel != 0 || a[m].Dist(home) < .6) return -1;
        int cue = Array.BinarySearch(cues, from);
        if (cue < 0) cue = ~cue;
        return cue < cues.Length && cues[cue] <= t ? -1 : t;
    }
    // Both edges must belong to the same attempt. In particular a single
    // readable frame on the way to the loading screen is not a return to play.
    static bool MenuBetween(List<Sample> a, int left, int right)
    {
        int count = a[left].Count;
        if (left < 1 || right + 1 >= a.Count || count < 0 || a[left - 1].Count != count ||
            a[right].Count != count || a[right + 1].Count != count || a[left].Dist(a[right]) > .55) return false;

        // Menus darken the HUD by a fixed amount. A scene fade passes through
        // similar brightness levels but changes substantially over the gap.
        int seen = 0, sum = 0, squares = 0;
        for (int i = left + 1; i < right; i++)
        {
            int v = a[i].DimLevel;
            if (v == 0) continue;
            seen++; sum += v; squares += v * v;
        }
        if (seen < .8 * (right - left - 1)) return false;
        double mean = (double)sum / seen;
        return (double)squares / seen - mean * mean <= 10 * 10;
    }
    public static Sample? FirstPosition(List<Sample> a)
    {
        for (int i = 0; i + 3 < a.Count; i++)
        {
            var p = a[i];
            if (p.Count >= 0 && p.Valid && a[i + 1].Count == p.Count && a[i + 2].Count == p.Count &&
                a[i + 3].Count == p.Count && p.Dist(a[i + 1]) < .45 && p.Dist(a[i + 3]) < .75) return p;
        }
        return null;
    }

    // End indexes are exclusive on the same 30 Hz grid as the HUD. A rating
    // screen can flash briefly, disappear behind a popup and then return.
    record Ending(int End, int Resume = 0, int Until = 0);
    static Ending? ResultDuring(List<Sample> a, int from, int to)
    {
        int end = 0;
        for (int i = from; i < Math.Min(to, from + (end == 0 ? 5 * H : ResultPopupFrames));)
        {
            if (!a[i].Result) { i++; continue; }
            int start = i++;
            while (i < to && a[i].Result) i++;
            if (i - start < 2) continue;
            // Leave a frame of margin for conversion to the export frame rate.
            int safe = i - (i - start >= 4 ? 1 : 0);
            if (end == 0)
            {
                end = Math.Min(safe, start + H);
                if (end - start >= H / 2) break;
            }
            else if (safe - start >= 9)
                return new(end, start + 1, Math.Min(safe, start + 1 + H));
        }
        return end > 0 ? new(end) : null;
    }

    static bool Settled(List<Sample> a, int from, int end)
    {
        if (end - from < 6) return false;
        var last = a[end - 1];
        if (!last.Valid || last.Count < 0) return false;
        int hits = 0;
        for (int i = from; i < end; i++)
        {
            if (a[i].Count == last.Count && last.Dist(a[i]) <= .18) hits++;
            else if (a[i].Count >= 0 && a[i].Count != last.Count && i > from && a[i - 1].Count == a[i].Count) return false;
        }
        return hits >= (end - from) * .8;
    }

    // Match the surviving axis only if the other label is missing. Both
    // the starting point and the new spawn need independent evidence.
    static int PartialCheckpoint(List<Sample> a,int start,int stop,int spawn,int end,double radius,int sound=-1)
    {
        if (stop-start<9 || end-spawn<4) return -1;
        int match=-1;
        for (int axis=0;axis<2;axis++)
        {
            double V(int i)=>axis==0?a[i].X:a[i].Y;
            double target=V(spawn),origin=V(start);
            if (target<0 || origin<0 || Math.Abs(target-origin)<Math.Max(1,radius)) continue;
            int stable=0,away=0,hidden=0;
            for (int j=0;j<Math.Min(6,end-spawn);j++){
                if (Math.Abs(V(spawn+j)-target)<.45) stable++;
                if (Math.Abs(V(start+j)-origin)<.55) away++;
                if (!a[spawn+j].Valid) hidden++;
            }
            if (stable<3 || away<3) continue;
            int from=sound<0?start+7:Math.Max(start+7,sound-5);
            int to=sound<0?stop:Math.Min(stop,sound+6);
            for (int i=from;i<to;i++){
                if (Math.Abs(V(i)-target)>.22 || a[i].DimLevel!=0) continue;
                if (a[i].Valid && a[spawn].Valid && a[i].Dist(a[spawn])>.75) continue;
                if (sound<0 && hidden<2 && a[i].Valid) continue;
                int hits=0, missing=0;
                for (int j=Math.Max(start,i-3);j<Math.Min(stop,i+4);j++)
                {
                    if (Math.Abs(V(j)-target)>=.38 || a[j].DimLevel!=0) continue;
                    hits++;
                    if (!a[j].Valid) missing++;
                }
                // An isolated dropout alone cannot confirm a one-axis save.
                if (sound<0 && hidden<2 && missing<2) continue;
                if (hits>=(sound<0?5:3)) { match=Math.Max(match,i); break; }
            }
        }
        return match;
    }

    // A coin/diamond pickup may survive a death even without a flag.
    // Require two stable plateaus in the attempt AND confirmation after respawn.
    static int Pickup(List<Sample> a, int start, int stop, int spawn, int end, bool second)
    {
        int Value(int i) => second ? a[i].Item2 : a[i].Item1;
        int after = Math.Min(end, spawn + 18), candidate = -1, votes = 0;
        for (int i = spawn; i < after; i++)
        {
            int value = Value(i);
            if (value < 0) continue;
            if (votes == 0) candidate = value;
            votes += value == candidate ? 1 : -1;
        }
        if (candidate <= 0) return -1;
        int matches = 0;
        for (int i = spawn; i < after; i++) if (Value(i) == candidate) matches++;
        if (matches < 7 || matches * 3 < (after - spawn) * 2) return -1;
        // On a very short attempt the previous value can be visible mostly
        // during the respawn animation. The increment itself must be in play.
        int earlier = 0;
        for(int i=Math.Max(0,start-12);i<start;i++)
            if (Value(i)==candidate-1 && a[i].Count==a[start].Count) earlier++;
        for (int i = start; i < stop; i++)
        {
            int value = Value(i);
            if (value == candidate && earlier >= 7)
            {
                // A collectible may be picked up just two frames before
                // impact. Confirm the change through the death animation.
                int stable = 0, before = 0;
                for (int j = i; j < Math.Min(i + 9, end); j++)
                {
                    if (Value(j) != candidate) continue;
                    if (j < stop) before++;
                    if (++stable < 6 || before < 2) continue;
                    if (before >= 6) return i;
                    // An already-edited video can jump to a different attempt
                    // before the death counter stabilizes. Only bridge the
                    // impact if the pickup is visible in the preceding run.
                    int count = a[i].Count;
                    if (count < 0) break;
                    int sameRun = 0;
                    for (int k = Math.Max(start, i - 12); k < i; k++)
                        if (a[k].Count == count && Value(k) == candidate - 1) sameRun++;
                    if (sameRun >= 4) return i;
                    break;
                }
            }
            if (value == candidate - 1) earlier++;
            if (i>=12 && Value(i-12)==candidate-1 && (i-12>=start || a[i-12].Count==a[start].Count)) earlier--;
        }
        return -1;
    }
    // The next switch can be one block past the coin. While the player keeps
    // moving, allow the action to finish, without entering a death animation.
    static int AfterPickup(List<Sample> a,int at,int end,int stop)
    {
        int limit=Math.Min(stop-1,at+H);
        if (end>=limit || at+3>=limit) return end;
        var p=a[at];
        for(int i=at+3;i<limit;i++){
            if (a[i].Count<0 || a[i].DimLevel>0) continue;
            bool Moving(double x,double y,double u,double v)=>x>=0 && y>=0 && u>=0 && v>=0 &&
                Math.Abs(x-y) is >=.48 and <3 && Math.Abs(y-u)<.38 && Math.Abs(u-v)<.38;
            if (Moving(p.X,a[i].X,a[i-1].X,a[i-2].X) || Moving(p.Y,a[i].Y,a[i-1].Y,a[i-2].Y))
                return Math.Max(end,Math.Min(limit,i+H/2));
            if(i>=at+9) break;
        }
        return end;
    }

    // After collecting an item the player may have to repeat the same jumps.
    // Join at the landing only when the respawn, inventory and approach agree.
    static int RepeatedApproach(List<Sample> a, int first, int end, int next, int limit)
    {
        if (end - first <= H || limit - next < H || end > next) return next;
        var landing = a[end - 1];
        bool SameItems(Sample p) => p.Item1 == landing.Item1 && p.Item2 == landing.Item2;
        if (!landing.Valid || landing.Count < 0 || Math.Max(landing.Item1, landing.Item2) < 1 ||
            a[next].Dist(landing) < 1 || !Enumerable.Range(0, 8).Any(i => a[first+i].Dist(a[next]) < .22) ||
            Enumerable.Range(next, 18).Count(i => SameItems(a[i])) < 12) return next;
        int until = Math.Min(limit, next + end - first + H * 2);
        for (int i = next; i < until; i++)
        {
            if (a[i].Count == -1) break;
            if (i < next + H || !SameItems(a[i]) || a[i].Dist(landing) > .13) continue;
            if (Enumerable.Range(i, 8).Count(j => SameItems(a[j]) && a[j].Dist(landing) <= .13) < 6) continue;
            int matches = 0;
            for (int j = 1; j <= H; j++)
                if (a[end-1-j].Dist(landing) > .5 && a[end-1-j].Dist(a[i-j]) < .68) matches++;
            if (matches >= 7) return i;
        }
        return next;
    }

    static bool SceneFade(List<Sample> a, int from, int to)
    {
        if (from < 3 || to + 2 >= a.Count || to - from < H / 2 || to - from > H * 3) return false;
        // A room transition dims progressively. A brief Esc/Tab overlay
        // keeps the HUD at a constant brightness, even when it hides a move.
        int peak = 0, fall = 0, ticks = 0;
        for (int i = from; i < Math.Min(to, from + H); i++)
        {
            int v = a[i].DimLevel;
            if (v == 0) continue;
            peak = Math.Max(peak, v); fall = Math.Max(fall, peak - v); ticks++;
        }
        return ticks >= 6 && fall >= 64;
    }

    // The HUD can blink once while the room is lighting back up.
    // Never collect evidence across a second gap, menu or result screen.
    static int EdgeLength(List<Sample> a, int first, int step, int limit)
    {
        int n = 0;
        bool skipped = false;
        for (; n < limit; n++)
        {
            int i = first + n*step;
            if ((uint)i >= (uint)a.Count || a[i].Result) break;
            if (a[i].Count != -1) continue;
            if (skipped || n == 0 || (uint)(i+step) >= (uint)a.Count || a[i+step].Count < 0) break;
            skipped = true;
        }
        return n;
    }

    // During a fade the clock can outlast the skull by a frame or two.
    // Vote only at the edge of a transition, without altering the samples
    // used for locating short deaths or carrying a count across a menu.
    internal static int EdgeCount(List<Sample> a, int first, int step)
    {
        int n = EdgeLength(a,first,step,8), candidate = -1, balance = 0, valid = 0;
        for (int j = 0; j < n; j++)
        {
            int value = a[first + j*step].Count;
            if (value < 0) continue;
            valid++;
            if (balance == 0) candidate = value;
            balance += value == candidate ? 1 : -1;
        }
        int votes = 0;
        for (int j = 0; j < n; j++)
            if (a[first + j * step].Count == candidate) votes++;
        return candidate >= 0 && votes >= 4 && votes * 2 > valid ? candidate : -1;
    }

    // If the first life in the new room ends during loading there may be
    // no audible save. Require a stationary entry, fade to black and back,
    // and repeated readings of the new position and incremented count.
    static bool PortalArrival(List<Sample> a, int from, int to, int count, Sample before)
    {
        if (from < 5 || !before.Valid) return false;
        int stationary = 0;
        for (int i = from-5; i < from; i++)
            if (a[i].Dist(before) <= .2) stationary++;
        if (stationary < 4) return false;
        int dark = 0, rising = 0, peak = 0;
        for (int i = from; i < to; i++)
        {
            int level = a[i].DimLevel;
            if (level == 0) { dark++; continue; }
            if (dark < 2 || level <= peak) continue;
            peak = level; rising++;
        }
        if (rising < 5 || peak < 120) return false;
        int limit = Math.Min(to+20,a.Count);
        for (int i = to; i < limit && a[i].Count != -1; i++)
        {
            if (a[i].Count != count+1 || !a[i].Valid || a[i].Dist(before) < 2) continue;
            int nearby = 0;
            for (int j = i; j < limit && a[j].Count != -1; j++)
                if (a[j].Count == count+1 && a[j].Dist(a[i]) < .9 && ++nearby >= 5) return true;
        }
        return false;
    }

    // Find two mutually consistent readings per axis on the SAME side
    // of the fade. A missing Y must not discard a clean X (or vice versa).
    static Sample EdgePosition(List<Sample> a, int first, int step)
    {
        int length = EdgeLength(a,first,step,5);
        double Read(bool horizontal)
        {
            double V(int i) => horizontal ? a[i].X : a[i].Y;
            for (int j = 0; j+1 < length; j++)
            {
                int i = first + j*step;
                if (a[i].Count == -1) continue;
                double x = V(i);
                if (x < 0) continue;
                for (int k = j+1; k < length; k++)
                {
                    int n = first + k*step;
                    if (a[n].Count == -1) continue;
                    if (Math.Abs(x-V(n)) < .6) return x;
                }
            }
            return -1;
        }
        return new(a[first].Count, Read(true), Read(false));
    }

    static bool RoomChange(List<Sample> a, int from, int to, int[] cues, out bool sameLife)
    {
        var before = EdgePosition(a,from-1,-1); var after = EdgePosition(a,to,1);
        sameLife = false;
        int count = EdgeCount(a,from-1,-1);
        if (count < 0 && before.Count >= 0 && a[from-2].Count == before.Count) count = before.Count;
        if (count < 0) return false;
        // A label can disappear off the edge when the new room loads.
        // On a single axis require a larger, independently repeated move.
        static bool Shift(double x, double y) => x >= 0 && y >= 0 && Math.Abs(x-y) >= 2;
        if (before.Valid && after.Valid ? before.Dist(after) < 1 :
            !Shift(before.X,after.X) && !Shift(before.Y,after.Y)) return false;
        int next = EdgeCount(a,to,1);
        sameLife = next == count || next < 0 && after.Count == count &&
                   (a[to+1].Count == count || a[to+2].Count == count);
        if (sameLife) return true;
        // A visible arrival can independently confirm the room change.
        // Keep the user's audio threshold for the sound-based path.
        int cue = Array.BinarySearch(cues, from + (to-from)/2);
        if (cue < 0) cue = ~cue;
        if (cue >= cues.Length || cues[cue] > to + 2) return PortalArrival(a,from,to,count,before);
        int matches = 0;
        for (int i = to; i < Math.Min(to + 16, a.Count); i++)
            if (a[i].Count == count+1 && a[i].Valid && ++matches >= 4) return true;
        return false;
    }

    // Some portals have no fade. A large jump during one life is progress
    // only when both sides are stable and the next respawn confirms the exit.
    static int Portal(List<Sample> a,int start,int stop,Sample spawn)
    {
        if(!spawn.Valid || stop-start<12) return -1;
        for(int i=stop-5;i>=start+6;i--){
            var p=a[i];
            if(p.Count<0 || !p.Valid || p.Dist(spawn)>.85 || !a[i-1].Valid || p.Dist(a[i-1])<6)continue;
            // A missing decimal point on one line may shift that axis by
            // tens of tiles while the other axis continues the same jump.
            if(Math.Abs(p.X-a[i-1].X)<.5 || Math.Abs(p.Y-a[i-1].Y)<.5)continue;
            if (a[i-1].Dist(spawn)<6 || a[start].Dist(spawn)<1) continue;
            bool stable=true;
            for(int j=i-4;j<=i+4;j++)
                if(a[j].Count!=p.Count || a[j].DimLevel!=0 ||
                    (j<i?a[i-1]:p).Dist(a[j])>1){stable=false;break;}
            if(stable)return Math.Min(i+7,stop-1);
        }
        return -1;
    }

    // Make this decision before the one-second session filter. The playable
    // HUD in a new room may only be readable for a fraction of a second.
    static (Dictionary<int, Ending> wins, HashSet<int> bridges, int room, List<int> exits) Endings(List<Sample> a, int[] cues)
    {
        Dictionary<int, Ending> wins = [];
        HashSet<int> bridges = [];
        List<int> exits = [];
        int room = -1, roomStart = -1, landing = -1;
        for (int i = 0; i < a.Count;)
        {
            while (i < a.Count && a[i].Count == -1) i++;
            if (i == a.Count) break;
            int start = i;
            while (i < a.Count && a[i].Count != -1) i++;
            int end = i;
            while (i < a.Count && a[i].Count == -1) i++;
            if (end - start < 3) continue;
            room = -1;
            if (ResultDuring(a, end, i) is { } result)
            {
                wins[end] = result;
                if (landing == start && end - start <= H * 4) bridges.Add(start);
            }
            else if (landing == start && Settled(a, start, end))
            {
                room = end; roomStart = start;
            }
            landing = -1;
            if (!SceneFade(a,end,i)) continue;
            // The trophy room sometimes flashes a partial HUD for only a
            // handful of frames, interleaved with blanks. Associate its
            // rating with the full run before the fade, even off the map.
            int j = i, count = EdgeCount(a,end-1,-1);
            if (count < 0) count = a[end-1].Count;
            bool seen = false, changed = false;
            for (; j < a.Count && j < i + H/2 && !a[j].Result; j++)
            {
                if (a[j].Count == count && count >= 0) seen = true;
                else if (a[j].Count >= 0 && j > i && a[j-1].Count == a[j].Count) changed = true;
            }
            if (seen && !changed && j < a.Count && a[j].Result)
            {
                int limit = j;
                while (limit < a.Count && a[limit].Count == -1) limit++;
                if (ResultDuring(a, j, limit) is { } flash) { wins[end] = flash; continue; }
            }
            if (RoomChange(a, end, i, cues, out bool sameLife))
            {
                exits.Add(end);
                // Only a living arrival can extend the successful run.
                if (sameLife) landing = i;
            }
        }
        if (room >= 0) bridges.Add(roomStart);
        return (wins, bridges, room, exits);
    }

    public static Plan Build(List<Sample> a, List<double> sounds, Settings? options = null, bool reviewTail = false, Sample? nextStart = null)
    {
        var cfg = options ?? new();
        a = CleanReadings(a);
        if (!cfg.UseAudio) sounds = [];
        var cueFrames = sounds.Select(time => (int)Math.Round(time * H)).Order().ToArray();
        int cursor = 0;
        List<Cut> clips = []; int deaths = 0;
        Dictionary<int,(int back, int sessionEnd)> rollbacks = [];
        Cut? pending = null;
        var sessions = new List<(int start, int end)>();
        var (wins, bridges, room, exits) = Endings(a, cueFrames);
        int exitIndex=0;
        int firstWin = wins.Count == 0 ? int.MaxValue : wins.Keys.Min();
        const int dropout = 10;
        int menuLimit = (int)Math.Round(Math.Clamp(cfg.MenuSeconds, 0, 5) * H);
        // Decide before rejecting short sessions. A brief move between two
        // menus can otherwise disappear even if both pauses are very short.
        for (int i = 0; i < a.Count;)
        {
            if (a[i].Count == -1) { i++; continue; }
            int s = i, e = i, menuFrames = 0, valid = 0;
            i++;
            while (i < a.Count)
            {
                while (i < a.Count && a[i].Count == -1) i++;
                if (i == a.Count) break;
                int missing = i - e - 1;
                if (missing > 0 && wins.ContainsKey(e + 1)) break;
                if (missing > 0 && bridges.Contains(i)) menuFrames += missing;
                else if (missing > Math.Max(menuLimit, dropout)) break;
                else if (missing > 0 && menuLimit > 0 && MenuBetween(a, e, i))
                {
                    if (missing > menuLimit) break;
                    menuFrames += missing;
                }
                else if (missing > dropout) break;
                if (a[e].Valid) valid++;
                e = i++;
            }
            if (e - s >= H && valid > Math.Max(H, e - s - menuFrames) * .36)
            {
                // After voting, the level browser can show a stationary
                // zero-death HUD. Leave later genuine gameplay eligible.
                if (s > firstWin && !wins.ContainsKey(e + 1) &&
                    a[e].Count == 0 && Settled(a, s, e + 1)) continue;
                sessions.Add((s, e + 1));
            }
        }
        List<(int l, int r)> gaps = [];
        for (int i = sessions.Count - 1; i > 0; i--)
        {
            var l = sessions[i - 1]; var r = sessions[i];
            var before = a.GetRange(Math.Max(l.start, l.end - 30), Math.Min(30, l.end - l.start)).Select(q => q.Count).GroupBy(n => n).MaxBy(g => g.Count())!.Key;
            var after = a.GetRange(r.start, Math.Min(30, r.end - r.start)).Select(q => q.Count).GroupBy(n => n).MaxBy(g => g.Count())!.Key;
            if (!wins.ContainsKey(l.end) && before > 0 && before == after && r.start - l.end < H * 60)
            {
                gaps.Add((l.end, r.start)); sessions[i - 1] = (l.start, r.end); sessions.RemoveAt(i);
            }
        }
        gaps.Reverse();
        foreach (var (s, e) in sessions)
        {
            var events = Deaths(a, s, e); deaths += events.Count;
            int start = s;
            void Add(int left, int right, string why)
            {
                left = Math.Max(s, left);
                if (right - left < 8) return;
                // A respawn may have a brief HUD glitch and a lingering skull.
                // Skip the idle time only if the player has not started moving.
                int move = left;
                if (left > s && right - left > H && a[left].Dist(a[left+7]) < .5 &&
                    Enumerable.Range(1, 6).All(j => a[left+j].Dist(a[left+7]) < .2)) move += 7;
                var rest = a[move];
                while (move < right - 5 && (a[move].Dist(rest) < .08 ||
                    left > s && a[move].Dist(rest) < .2 && a[move+1].Dist(rest) < .08)) move++;
                if (move - left > (left > s ? H : H * 2) && right - move + 8 >= cfg.Minimum * H) left = move - 8;
                if (right - left < cfg.Minimum * H && why is not ("换房通过" or "收集进度" or "极限存档")) return;
                foreach (var gap in gaps)
                {
                    if (gap.l >= right) break;
                    if (gap.r <= left) continue;
                    // A short idle respawn just before switching away can
                    // otherwise become a standalone fragment of a later win.
                    bool idle = gap.l > left && gap.l-left <= H*2 && a[left].Dist(a[gap.r]) < .18 &&
                        exits.BinarySearch(gap.l) < 0 &&
                        !Enumerable.Range(left,gap.l-left).Any(j => a[j].Valid && a[j].Dist(a[left]) > .3);
                    if (!idle && gap.l - left >= 8) clips.Add(new(left / (double)H, gap.l / (double)H, "连续通过"));
                    left = gap.r;
                }
                if (right - left >= 8) clips.Add(new(left / (double)H, right / (double)H, why));
            }
            Sample origin = Stable(a, start, e);
            for (int k = 0; k <= events.Count; k++)
            {
                bool last = k == events.Count;
                var ev = last ? new Event(e, e, new Sample(-1, -1, -1), -1) : events[k];
                int stop = ev.Death;
                if (start >= stop) { start = ev.Spawn; origin = ev.Pos; continue; }
                if (!last && ev.Spawn == e && e == sessions[^1].end && stop-start >= cfg.Minimum*H)
                {
                    int movement = 0;
                    for (int j=start+1; j<stop; j++)
                        if (a[j-1].Dist(a[j]) is >.02 and <.7 && ++movement >= 5)
                        {
                            pending = new(start/(double)H, stop/(double)H, "等待复活");
                            break;
                        }
                }
                int until=k+1<events.Count?events[k+1].Death:e;
                int at = -1; string reason = "存档音";
                while (cursor < cueFrames.Length && cueFrames[cursor] < stop)
                {
                    int f = cueFrames[cursor++];
                    if (f < start + 7 || a[f].DimLevel > 0) continue;
                    var pos = Stable(a, f, stop);
                    if (!pos.Valid)
                    {
                        // A foreground particle or a scrolling message can hide the
                        // coordinates at the audio peak. Stay within this attempt.
                        for (int delta = 1; delta <= 4 && !pos.Valid; delta++)
                        {
                            if (f - delta >= start && a[f - delta].Valid) pos = a[f - delta];
                            else if (f + delta < stop && a[f + delta].Valid) pos = a[f + delta];
                        }
                    }
                    if (!pos.Valid){
                        if (cfg.UseCoords && !last && PartialCheckpoint(a,start,stop,ev.Spawn,until,cfg.Radius,f)>=0)
                        { at=f; reason="存档音 + 坐标"; }
                        continue;
                    }
                    if (pos.Dist(origin) < cfg.Radius) continue;
                    if (at >= 0 && pos.Dist(a[at]) < cfg.Radius)
                    {
                        if (f - at < 24 && a[start].Count == 0) at = f;
                        continue;
                    }
                    if (Enumerable.Range(start, Math.Min(6, f - start)).Any(i => a[i].Dist(pos) < cfg.Radius * .8)) continue;
                    if (at >= 0 && f - at < 21 && a[f - 1].Dist(pos) > .6) continue;
                    at = f;
                }
                if (cfg.UseCoords && !last && ev.Pos.Valid && ev.Pos.Dist(origin) > cfg.Radius && stop - start >= 10)
                {
                    bool corroborated = k + 1 < events.Count && ev.Pos.Dist(events[k + 1].Pos) < .52;
                    // A very short first retry can hide the next spawn.
                    // Require another return to the same flag within a second.
                    if (!corroborated && k+2 < events.Count && events[k+2].Death-events[k+1].Spawn <= H &&
                        events[k+1].Death-ev.Spawn <= H && ev.Pos.Dist(events[k+2].Pos) < .52)
                        corroborated = true;
                    int match = -1, fallback = -1;
                    double min = .53, fallbackDistance = .53;
                    for (int i = start + 6; i < stop - 1; i++)
                    {
                        double d = ev.Pos.Dist(a[i]);
                        if (d >= min) continue;
                        if (a[i].Dist(a[i+1]) < .52) { match = i; min = d; }
                        else if (corroborated && d < fallbackDistance && !a[i+1].Valid &&
                                 i+2 < stop && a[i].Dist(a[i+2]) < .55)
                        {
                            fallback = i;
                            fallbackDistance = d;
                        }
                    }
                    // A missing sample can rescue an otherwise lost approach,
                    // but must not outrank two adjacent readings at the flag.
                    if (match < 0) { match = fallback; min = fallbackDistance; }
                    if (match > 0 && (min < .23 || corroborated))
                    {
                        if (at >= 0 && Math.Abs(match - at) < H)
                        {
                            // Two flags can be less than a second apart. Do not
                            // cut at the first sound when the next spawn is later.
                            if (match>at && a[at].Valid && ev.Pos.Dist(a[at])>cfg.Radius) at=match;
                            reason = "存档音 + 坐标";
                        }
                        else if (match > at && match - start >= H * .55 && (corroborated || min < .13) &&
                         !Enumerable.Range(start, Math.Min(8, match - start)).Any(i => a[i].Dist(ev.Pos) < cfg.Radius * .8))
                        { at = match; reason = "复活坐标"; }
                    }
                }
                if (cfg.UseCoords && !last && at<0 && stop-start>=H*.55)
                {
                    int partial=PartialCheckpoint(a,start,stop,ev.Spawn,until,cfg.Radius);
                    if (partial>=0) { at=partial; reason="复活坐标"; }
                }
                // A flag can turn green just before impact, with its sound arriving
                // several frames later. Only attach it to the preceding run if the
                // new checkpoint matches the approach and differs from the origin.
                bool immediate = !last && cursor < cueFrames.Length && cueFrames[cursor] - stop <= 5 &&
                    stop - start >= 10 && ev.Pos.Valid && origin.Valid && ev.Pos.Dist(origin) > cfg.Radius &&
                    (Enumerable.Range(stop - 4, 4).Any(i => a[i].Dist(ev.Pos) < .95) ||
                     k+1<events.Count && ev.Pos.Dist(events[k+1].Pos)<.35 &&
                     Enumerable.Range(stop-9,9).Any(i=>a[i].Dist(ev.Pos)<1.8));
                if (immediate) { cursor++; at = stop - 1; reason = "极限存档"; }
                int item = -1;
                if (!last)
                {
                    item = Math.Max(Pickup(a, start, stop, ev.Spawn, e, false), Pickup(a, start, stop, ev.Spawn, e, true));
                    // A noisy impact position can also look like a checkpoint.
                    // Preserve a confirmed pickup through same-start deduplication.
                    if (item >= 0 && item >= at - 3) { at = Math.Max(at,item); reason = "收集进度"; }
                }
                bool terminal = last && e == sessions[^1].end;
                // A room exit in the middle of a recording is progress too.
                // Keep the route up to the fade, including switch activation,
                // even when the next room begins with a failed attempt.
                while(exitIndex<exits.Count && exits[exitIndex]<=start) exitIndex++;
                int exit=-1;
                while(exitIndex<exits.Count && exits[exitIndex]<=stop) exit=exits[exitIndex++];
                // A checkpoint at the entrance belongs to the transition.
                // Don't append a stationary sliver of the next failed life.
                if (exit >= 0 && at >= exit && !last && reason == "复活坐标")
                {
                    int first = exit;
                    while (first < at && a[first].Count == -1) first++;
                    if (at-first <= H/2 && a[at].Dist(ev.Pos) < .3 &&
                        !Enumerable.Range(first,at-first).Any(j => a[j].Valid && a[j].Dist(ev.Pos) > .65))
                        at = -1;
                }
                if(!last && cfg.UseCoords && exit<0) exit=Portal(a,start,stop,ev.Pos);
                int finish = e;
                if (terminal)
                {
                    while (finish > start + 2 && a[finish - 1].Dist(a[e - 1]) < .05) finish--;
                    finish = e - finish > H * 3 ? finish + H : e;
                }
                bool continued = terminal && nextStart is { } next && next.Count == a[e - 1].Count &&
                    next.Dist(a[e - 1]) < .18 && origin.Valid && next.Dist(origin) > cfg.Radius &&
                    Settled(a, Math.Max(start, e - 9), e);
                if (last && wins.TryGetValue(e, out var win))
                {
                    int before = clips.Count;
                    Add(start, win.End, "通关界面");
                    if (win.Resume > 0 && clips.Count > before)
                        clips.Add(new(win.Resume / (double)H, win.Until / (double)H, "通关结算"));
                }
                else if (terminal && (e == room || continued))
                {
                    Add(start, finish, continued ? "跨录屏接续" : "换房通过");
                }
                else if (terminal && cfg.Tail && (!reviewTail || at < 0) && e - start >= H * .6)
                {
                    if (finish - start > H * .55 && (start == s || Enumerable.Range(start, finish - start).Any(i => a[i].Valid && a[i].Dist(origin) > .65)))
                    {
                        int first = clips.Count;
                        Add(start, finish, reviewTail ? "收尾待确认" : "末段 · 请确认");
                        if (reviewTail) for (int t = first; t < clips.Count; t++) clips[t].Keep = false;
                    }
                }
                else if (exit>at)
                {
                    Add(start,exit,"换房通过");
                }
                else if (at >= 0)
                {
                    bool atImpact = immediate || reason == "收集进度" && stop - at <= 6;
                    int end=Math.Min(stop - (last ? 0 : atImpact ? 1 : 2), at + (int)Math.Round(cfg.Pad * H));
                    if (reason=="收集进度") end=AfterPickup(a,at,end,stop);
                    int before = clips.Count;
                    Add(start,end,reason);
                    if (!last && cfg.UseCoords && item < 0 && exit < 0 && !immediate && clips.Count == before+1 &&
                        at >= start && a[at].Dist(ev.Pos) < .55)
                    {
                        int back = Rollback(a,events,k,cueFrames,cfg.Radius);
                        if (back >= 0) rollbacks[before] = (back, e);
                    }
                }
                start = ev.Spawn; origin = ev.Pos;
            }
        }
        // If the next successful run starts from the same point, this was a detour.
        for (int i = clips.Count - 2; i >= 0; i--)
        {
            var current = clips[i]; var next = clips[i + 1];
            if (!current.Keep || !next.Keep || current.Reason is "连续通过" or "通关界面" or "通关结算" or "收集进度" or "极限存档" or "换房通过" ||
                next.Reason == "通关结算" || next.Start - current.End < .25) continue;
            int u = (int)Math.Round(current.Start * H), v = (int)Math.Round(next.Start * H);
            bool reverted = rollbacks.TryGetValue(i, out var undo) && undo.back <= v && v < undo.sessionEnd &&
                a[v].Dist(a[undo.back]) < .4;
            if ((reverted || current.Length < 8 && current.Reason != "存档音 + 坐标") &&
               Enumerable.Range(u, Math.Min(6, a.Count - u)).Count(k =>
               Enumerable.Range(v, Math.Min(6, a.Count - v)).Count(l => a[k].Dist(a[l]) < cfg.Radius * .55)>=2)>=3) clips.RemoveAt(i);
        }
        for (int i = 1; i < clips.Count; i++)
        {
            var prior = clips[i - 1]; var follow = clips[i];
            if (prior.Reason != "收集进度" || !follow.Keep || follow.Reason is "通关结算" or "连续通过") continue;
            int start = (int)Math.Round(follow.Start * H);
            int limit = (int)Math.Floor((follow.End - Math.Max(.65, cfg.Minimum)) * H);
            int join = RepeatedApproach(a, (int)Math.Round(prior.Start * H), (int)Math.Round(prior.End * H), start, limit);
            if (join > start && !cueFrames.Any(f => f >= start && f < join))
                clips[i] = follow with { Start = join / (double)H };
        }
        return new(clips, deaths, sounds.Count) { PendingAttempt = pending };
    }

    // Audit the proposed joins against the uncut samples. These intervals are
    // insurance, not confirmed wins: never splice a whole gap into the movie.
    internal static List<Cut> ProgressGaps(List<Sample> a,IEnumerable<Cut> clips)
    {
        var kept=clips.Where(c=>c.Keep).OrderBy(c=>c.Start).ToArray();
        List<Cut> result=[];
        for(int i=1;i<kept.Length;i++)
        {
            var prior=kept[i-1];var next=kept[i];
            int l=Math.Clamp((int)Math.Round(prior.End*H),0,a.Count);
            int r=Math.Clamp((int)Math.Round(next.Start*H),0,a.Count);
            if (l<6 || r-l<8 || r+6>a.Count || next.Reason=="通关结算") continue;
            bool Collected(bool second)
            {
                int V(int f)=>second?a[f].Item2:a[f].Item1;
                int before=-1,after=-1;
                for (int j=l-1;j>=l-6;j--)
                    if (V(j)>=0 && Enumerable.Range(l-6,6).Count(t=>V(t)==V(j))>=3) {before=V(j);break;}
                if(before<0)return false;
                for (int j=r;j<r+6;j++)
                    if (V(j)>=0 && Enumerable.Range(r,6).Count(t=>V(t)==V(j))>=4) {after=V(j);break;}
                if (after<=before) return false;
                // Reject a pickup which happens only in the incoming clip.
                int n=0;
                for(int j=l;j<r;j++)
                    if (V(j)>before && V(j)<=after && ++n>=5) return true;
                return false;
            }
            bool SkippedFlag()
            {
                if (r-l<H/2 || prior.Reason is not ("存档音" or "存档音 + 坐标" or "极限存档" or "复活坐标")) return false;
                var spawn=a[r+2];
                if(!spawn.Valid || spawn.Count<0 || Enumerable.Range(r,6).Count(t=>a[t].Dist(spawn)<.42)<3) return false;
                int from=Math.Max(0,l-H/2),readable=0;
                for(int j=from;j<l;j++){
                    if (a[j].Dist(spawn)<1.1) return false;
                    if (a[j].Valid && a[j].Count>=0 && a[j].Count<spawn.Count) readable++;
                }
                if(readable<4)return false;
                // Reach the new position on a previous life, not just in the
                // respawn animation immediately preceding the incoming cut.
                for(int j=l;j<r-4;j++)
                    if (a[j].Count>=0 && a[j].Count<spawn.Count && a[j].Dist(spawn)<.47 &&
                        a[j+1].Dist(spawn)<.52 && a[j+2].Dist(spawn)<.62) return true;
                return false;
            }
            bool item=Collected(false)||Collected(true);
            if(item || SkippedFlag()) result.Add(new(prior.End,next.Start,item?"收集进度变化":"复活点变化"));
        }
        return result;
    }
}
