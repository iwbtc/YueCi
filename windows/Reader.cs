global using System.IO;
global using System.Globalization;
global using System.Numerics;
namespace SpikeCut;
record struct Sample(int Count, double X, double Y)
{
    public bool Valid => X >= 0 && Y >= 0;
    public double Dist(Sample b) => !Valid || !b.Valid ? 10000 : Math.Sqrt((X - b.X) * (X - b.X) + (Y - b.Y) * (Y - b.Y));
}
static class Reader
{
    public const int Size = 200 * 208, Hz = 30;
    static readonly float[] model = Load();
    static float[] Load()
    {
        using var s = typeof(Reader).Assembly.GetManifestResourceStream("SpikeCut.model.bin")!;
        var array = new float[s.Length / 4];
        s.ReadExactly(System.Runtime.InteropServices.MemoryMarshal.AsBytes(array.AsSpan()));
        return array;
    }
    static int Digit(byte[] pixels, int x, int y)
    {
        Span<float> input = stackalloc float[384];
        for (int i = 0, k = 0; i < 24; i++) for (int j = 0; j < 16; j++) input[k++] = pixels[(y + i) * 200 + x + j] * (1f / 255);
        Span<float> hidden = stackalloc float[32];
        for (int h = 0; h < 32; h++)
        {
            var sum = Vector<float>.Zero;
            for (int j = 0; j < 384; j += Vector<float>.Count)
                sum += new Vector<float>(input.Slice(j)) * new Vector<float>(model, 384 * h + j);
            hidden[h] = Math.Max(0, Vector.Sum(sum) + model[12288 + h]);
        }
        int best = 11; float top = float.MinValue;
        for (int d = 0; d < 12; d++)
        {
            float z = model[12704 + d];
            for (int j = 0; j < 32; j++) z += hidden[j] * model[12320 + d * 32 + j];
            if (z > top) { top = z; best = d; }
        }
        return best;
    }
    static double Coord(byte[] pixels, int y)
    {
        int integral = 0;
        for (int i = 0; i <= 3; i++)
        {
            var d = Digit(pixels, (int)Math.Round(44 + i * 16.5), y);
            if (d == 11) return i == 0 ? -1 : integral;
            if (d == 10)
            {
                if (i == 0) return -1;
                double v = integral, f = .1;
                for (int j = 0; j < 2; j++)
                {
                    int dec = Digit(pixels, (int)Math.Round(52.25 + (i + j) * 16.5), y);
                    if (dec >= 10) break;
                    v += dec * f; f *= .1;
                }
                return v;
            }
            integral = integral * 10 + d;
        }
        return -1;
    }
    public static Sample Read(byte[] p)
    {
        int mean(int x, int y)
        {
            int n = 0;
            for (int i = y; i < y + 4; i++) for (int j = x; j < x + 4; j++) n += p[i * 200 + j];
            return n / 16;
        }
        int l = mean(29, 33), r = mean(44, 33), head = mean(30, 21) + mean(40, 21);
        if (head < 335) return new(-1, -1, -1);
        if (l + r > 365 && mean(36, 29) < 199 && mean(36, 41) < 210 && mean(35, 35) > 185 && mean(27, 25) > 120)
            return new(0, Coord(p, 71), Coord(p, 121));
        if (l + r > 185 || head - l - r < 270) return new(-1, -1, -1);
        int count = 0;
        for (int i = 0; i < 6; i++)
        {
            int d = Digit(p, (int)Math.Round(66 + 16.5 * i), 20);
            if (d >= 10) break;
            count = count * 10 + d;
        }
        return new(count > 0 ? count : -2, Coord(p, 121), Coord(p, 171));
    }
}
