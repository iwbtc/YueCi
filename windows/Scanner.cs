namespace SpikeCut;
static partial class Media
{
    internal static (int X,int Y,double Zoom) ResolveLayout(Movie m,int layout,CancellationToken ct) => layout switch
    {
        1 => (0, 0, 1d),
        2 => (Even((m.W - m.H * 1.6) / 2), 0, 1d),
        3 => (0, 0, m.W / (m.H * 1.6)),
        _ => Layout(m, ct)
    };
    // Split at whole seconds so both decoders share the same 30 Hz time grid.
    static (List<Sample> frames, string label) Decode(Movie m, int layout, bool fast,
        Action<double, string> progress, CancellationTokenSource signal)
    {
        var ct = signal.Token;
        var (x, y, z) = ResolveLayout(m,layout,ct);
        const int hz = Reader.Hz;
        int width = Even(m.H * z * .25), height = Even(m.H * z * .26);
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
                    "fps=30,scale=200:208:flags=area,format=gray","-threads:v","1"]);
            if (seconds > 0) args.AddRange(["-frames:v", (seconds * hz).ToString()]);
            args.AddRange(["-f", "rawvideo", "-"]);
            return Pipe(args, s =>
            {
                var buffer = new byte[Reader.Size];
                List<Sample> frames = new((int)Math.Clamp((seconds > 0 ? seconds : m.Seconds - begin) * hz + 4, 32, 500000));
                while (s.ReadAtLeast(buffer, buffer.Length, false) == buffer.Length)
                {
                    ct.ThrowIfCancellationRequested();
                    frames.Add(Reader.Read(buffer));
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
        return (frames, $"定位 {x}, {y}  ·  {z:P0}");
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
        var kind = $"frames-{layout}-{fast}-{Environment.ProcessorCount}";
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
            var (frames, label) = known == null ? Decode(m, layout, fast, progress, signal) : (known.Frames, known.Layout);
            if (known == null && key != null && key == ScanCache.Key(m, kind)) ScanCache.SaveFrames(key, frames, label);
            if (!audio.IsCompleted) progress(.985, "正在匹配存档音");
            var sounds = audio.GetAwaiter().GetResult();
            ct.ThrowIfCancellationRequested();
            progress(.99, "识别完成，正在选取成功片段");
            return new(m, frames, sounds, label) { FromCache = known != null };
        }
        finally
        {
            signal.Cancel();
            try { audio.GetAwaiter().GetResult(); } catch { }
        }
    }
}
