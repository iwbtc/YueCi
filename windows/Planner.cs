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
record Plan(List<Cut> Clips, int Deaths, int Sounds);
record Settings(double Threshold = .75, double Radius = .72, double Pad = .23, double Minimum = .65, bool Tail = true, bool UseAudio = true, bool UseCoords = true);
static class Planner
{
    const int H = Reader.Hz;
    record Node(int Start, int End, int Num, int Score, Node? Prev);
    record Event(int Death, int Spawn, Sample Pos, int Count);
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
    static int Respawn(List<Sample> a, int death, int limit)
    {
        int bound = Math.Min(limit - 1, death + 36);
        if (bound <= death) return death;
        bool instant = death > 0 && a[death - 1].Valid && a[death].Dist(a[death - 1]) > .50 &&
          a[death].Dist(a[death + 1]) < .32 && (death < 2 || a[death - 2].Dist(a[death - 1]) < .46);
        // On impact the coordinates freeze, then jump to the checkpoint.
        for (int j = death + 1; j <= bound; j++)
        {
            if (!a[j].Valid || a[death].Dist(a[j]) < .15) continue;
            if (j + 1 < limit && a[death].Dist(a[j + 1]) < .12) continue;
            if (j + 2 < limit && a[j].Dist(a[j + 1]) > .55 && a[j + 1].Dist(a[j + 2]) < .4) continue;
            if (j + 3 < limit && a[j].Dist(a[j + 1]) > .55 && a[j + 1].Dist(a[j + 2]) > .55 && a[j + 2].Dist(a[j + 3]) < .4) continue;
            if (instant && (a[death].Dist(a[j]) < .48 || j - death < 3)) return death;
            if (j + 2 < limit && a[j].Dist(a[j + 1]) < .02)
            {
                int k = j + 2;
                while (k < bound && a[j].Dist(a[k]) < .02) k++;
                if (k - j >= 4 && k < bound && a[k].Dist(a[j]) > .6 && a[k + 1].Dist(a[j]) > .6)
                {
                    if (a[k].Dist(a[k + 1]) > .6 && k + 2 < limit && a[k + 1].Dist(a[k + 2]) < .4) return k + 1;
                    return k;
                }
            }
            return j;
        }
        return instant ? death : Math.Min(bound, death + 10);
    }
    static Sample Stable(List<Sample> a, int index, int end)
    {
        if (index + 2 < end && (!a[index].Valid || (a[index].Dist(a[index + 1]) > 1 && a[index + 1].Dist(a[index + 2]) < .5))) return a[index + 1];
        return a[index];
    }
    static List<Event> Deaths(List<Sample> a, int start, int end)
    {
        var nodes = Track(a, start, end); List<Event> result = [];
        for (int j = 1; j < nodes.Count; j++)
        {
            var old = nodes[j - 1]; var cur = nodes[j];
            int d = cur.Start;
            if (cur.Num <= old.Num || cur.Num - old.Num > 5) continue;
            // Fill gaps when the counter was briefly hidden by effects.
            for (int k = old.Num + 1; k < cur.Num; k++)
            {
                int best = -1; double score = -1;
                for (int i = old.End; i < d - 4; i++)
                {
                    if (!a[i].Valid || i > start && a[i].Dist(a[i - 1]) < .01) continue;
                    int z = Respawn(a, i, d);
                    if (z - i < 3 || a[z].Dist(a[i]) < .32) continue;
                    double s = Math.Min(z - i, 9) + Math.Min(4, a[z].Dist(a[i]));
                    if (s > score) { best = i; score = s; }
                }
                if (best < 0) break;
                int f = Respawn(a, best, d); result.Add(new(best, f, Stable(a, f, end), k)); old = old with { End = f + 1 };
            }
            int low = Math.Max(old.End, d - 26);
            while (d > low && a[d - 1].Dist(a[d]) < .012) d--;
            int next = j + 1 < nodes.Count ? nodes[j + 1].Start : end;
            int r = Respawn(a, d, next);
            result.Add(new(d, r, Stable(a, r, end), cur.Num));
        }
        return result;
    }
    public static Plan Build(List<Sample> a, List<double> sounds, Settings? options = null, bool reviewTail = false)
    {
        var cfg = options ?? new();
        if (!cfg.UseAudio) sounds = [];
        var cueFrames = sounds.Select(time => (int)Math.Round(time * H)).Order().ToArray();
        int cursor = 0;
        List<Cut> clips = []; int deaths = 0;
        var sessions = new List<(int start, int end)>();
        for (int i = 0; i < a.Count;)
        {
            if (a[i].Count == -1) { i++; continue; }
            int s = i, e = i;
            while (i < a.Count && i - e < 12) { if (a[i].Count != -1) e = i; i++; }
            if (e - s >= H && a.Skip(s).Take(e - s).Count(x => x.Valid) > (e - s) * .36) sessions.Add((s, e + 1));
        }
        List<(int l, int r)> gaps = [];
        for (int i = sessions.Count - 1; i > 0; i--)
        {
            var l = sessions[i - 1]; var r = sessions[i];
            var before = a.GetRange(Math.Max(l.start, l.end - 30), Math.Min(30, l.end - l.start)).Select(q => q.Count).GroupBy(n => n).MaxBy(g => g.Count())!.Key;
            var after = a.GetRange(r.start, Math.Min(30, r.end - r.start)).Select(q => q.Count).GroupBy(n => n).MaxBy(g => g.Count())!.Key;
            if (before > 0 && before == after && r.start - l.end < H * 60)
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
                left = Math.Max(s, left); right = Math.Min(e, right);
                if (right - left < 8) return;
                // Shorten long stationary waits at the beginning.
                int move = left;
                while (move < right - 5 && a[move].Dist(a[left]) < .08) move++;
                if (move - left > H * 2) left = move - 8;
                if (right - left < cfg.Minimum * H) return;
                foreach (var gap in gaps)
                {
                    if (gap.l >= right) break;
                    if (gap.r <= left) continue;
                    if (gap.l - left >= 8) clips.Add(new(left / (double)H, gap.l / (double)H, "连续通过"));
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
                int at = -1; string reason = "存档音";
                while (cursor < cueFrames.Length && cueFrames[cursor] < stop)
                {
                    int f = cueFrames[cursor++];
                    if (f < start + 7) continue;
                    var pos = Stable(a, f, e);
                    if (!pos.Valid || pos.Dist(origin) < cfg.Radius) continue;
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
                    int match = -1; double min = .53;
                    for (int i = start + 6; i < stop - 1; i++)
                    {
                        double d = ev.Pos.Dist(a[i]);
                        if (d < min && a[i].Dist(a[i + 1]) < .52) { match = i; min = d; }
                    }
                    if (match > 0 && (min < .23 || corroborated))
                    {
                        if (at >= 0 && Math.Abs(match - at) < H) reason = "存档音 + 坐标";
                        else if (match > at && match - start >= H * .95 && (corroborated || min < .13) &&
                         !Enumerable.Range(start, Math.Min(8, match - start)).Any(i => a[i].Dist(ev.Pos) < cfg.Radius * .8))
                        { at = match; reason = "复活坐标"; }
                    }
                }
                if (last && cfg.Tail && (!reviewTail || at < 0) && e == sessions[^1].end && e - start >= H * .6)
                {
                    int finish = e;
                    while (finish > start + 2 && a[finish - 1].Dist(a[e - 1]) < .05) finish--;
                    if (e - finish > H * 3) finish += H; else finish = e;
                    if (finish - start > H * .55 && (start == s || Enumerable.Range(start, finish - start).Any(i => a[i].Valid && a[i].Dist(origin) > .65)))
                    {
                        int first = clips.Count;
                        Add(start, finish, reviewTail ? "收尾待确认" : "末段 · 请确认");
                        if (reviewTail) for (int t = first; t < clips.Count; t++) clips[t].Keep = false;
                    }
                }
                else if (at >= 0)
                {
                    Add(start, Math.Min(stop - (last ? 0 : 2), at + (int)Math.Round(cfg.Pad * H)), reason);
                }
                start = ev.Spawn; origin = ev.Pos;
            }
        }
        // If the next successful run starts from the same point, this was a detour.
        for (int i = clips.Count - 2; i >= 0; i--)
        {
            var current = clips[i]; var next = clips[i + 1];
            if (!current.Keep || !next.Keep || current.Reason == "连续通过" || next.Start - current.End < .25) continue;
            int u = (int)Math.Round(current.Start * H), v = (int)Math.Round(next.Start * H);
            if (current.Length < 8 && Enumerable.Range(u, Math.Min(6, a.Count - u)).Any(k =>
               Enumerable.Range(v, Math.Min(6, a.Count - v)).Any(l => a[k].Dist(a[l]) < cfg.Radius * .55))) clips.RemoveAt(i);
        }
        return new(clips, deaths, sounds.Count);
    }
}
