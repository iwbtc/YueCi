namespace SpikeCut;

// Store only the display name and the derived spectrum. Neither scanner needs
// to reopen the source audio after the user has chosen a sample.
internal sealed record SaveSample(string Name, float[] Shape)
{
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsValid => !string.IsNullOrWhiteSpace(Name) && Name.Length <= 255 &&
        Name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 && Sound.ValidTemplate(Shape);
}

static class Sound
{
    const int N = 256, Bands = 56, Width = 15;
    static readonly Lazy<float[]> builtIn = new(() =>
    {
        using var data = typeof(Sound).Assembly.GetManifestResourceStream("SpikeCut.sound.bin")!;
        var shape = new float[Width * Bands];
        data.ReadExactly(System.Runtime.InteropServices.MemoryMarshal.AsBytes(shape.AsSpan()));
        return shape;
    });
    internal static bool ValidTemplate(float[]? shape)
    {
        if (shape == null || shape.Length != Width * Bands) return false;
        double power = 0;
        foreach (var value in shape)
        {
            if (!float.IsFinite(value) || value < 0 || value > Width / 4f + .001f) return false;
            power += (double)value * value;
        }
        // Template scales each spectrum by Width / input power, where the
        // accepted input power ranges from 4 to Width. Allow for float rounding.
        return power >= Width - .01 && power <= Width * Width / 4d + .01;
    }
    static readonly float[] win = Enumerable.Range(0, N).Select(i => (float)(.5 - .5 * Math.Cos(2 * Math.PI * i / 255))).ToArray();
    static readonly float[] cos = Enumerable.Range(0, 128).Select(i => (float)Math.Cos(Math.PI * i / 128)).ToArray();
    static readonly float[] sin = Enumerable.Range(0, 128).Select(i => (float)-Math.Sin(Math.PI * i / 128)).ToArray();
    static void Spectrum(short[] a, Span<float> dst)
    {
        Span<float> x = stackalloc float[N], y = stackalloc float[N]; y.Clear();
        for (int i = 0, j = 0; i < N; i++)
        {
            x[j] = a[i] * win[i]; int bit = 128;
            while (bit > 0 && (j & bit) != 0) { j ^= bit; bit >>= 1; }
            j |= bit;
        }
        for (int m = 1; m < N; m *= 2) for (int i = 0; i < N; i += 2 * m) for (int j = 0; j < m; j++)
                {
                    int u = i + j, v = u + m, k = j * 128 / m;
                    float r = cos[k] * x[v] - sin[k] * y[v], b = cos[k] * y[v] + sin[k] * x[v];
                    x[v] = x[u] - r; y[v] = y[u] - b; x[u] += r; y[u] += b;
                }
        float sum = 0;
        for (int i = 0; i < Bands; i++)
        {
            int k = i * 2 + 4;
            float b = (MathF.Sqrt(x[k] * x[k] + y[k] * y[k]) + MathF.Sqrt(x[k + 1] * x[k + 1] + y[k + 1] * y[k + 1])) * Math.Min(1, (i + 2) / 14f);
            sum += b * b; dst[i] = b;
        }
        var norm = 1 / MathF.Sqrt(Math.Max(1, sum));
        for (int i = 0; i < Bands; i++) dst[i] *= norm;
    }
    public static float[] Template(Stream s)
    {
        byte[] b = new byte[12000 * 2 * 10]; int len = s.ReadAtLeast(b, b.Length, false) / 2;
        if (len < 960) throw new InvalidDataException("请提供至少 0.08 秒的单独存档音效。");
        short[] pcm = new short[len + 2400]; Buffer.BlockCopy(b, 0, pcm, 0, len * 2);
        int first = 0; double max = pcm.Max(v => Math.Abs((double)v));
        if (max < 2) throw new InvalidDataException("自定义音效中未检测到声音。");
        while (first < len && Math.Abs((int)pcm[first]) < max * .1) first++;
        float[] result = new float[Width * Bands]; double power = 0;
        for (int i = 0; i < Width; i++)
        {
            int offset = first + 120 * i;
            Spectrum(pcm[offset..(offset + 256)], result.AsSpan(i * Bands, Bands));
            for (int j = 0; j < Bands; j++) power += Math.Pow(result[i * Bands + j], 2);
        }
        if (power < 4) throw new InvalidDataException("音效过短，无法建立识别样本。");
        for (int j = 0; j < result.Length; j++) result[j] *= (float)(Width / power);
        return result;
    }
    public static List<(double Time, double Score)> Find(Stream audio, CancellationToken token, float[]? sample = null)
    {
        var shape = sample ?? builtIn.Value;
        if (shape.Length != Width * Bands) throw new InvalidDataException("存档音效识别样本无效，请重新选择。");
        var ring = new float[2 * Width * Bands];
        short[] block = new short[N];
        var hits = new List<(double, double)>(); int last = -100; float peak = 0;
        for (int i = 0; ; i++)
        {
            token.ThrowIfCancellationRequested();
            var bytes = System.Runtime.InteropServices.MemoryMarshal.AsBytes(block.AsSpan(i == 0 ? 0 : 136));
            if (audio.ReadAtLeast(bytes, bytes.Length, false) != bytes.Length) break;
            int p = i % Width * Bands;
            Spectrum(block, ring.AsSpan(p, Bands)); Array.Copy(ring, p, ring, p + shape.Length, Bands);
            Array.Copy(block, 120, block, 0, 136);
            if (i < Width - 1) continue;
            var score = Vector<float>.Zero;
            int j = 0;
            for (; j + Vector<float>.Count <= shape.Length; j += Vector<float>.Count)
                score += new Vector<float>(shape, j) * new Vector<float>(ring, p + Bands + j);
            float total = Vector.Sum(score);
            for (; j < shape.Length; j++) total += shape[j] * ring[p + Bands + j];
            if (total < .62f * Width) continue;
            if (i - last < 14) { if (total <= peak) continue; hits.RemoveAt(hits.Count - 1); }
            hits.Add(((i - Width + 1) / 100.0, total / Width)); last = i; peak = total;
        }
        return hits;
    }
}
