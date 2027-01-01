global using System.Diagnostics;
using System.Text.RegularExpressions;
namespace SpikeCut;
record Movie(string File, double Seconds, int W, int H, double Fps, bool Audio, string Codec)
{
    // Keep decoder dimensions separate from the aspect inferred from the game HUD.
    public bool Stretched { get; init; }
    public bool CropPadding { get; init; }
    public int DisplayHeight => Stretched ? 2 * (int)Math.Round(W / 3.2) : H;
}
readonly record struct HudArea(int X, int Y, double Zoom, double Wide = 1);
readonly record struct OverlayParts(int Width,int Height,int LabelWidth,int LabelHeight,int LabelX,int LabelY);
record Scan(Movie Video, List<Sample> Frames, List<(double Time, double Score)> Sounds, string Layout)
{
    public bool FromCache { get; init; }
    public Plan Edit(Settings cfg, bool reviewTail = false, Scan? next = null) =>
        Planner.Build(Frames, Sounds.Where(h => h.Score >= cfg.Threshold).Select(h => h.Time).ToList(), cfg,
            reviewTail, next == null ? null : Planner.FirstPosition(next.Frames));
}
static partial class Media
{
    public static readonly string FF = Path.Combine(AppContext.BaseDirectory, "ffmpeg.exe");
    static string Num(double s) => s.ToString("0.######", CultureInfo.InvariantCulture);
    static T Pipe<T>(IEnumerable<string> args, Func<Stream, T> f, CancellationToken ct, bool probe = false)
    {
        ct.ThrowIfCancellationRequested();
        var tool = File.Exists(FF) ? FF : (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator)
            .Where(Path.IsPathFullyQualified).Select(d => Path.Combine(d,"ffmpeg.exe")).FirstOrDefault(File.Exists);
        if (tool == null) throw new FileNotFoundException("缺少 ffmpeg.exe。请完整解压 Windows 版，并让它和越刺放在同一个文件夹。");
        var info = new ProcessStartInfo(tool)
        {
            CreateNoWindow = true,
            UseShellExecute = false,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            StandardErrorEncoding = System.Text.Encoding.UTF8
        };
        foreach (var arg in new[] { "-nostdin", "-hide_banner", "-loglevel", probe ? "info" : "error" }.Concat(args))
        {
            if (arg=="-i") { info.ArgumentList.Add("-protocol_whitelist"); info.ArgumentList.Add("file,pipe"); }
            info.ArgumentList.Add(arg);
        }
        using var p = Process.Start(info)!;
        var err = p.StandardError.ReadToEndAsync();
        void Stop() { try { if (!p.HasExited) p.Kill(true); } catch { } }
        using var registration = ct.Register(Stop);
        try
        {
            var result = f(p.StandardOutput.BaseStream);
            p.WaitForExit(); string message = err.GetAwaiter().GetResult();
            ct.ThrowIfCancellationRequested();
            if (probe) return (T)(object)message;
            if (p.ExitCode != 0) throw new InvalidDataException("视频处理失败。" + message[..Math.Min(message.Length, 440)]);
            return result;
        }
        finally { Stop(); }
    }
    public static Movie Probe(string file, CancellationToken ct)
    {
        string s = Pipe(["-i", file], _ => "", ct, true);
        var time = Regex.Match(s, @"Duration: (\d+):(\d+):([\d.]+)");
        var vid = Regex.Match(s, @"(?m)^\s*Stream #0:\d+[^\r\n]*?: Video: (\w+)[^\n]*? (\d{2,5})x(\d{2,5})[^\n]*?([\d.]+) fps");
        if (!time.Success || !vid.Success) throw new InvalidDataException("无法读取视频的时长、分辨率或帧率，请选择本地 MP4、MOV 或 MKV 录屏。");
        return new(file, int.Parse(time.Groups[1].Value) * 3600 + int.Parse(time.Groups[2].Value) * 60 + double.Parse(time.Groups[3].Value), int.Parse(vid.Groups[2].Value), int.Parse(vid.Groups[3].Value), double.Parse(vid.Groups[4].Value), Regex.IsMatch(s, @"(?m)^\s*Stream #0:\d+[^\r\n]*?: Audio: "), vid.Groups[1].Value);
    }
    static int Even(double v) => Math.Max(0, 2 * (int)Math.Round(v / 2));
    // Locate the two coordinate labels in fullscreen and pillarboxed recordings.
    static HudArea Layout(Movie m, CancellationToken ct)
    {
        int w = Even(800.0 * m.W / m.H);
        if (w < 400 || w > 3200) return new(0, 0, 1);
        double best = 0; HudArea pick = new(0, 0, 1);
        // Older recordings can change from 16:9 to 16:10 after the encoder
        // has locked its output dimensions. Score both coordinate axes, not
        // just the container aspect. Ordinary widescreen footage stays 1:1.
        double wide = m.W / (m.H * 1.6);
        foreach (double seek in new[] { Math.Min(15, m.Seconds * .42), m.Seconds * .61, Math.Min(3, m.Seconds * .2) })
        {
            var pixels = Pipe(["-ss", Num(seek), "-i", m.File, "-frames:v", "1", "-vf", $"scale={w}:800:flags=area,format=gray", "-an", "-f", "rawvideo", "-"], s => { var b = new byte[w * 800]; return s.ReadAtLeast(b, b.Length, false) == b.Length ? b : null; }, ct);
            if (pixels == null) continue;
            foreach (int y0 in new[] { 0, Math.Max(0, (int)Math.Round((800 - w * 9.0 / 16) / 2)) }.Distinct())
                foreach (int x0 in new[] { 0, Math.Max(0, (w - 1280) / 2), Math.Max(0, (w - 1422) / 2) }.Distinct())
                    foreach (double scale in new[] { 1, (800 - y0 * 2) / 800.0, w / 1280.0, w / 1422.0, .75, .8, .9, 1.2, 1.25 }.Where(v => v >= .65 && v <= 1.55).Distinct())
                    foreach (double stretch in x0 == 0 && y0 == 0 && scale == 1 && wide is > 1.045 and < 1.3 ? new[]{1d,wide} : new[]{1d})
                    {
                        int P(double x, double y) => pixels[(int)Math.Round(y0 + y * scale) * w + (int)Math.Round(x0 + x * scale * stretch)];
                        // Score all possible offsets, but keep the screen origin:
                        // the number of collectible counters can change mid-run.
                        for (int shift = -Reader.Row; shift <= Reader.MaxShift * Reader.Row; shift += Reader.Row)
                        {
                            double skull = shift < 0 ? 0 : P(30, 22+shift) + P(44, 22+shift) - P(30, 34+shift) - P(45, 34+shift);
                            double score = 0;
                            for (int k = 0; k < 14; k++)
                            {
                                int x = 22 + (7 * Math.Min(k,13-k) + 5) / 10, xx = 54-x;
                                int y = 126 + k + shift;
                                score += P(x, y) + P(xx, y) - P(x - 2, y) - P(xx + 2, y);
                            }
                            for (int k = 184; k <= 189; k++) score += P(27, k + shift) * 2 - P(25, k + shift) - P(29, k + shift);
                            score = score / 40 + Math.Max(0, skull) * .22;
                            if (stretch != 1) score -= 18; // prefer undistorted input on ambiguous frames
                            if (score > best) { best = score; pick = new(Even(x0 * m.H / 800.0), Even(y0 * m.H / 800.0), scale, stretch); }
                        }
                    }
            if (best > 140) break;
        }
        return best < 45 ? new(0, 0, 1) : pick;
    }
    public static SaveSample LoadSaveSample(string file, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (!File.Exists(file)) throw new FileNotFoundException("找不到选中的存档音效，请重新选择。", file);
        var shape = Pipe(["-i", file, "-map", "0:a:0", "-vn", "-t", "10", "-ar", "12000", "-ac", "1", "-f", "s16le", "-"], Sound.Template, ct);
        var sample = new SaveSample(Path.GetFileName(file), shape);
        if (!sample.IsValid) throw new InvalidDataException("无法建立存档音效识别样本，请选择其他音效。");
        return sample;
    }
    public static List<(double Time, double Score)> Audio(Movie m, SaveSample? effect, CancellationToken ct)
    {
        if (!m.Audio) return [];
        return Pipe(["-i", m.File, "-map", "0:a:0", "-vn", "-af", "aresample=12000:async=1:first_pts=0", "-ar", "12000", "-ac", "1", "-f", "s16le", "-"], s => Sound.Find(s, ct, effect?.Shape), ct);
    }
    static void Run(IEnumerable<string> args, CancellationToken ct) => Pipe(args, s => { s.CopyTo(Stream.Null); return true; }, ct);
    public static string Render(IReadOnlyList<Movie> movies, List<Cut> clips, string destination, ExportPreferences options, Action<double, string> progress, CancellationToken ct, Action<string>? reportMix=null, PreviewPool? pool=null, Action<MixTrack>? recordTrack=null, string? overlayMovie=null, string overlayPosition="0:0", OverlayParts? overlayParts=null)
    {
        if (clips.Count == 0) throw new Exception("请先勾选要导出的片段。");
        Movie first = movies[0];
        var (w,h) = options.Size(first);
        CheckSong(options,ct);
        bool draft=pool!=null;
        if(draft){
            double shrink=Math.Min(1,Math.Min(960d/w,540d/h));
            w=Math.Max(2,Even(w*shrink));h=Math.Max(2,Even(h*shrink));
        }
        var remix=options.Remix?new MixTrack(options):null;
        bool original=remix==null && options.Audio && clips.Any(c=>movies[c.Source].Audio);
        bool withSound=original || remix!=null;
        double fps = options.Rate==0 ? first.Fps : options.Rate;
        string quality=draft?"23":options.Quality.ToString(CultureInfo.InvariantCulture);
        bool uniform = movies.Count > 1;
        if (fps <= 0) throw new InvalidDataException("首段录屏的帧率无效。");
        string fit = $"scale={w}:{h}:force_original_aspect_ratio=decrease:force_divisible_by=2,pad={w}:{h}:(ow-iw)/2:(oh-ih)/2,setsar=1";
        // A seek between input frames must not leave a one-frame gap at the start of each take.
        string clock = uniform || remix!=null || options.Rate!=0 ? $"fps={Num(fps)}:start_time=0," : "setpts=PTS-STARTPTS,";
        string framing = draft || uniform || options.Height!=0 ? fit : "pad=ceil(iw/2)*2:ceil(ih/2)*2";
        string folder = Path.GetDirectoryName(destination)!;
        string temp = Path.Combine(folder, ".spikecut_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        var keys=pool==null?null:PreviewPool.Fingerprint(movies,clips,options);
        if(keys!=null)pool!.Prune(keys.ToHashSet());
        bool gpu = !draft && !options.Cpu; var lines = new List<string>(); double done = 0, total = clips.Sum(c => TakeLength(c,fps));
        if(draft)framing=framing.Replace(":force_original_aspect_ratio",":flags=fast_bilinear:force_original_aspect_ratio");
        try
        {
            var parts=new (string File,double Duration,List<EffectFinder.Hit> Hits)[clips.Count];
            object gate=new();int completed=0;
            void BuildTake(int i)
            {
                ct.ThrowIfCancellationRequested();
                var c=clips[i];var m=movies[c.Source];string part=$"take{i:D5}.mkv";
                string filter=clock+(m.CropPadding?$"crop={m.W}:{m.H}:0:0,setsar=1,":"")+
                    (m.Stretched?$"scale={m.W}:{m.DisplayHeight}:flags=bicubic,setsar=1,":"")+framing;
                double duration=TakeLength(c,fps);
                List<EffectFinder.Hit> found=[];
                if(!draft)progress(.96 * done / total, (uniform ? $"录屏 {c.Source + 1} / {movies.Count}   ·   " : "") + $"导出片段   {i + 1} / {clips.Count}   ·   {(gpu ? "GPU" : "CPU")}");
                void Encode()
                {
                    List<string> args = ["-y", "-ss", Num(c.Start)];
                    if(draft)args.AddRange(["-filter_threads","2","-threads","4"]);
                    args.AddRange(["-i",m.File]);
                    if (original && !m.Audio) args.AddRange(["-f", "lavfi", "-i", "anullsrc=r=48000:cl=stereo"]);
                    if (overlayMovie == null)
                        args.AddRange(["-t", Num(duration), "-map", "0:v:0", "-vf", filter, "-pix_fmt", "yuv420p"]);
                    else
                    {
                        int layer=original&&!m.Audio?2:1;
                        string graph=$"[0:v]{filter},setpts=PTS-STARTPTS[base];[{layer}:v]setpts=PTS-STARTPTS";
                        if(overlayParts is { } a)
                            graph+=$",split=2[upper][lower];[upper]crop={a.Width}:{a.Height}:0:0[art];[lower]crop={a.LabelWidth}:{a.LabelHeight}:0:{a.Height}[keys];[base][art]overlay={overlayPosition}:eof_action=repeat[decorated];[decorated][keys]overlay={a.LabelX}:{a.LabelY}:eof_action=repeat[final]";
                        else graph+=$"[art];[base][art]overlay={overlayPosition}:eof_action=repeat[final]";
                        args.AddRange(["-ss",Num(done),"-i",overlayMovie,"-filter_complex",graph,"-t",Num(duration),"-map","[final]","-pix_fmt","yuv420p"]);
                    }
                    if (gpu) args.AddRange(["-c:v", "h264_nvenc", "-preset", "p4", "-rc", "vbr", "-cq", quality, "-b:v", "0"]);
                    else args.AddRange(["-c:v", "libx264", "-preset", draft?"ultrafast":"veryfast", "-crf", quality]);
                    if(draft)args.AddRange(["-threads","3","-g",Math.Max(1,(int)Math.Round(fps*.5)).ToString(CultureInfo.InvariantCulture),"-bf","0"]);
                    if (original) args.AddRange(["-map", m.Audio ? "0:a:0" : "1:a:0", "-af", $"aresample=48000:async=1:first_pts=0,apad,atrim=duration={Num(duration)},afade=t=in:d=0.005,afade=t=out:st={Num(Math.Max(0, duration - .006))}:d=0.006", "-c:a", "pcm_s16le", "-ac", "2"]);
                    args.Add(Path.Combine(temp, part));
                    if(remix!=null && m.Audio) {
                        Tap(args,duration);
                        found=Pipe(args,s=>EffectFinder.Find(s,Math.Min(c.Length,duration),ct),ct);
                    } else Run(args,ct);
                }
                PreviewPool.Take? saved=null;
                if(pool!=null)lock(gate)pool.Read(keys![i],out saved);
                if(saved!=null){
                    part="../"+Path.GetFileName(saved.Path);found=saved.Hits;
                } else {
                    try { Encode(); } catch (InvalidDataException) when (gpu) { gpu=false;Encode(); }
                    if(pool!=null)lock(gate){
                        var take=pool.Store(keys![i],Path.Combine(temp,part),found);
                        part="../"+Path.GetFileName(take.Path);
                    }
                }
                parts[i]=(part,duration,found);
                lock(gate){
                    done+=duration;completed++;
                    if(draft)progress(.96*done/total,$"准备重配预览   {completed} / {clips.Count}");
                }
            }
            if(draft){
                var parallel=new ParallelOptions{CancellationToken=ct,MaxDegreeOfParallelism=Math.Clamp(Environment.ProcessorCount/6,1,3)};
                try { Parallel.For(0,clips.Count,parallel,BuildTake); }
                catch(AggregateException ex){throw new InvalidDataException(ex.Flatten().InnerExceptions[0].Message,ex);}
            }else for(int i=0;i<clips.Count;i++)BuildTake(i);
            foreach(var take in parts){
                remix?.Append(take.Duration,take.Hits);
                lines.Add("file "+take.File); lines.Add("duration "+Num(take.Duration));
            }
            progress(.97, remix!=null?"重配音　·　"+remix.Counts:withSound ? "合并画面和原声" : "合并画面");
            string list = Path.Combine(temp, "order.txt"), output = Path.Combine(temp, "movie.mp4");
            File.WriteAllLines(list, lines);
            List<string> merge=["-f", "concat", "-safe", draft?"0":"1", "-i", list];
            if(remix!=null){
                var bus=Path.Combine(temp,"effects.f32");
                remix.Write(bus,ct);
                remix.Route(merge,bus,true,false);
            }
            merge.AddRange(["-c:v","copy"]);
            if(withSound)merge.AddRange(["-c:a", "aac", "-b:a", options.Kbps+"k"]);
            else merge.Add("-an");
            if(options.Rate!=0)merge.AddRange(["-video_track_timescale", options.Rate.ToString(CultureInfo.InvariantCulture)]);
            merge.AddRange(["-movflags", "+faststart", output]);
            Run(merge, ct);
            var check = Probe(output, ct);
            if (Math.Abs(check.Seconds - total) > Math.Max(1, clips.Count / fps + .4) || check.Audio != withSound || check.W != w || check.H != h) throw new Exception("成片规格或时长和剪辑列表不一致，请检查源视频。");
            ct.ThrowIfCancellationRequested();
            string path = destination;
            for (int n = 2; File.Exists(path) || Directory.Exists(path) || movies.Any(v => string.Equals(path, v.File, StringComparison.OrdinalIgnoreCase)); n++)
                path = Path.Combine(folder, Path.GetFileNameWithoutExtension(destination) + $" ({n}).mp4");
            File.Move(output, path);
            if(remix!=null){ reportMix?.Invoke(remix.Counts);recordTrack?.Invoke(remix); }
            return path;
        }
        finally
        {
            try { if (Path.GetDirectoryName(Path.GetFullPath(temp)) == Path.GetFullPath(folder) && Path.GetFileName(temp).StartsWith(".spikecut_")) Directory.Delete(temp, true); } catch { }
        }
    }
}
