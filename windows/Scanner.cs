namespace SpikeCut;
static partial class Media
{
    internal static (int Width,int Height) HudSize(Movie m,HudArea area) =>
        (Even(m.H * area.Zoom * area.Wide * Reader.Width / 800), Even(m.H * area.Zoom * Reader.Height / 800));
    internal static readonly string HudFilter = $"fps={Reader.Hz},scale={Reader.Width}:{Reader.Height}:flags=area,format=gray";
    const int StatisticsTail = 8 * Reader.Hz;
    // A fade into the trophy room can leave just one or two readable HUD
    // frames before voting. Require a real stretch of play before the fade.
    static bool BeforeRating(List<Sample> frames, int first)
    {
        if (first < 3) return false;
        var last = frames[first - 1];
        if (last.Count >= 0 && frames[first - 2].Count != -1 && frames[first - 3].Count != -1) return true;
        if (!last.Valid) return false;
        for (int j = first - 2; j >= Math.Max(2, first - 2 * Reader.Hz); j--)
        {
            int count = frames[j].Count;
            if (count >= 0 && frames[j - 1].Count == count && frames[j - 2].Count == count) return true;
        }
        return false;
    }

    static bool BriefRating(List<Sample> frames, int from, int to)
    {
        for (int i = from; i < to;)
        {
            if (!frames[i].Result) { i++; continue; }
            int start = i++;
            while (i < to && frames[i].Result) i++;
            // Also finish a run that straddles the probe boundary.
            if (i - start >= 2 || i == to) return i - start <= Reader.Hz / 2;
        }
        return false;
    }
    // Keep the main high-speed decode cropped to the HUD. Only read the
    // center of the screen where a plausible score overlay could start.
    internal static IEnumerable<(int From, int To)> ResultWindows(List<Sample> frames)
    {
        for (int i = 0; i < frames.Count;)
        {
            if (frames[i].Count != -1) { i++; continue; }
            int first = i, dim = 0;
            while (i < frames.Count && frames[i].Count == -1)
            {
                if (frames[i].DimLevel > 0) dim++;
                i++;
            }
            if (i - first < 2 || !BeforeRating(frames, first)) continue;
            // A stationary zero-death HUD also appears in the level browser.
            var last = frames[first - 1];
            if (last.Count == 0 && last.Valid && first >= Reader.Hz)
            {
                int j = first - 2;
                while (j >= 0 && frames[j].Count == 0 && last.Dist(frames[j]) < .05) j--;
                if (j < first - Reader.Hz && (j < 0 || frames[j].Count == -1)) continue;
            }
            // Skip brief interruptions with a readable dim HUD and a return
            // to the same attempt. Long or terminal gaps still get checked.
            if (i < frames.Count && i - first < 2 * Reader.Hz && (i - first <= 10 || dim >= .4 * (i - first))
                && frames[i].Count == frames[first - 1].Count) continue;
            int to = Math.Min(i, first + 5 * Reader.Hz);
            yield return (first, to);
            // The caller has now filled Result flags across all capture
            // blocks in this probe. A leaderboard can obscure voting for
            // several seconds. Only pay for another seek on a brief match.
            if (to < i && BriefRating(frames, first, to))
                yield return (to, Math.Min(i, first + Planner.ResultPopupFrames));
        }
        // Challenge results can freeze the coordinates without hiding the
        // HUD. Probe one stationary suffix after capture, never per block.
        if (frames.Count == 0 || frames[^1].Count < 0 || !frames[^1].Valid) yield break;
        var end = frames[^1];
        int from = frames.Count - 1;
        while (from > Math.Max(0, frames.Count - StatisticsTail) &&
               frames[from - 1].Count == end.Count && frames[from - 1].Dist(end) < .08) from--;
        if (frames.Count - from >= 6) yield return (from, frames.Count);
    }
    // A live capture can split a single panel across two files. Keep the
    // original HUD until the last block confirms a run on the global clock.
    internal static void ConfirmStatistics(List<Sample> frames)
    {
        for (int i = Math.Max(0, frames.Count - StatisticsTail); i < frames.Count;)
        {
            if (!frames[i].Result || frames[i].Count < 0) { i++; continue; }
            int first = i++;
            while (i < frames.Count && frames[i].Result && frames[i].Count >= 0) i++;
            for (int j = first; j < i; j++)
                frames[j] = i - first >= 3 ? new Sample(-1, -1, -1, 0, true) : frames[j] with { Result = false };
        }
    }
    internal static void ReadResults(Movie m, double zoom, List<Sample> frames, int offset, int from, int to, CancellationToken ct, double wide=1, (int W,int H)? viewport=null)
    {
        int side = Even(m.H * zoom / 2);
        int width = Even(side * wide);
        if (side < 2 || width < 2 || side > m.H || width > m.W || to <= from) return;
        bool statistics = frames[from].Count >= 0;
        int start = Math.Max(offset, from - 2);
        var (w,h) = viewport ?? (m.W,m.H);
        var filter = $"fps={Reader.Hz},crop={width}:{side}:{Math.Max(0,(w-width)/2)}:{Math.Max(0,(h-side)/2)},scale=150:150:flags=area,format=gray";
        try
        {
            Pipe(["-filter_threads","1","-ss",Num((start-offset)/(double)Reader.Hz),"-threads","4",
                "-i",m.File,"-map","0:v:0","-an","-vf",filter,"-threads:v","1","-frames:v",(to-start).ToString(),
                "-f","rawvideo","-"], stream =>
            {
                var gray = new byte[150 * 150];
                for (int i = start; i < to && stream.ReadAtLeast(gray, gray.Length, false) == gray.Length; i++)
                {
                    ct.ThrowIfCancellationRequested();
                    if (i >= from && (statistics ? ResultScreen.MatchStatistics(gray) : ResultScreen.Match(gray)))
                        frames[i] = frames[i] with { Result = true };
                }
                return true;
            }, ct);
        }
        catch (InvalidDataException) { ct.ThrowIfCancellationRequested(); } // Optional seek, keep HUD evidence on failure.
        if (statistics && to == frames.Count) ConfirmStatistics(frames);
    }
    internal static HudArea ResolveLayout(Movie m,int layout,CancellationToken ct) => layout switch
    {
        1 => new(0, 0, 1d),
        2 => new(Even((m.W - m.H * 1.6) / 2), 0, 1d),
        3 => new(0, 0, m.W / (m.H * 1.6)),
        _ => Layout(m, ct)
    };
    // Split at whole seconds so both decoders share the same 30 Hz time grid.
    static (List<Sample> frames, string label, bool stretched) Decode(Movie m, int layout, bool fast,
        Action<double, string> progress, CancellationTokenSource signal)
    {
        var ct = signal.Token;
        var area = ResolveLayout(m,layout,ct);
        var (x, y, z, wide) = area;
        const int hz = Reader.Hz;
        var (width, height) = HudSize(m, area);
        int cropR = m.W - width - x, cropB = m.H - height - y;
        if (cropR < 0 || cropB < 0) throw new Exception("这个画面比例无法按当前布局识别，请调整游戏布局。");
        bool gpu = m.Codec is "h264" or "hevc" or "av1";
        int cores = Environment.ProcessorCount;
        bool skip = fast && m.Fps >= 50 && m.Codec == "h264";
        bool hybrid = gpu && cores >= 10 && m.Seconds >= 75;
        // The CPU decodes a contiguous prefix, NVDEC handles the remainder.
        int split = hybrid ? (int)Math.Round(m.Seconds * Math.Clamp((skip ? .71 : .56) * Math.Sqrt(cores / 24d), .28, .8)) : 0;
        bool useGpu = gpu && (hybrid || cores < 10 || m.Codec != "h264");
        int threads = Math.Clamp(cores - 4, 2, 14);
        int[] counts = new int[2];
        object gate = new();
        double total = m.Seconds * hz;
        var timer = Stopwatch.StartNew();
        long lastUpdate = -300;
        bool gpuFailed = false;
        void Report(int slot, int count)
        {
            lock (gate)
            {
                counts[slot] = count;
                long now = timer.ElapsedMilliseconds;
                if (now - lastUpdate < 250) return;
                lastUpdate = now;
                double frames = counts[0] + counts[1];
                double rate = frames / hz / Math.Max(.1, timer.Elapsed.TotalSeconds);
                var device = useGpu && !gpuFailed ? (hybrid ? "CPU + GPU" : "GPU") : "CPU";
                var eta = now > 2000 && rate > 0 ? $"   ·   约剩 {TimeSpan.FromSeconds(Math.Max(1, (total - frames) / hz / rate)):mm\\:ss}" : "";
                progress(Math.Min(.985, frames / total * .985), $"识别中   ·   {device}   ·   {rate:F1} 倍速{eta}");
            }
        }
        List<Sample> ReadRange(bool hw, int begin, int seconds, int slot, bool quick)
        {
            List<string> args = ["-filter_threads", "1"];
            if (begin > 0) args.AddRange(["-ss", Num(begin)]);
            if (hw) args.AddRange(["-c:v", m.Codec + "_cuvid", "-crop", $"{y}x{cropB}x{x}x{cropR}"]);
            else
            {
                args.AddRange(["-threads", threads.ToString()]);
                if (quick) args.AddRange(["-skip_frame", "noref"]);
            }
            args.AddRange(["-i",m.File,"-map","0:v:0","-an","-vf",(hw?"":$"crop={width}:{height}:{x}:{y},")+
                    HudFilter,"-threads:v","1"]);
            if (seconds > 0) args.AddRange(["-frames:v", (seconds * hz).ToString()]);
            args.AddRange(["-f", "rawvideo", "-"]);
            return Pipe(args, s =>
            {
                var buffer = new byte[Reader.Size];
                var rows = new Reader.RowTracker();
                List<Sample> frames = new((int)Math.Clamp((seconds > 0 ? seconds : m.Seconds - begin) * hz + 4, 32, 500000));
                while (s.ReadAtLeast(buffer, buffer.Length, false) == buffer.Length)
                {
                    ct.ThrowIfCancellationRequested();
                    frames.Add(Reader.Read(buffer,rows));
                    if (frames.Count % 60 == 0) Report(slot, frames.Count);
                }
                ct.ThrowIfCancellationRequested();
                Report(slot, frames.Count);
                double target = seconds > 0 ? seconds : m.Seconds - begin;
                if (seconds > 0 && frames.Count != hz * seconds || frames.Count / (double)hz + 1 < target * .97 || frames.Count == 0)
                    throw new InvalidDataException("视频读取提前结束，请检查录屏是否完整。");
                return frames;
            }, ct);
        }
        List<Sample> Cpu(int begin, int seconds, int slot)
        {
            try { return ReadRange(false, begin, seconds, slot, skip); }
            catch (InvalidDataException) when (skip) { ct.ThrowIfCancellationRequested(); return ReadRange(false, begin, seconds, slot, false); }
        }
        List<Sample> frames;
        if (!useGpu) frames = Cpu(0, 0, 0);
        else
        {
            var other = Task.Run(() =>
            {
                try { return ReadRange(true, split, 0, 1, false); }
                catch (InvalidDataException) { ct.ThrowIfCancellationRequested(); lock (gate) { gpuFailed = true; counts[1] = 0; } return null; }
            }, ct);
            try { frames = split > 0 ? Cpu(0, split, 0) : []; }
            catch { signal.Cancel(); try { other.GetAwaiter().GetResult(); } catch { } throw; }
            var rest = other.GetAwaiter().GetResult() ?? Cpu(split, 0, 1);
            if (split == 0) frames = rest;
            else frames.AddRange(rest);
        }
        if (frames.Count(q => q.Count >= 0 && q.Valid) < Math.Min(25, frames.Count * .4))
            throw new FormatException("找不到左上角的死亡次数与 X、Y 坐标。请在参数中选择对应布局，并确认录屏中显示了这些信息。");
        progress(.985, "正在检查通关界面");
        foreach (var (from, to) in ResultWindows(frames))
            ReadResults(m, z, frames, 0, from, to, ct, wide);
        return (frames, $"定位 {x}, {y}  ·  {z:P0}" + (wide == 1 ? "" : "  ·  已还原 16∶10"), wide != 1);
    }
    public static List<(double, double)> MatchAudio(Movie m, SaveSample? effect, CancellationToken ct, bool cache)
    {
        if (!m.Audio) return [];
        ct.ThrowIfCancellationRequested();
        var id = cache ? ScanCache.Key(m, "sound", effect) : null;
        var known = ScanCache.Sounds(id);
        if (known != null) return known;
        var hits = Audio(m, effect, ct);
        ct.ThrowIfCancellationRequested();
        if (id != null && id == ScanCache.Key(m, "sound", effect)) ScanCache.SaveSounds(id, hits);
        return hits;
    }
    public static Scan Analyze(Movie m, Action<double, string> progress, CancellationToken ct, int layout = 0,
        SaveSample? effect = null, bool fast = true, bool sound = true, bool cache = true)
    {
        using var signal = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var token = signal.Token;
        var kind = $"frames-aspect-v7-{layout}-{fast}-{Environment.ProcessorCount}";
        var key = cache ? ScanCache.Key(m, kind) : null;
        var known = ScanCache.Frames(key, m);
        progress(0, known == null ? "定位游戏画面" : "复用本地识别结果");
        var audio = Task.Run(() =>
        {
            if (!sound || !m.Audio) return new List<(double, double)>();
            try { return MatchAudio(m, effect, token, cache); }
            catch (InvalidDataException) when (effect == null) { token.ThrowIfCancellationRequested(); return []; }
        }, token);
        try
        {
            var (frames, label, stretched) = known == null ? Decode(m, layout, fast, progress, signal) : (known.Frames, known.Layout, known.Video.Stretched);
            if (known == null && key != null && key == ScanCache.Key(m, kind)) ScanCache.SaveFrames(key, frames, label, stretched);
            if (!audio.IsCompleted) progress(.985, "正在匹配存档音");
            var sounds = audio.GetAwaiter().GetResult();
            ct.ThrowIfCancellationRequested();
            progress(.99, "识别完成，正在选取成功片段");
            return new(m with {Stretched=stretched}, frames, sounds, label) { FromCache = known != null };
        }
        finally
        {
            signal.Cancel();
            try { audio.GetAwaiter().GetResult(); } catch { }
        }
    }
}
