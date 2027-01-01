global using System.IO;
global using System.Globalization;
global using System.Numerics;
namespace SpikeCut;
record struct Sample(int Count, double X, double Y, byte DimLevel = 0, bool Result = false, short Item1 = -1, short Item2 = -1)
{
    public bool Valid => X >= 0 && Y >= 0;
    public double Dist(Sample b) => !Valid || !b.Valid ? 10000 : Math.Sqrt((X - b.X) * (X - b.X) + (Y - b.Y) * (Y - b.Y));
}
static class Reader
{
    // The normalized HUD is based on an 800 px tall screen. Allow two counters
    // (coins and gems) ahead of deaths/time. The sixth digit ends at x=164.
    public const int Row = 50, ExtraRows = 2, MaxShift = ExtraRows + 2;
    public const int Width = 168, Height = (4 + MaxShift) * Row;
    public const int Size = Width * Height, Hz = 30;
    static readonly float[] model = Load();
    static float[] Load()
    {
        using var s = typeof(Reader).Assembly.GetManifestResourceStream("SpikeCut.model.bin")!;
        var array = new float[s.Length / 4];
        s.ReadExactly(System.Runtime.InteropServices.MemoryMarshal.AsBytes(array.AsSpan()));
        return array;
    }
    static int Digit(byte[] pixels, int x, int y, int ink = 255, int floor = 0)
    {
        if (ink < 255) floor = ink / 3;
        float gain = 1f / (ink - floor);
        Span<float> input = stackalloc float[384];
        for (int i = 0, k = 0; i < 24; i++) for (int j = 0; j < 16; j++)
        {
            int v = pixels[(y + i) * Width + x + j];
            input[k++] = Math.Clamp((v - floor) * gain, 0, 1);
        }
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
    // Bright tiles can show through the decimal point and the spaces
    // between digits. Check the margins for scenery and the glyphs for
    // white ink before raising the floor. Keep dark HUDs unchanged.
    static int CoordinateFloor(byte[] pixels, int y)
    {
        int visible = 0, bright = 0;
        bool glare = false;
        for (int x = 44; x < 105; x += 3)
        {
            int above = pixels[(y - 1) * Width + x], below = pixels[(y + 25) * Width + x];
            if (above > 60) visible++;
            if (below > 60) visible++;
            if (above > 120) bright++;
            if (below > 120) bright++;
            if (above >= 170 || below >= 170) glare = true;
        }
        if (visible < 3) return 0;
        if (bright < 3) return 145;
        // A strongly rescaled recording has fewer near-white stroke
        // interiors. Do not use the stronger cutoff on softened digits.
        int white = 0, peak = 0;
        for (int row = y; row < y + 24; row += 2)
            for (int x = 44; x < 102; x += 2)
            {
                int v = pixels[row * Width + x];
                if (v >= 240 && ++white >= 10 && !glare) return 215;
                if (v >= 252 && ++peak >= 25) return 225;
            }
        return white >= 10 ? 215 : 0;
    }
    static double Coord(byte[] pixels, int y, int floor)
    {
        int level = CoordinateFloor(pixels, y);
        if (level > floor)
        {
            double value = ReadNumber(pixels, y, level);
            if (value >= 0) return value;
        }
        return ReadNumber(pixels, y, floor);
    }
    static double ReadNumber(byte[] pixels, int y, int floor)
    {
        int integral = 0;
        for (int i = 0; i <= 3; i++)
        {
            var d = Digit(pixels, (int)Math.Round(44 + i * 16.5), y, floor:floor);
            if (d == 11) return i == 0 ? -1 : integral;
            if (d == 10)
            {
                if (i == 0) return -1;
                double v = integral, f = .1;
                for (int j = 0; j < 2; j++)
                {
                    int dec = Digit(pixels, (int)Math.Round(52.25 + (i + j) * 16.5), y, floor:floor);
                    if (dec >= 10) break;
                    v += dec * f; f *= .1;
                }
                return v;
            }
            integral = integral * 10 + d;
        }
        return -1;
    }
    // In a challenge the skull is white but the text is coloured, e.g.
    // "26 / 70". Locate the slanted divider before reading the numerator.
    // Its outlined stroke gives us both the length and the local text level.
    static (int Digits, int Ink) Limit(byte[] p, int y, bool item = false)
    {
        int best = 13, length = -1, ink = 255;
        for (int n = item ? 0 : 1; n <= (item ? 3 : 5); n++)
        {
            int hits = 0, total = 0;
            for (int row = 3; row <= 22; row++)
            {
                int x = 66 + (1650 * n + 1630 - 27 * row) / 100;
                int i = (y + row) * Width + x;
                int center = Math.Max(p[i], Math.Max(p[i - 1], p[i + 1]));
                int left = Math.Min(p[i - 2], p[i - 3]), right = Math.Min(p[i + 2], p[i + 3]);
                if (center < 88 || center - left < 19 || center - right < 19 ||
                    2 * center - left - right < 65 || hits > 0 && Math.Abs(center - total / hits) > 32) continue;
                total += center; hits++;
            }
            if (hits <= best) continue;
            // The right arc of a zero can match the slash for 14 rows.
            // Check the space before it for the other side of the loop.
            int leftStroke = 0, cell = (int)Math.Round(66 + 16.5 * n);
            for (int row = 7; row <= 17; row++)
            {
                int offset = (y + row) * Width + cell;
                int peak = 0;
                for (int j = 1; j <= 6; j++) peak = Math.Max(peak, p[offset + j]);
                if (peak >= total / hits - 35 && peak - p[offset + 8] > 38) leftStroke++;
            }
            if (leftStroke >= 8) continue;
            length = n; ink = total / hits; best = hits;
        }
        return (length, ink > 210 ? 255 : ink);
    }
    static short Item(byte[] p, int y)
    {
        var (digits, ink) = Limit(p, y, true);
        if (digits <= 0) return (short)digits; // blank numerator means none collected
        int count = 0;
        for (int i = 0; i < digits; i++)
        {
            int d = Digit(p, (int)Math.Round(66 + 16.5 * i), y, ink);
            if (d >= 10) return -1;
            count = count * 10 + d;
        }
        return (short)count;
    }
    // A bright tile alongside the last digit has a single edge. The
    // narrow white strokes of digits fall off on both sides. Count such
    // strokes below scrolling comments, allowing softened video edges.
    static bool HasStroke(byte[] p, int x, int y, int white)
    {
        int rows = 0, threshold = 2 * white / 3, contrast = white / 10;
        for (int i = 6; i < 22; i++)
        {
            int start = (y + i) * Width + x;
            for (int j = start + 2; j < start + 14; j++)
            {
                int v = p[j];
                if (v < threshold || v - p[j-2] < contrast || v - p[j+2] < contrast) continue;
                // Softer strokes still need a dark outline.
                if (v * 4 < 3 * white && Math.Max(p[j-2], p[j+2]) > white / 2) continue;
                if (++rows >= 8) return true;
                break;
            }
        }
        return false;
    }

    // Only suppress a bright background when the stroke stays bright
    // across the digit. Leave dark HUDs and faint recordings alone.
    static int CounterFloor(byte[] p, int x, int y)
    {
        int margins = 0;
        for (int row = y + 7; row <= y + 17; row += 5)
        {
            if (p[row * Width + x] >= 90) margins++;
            if (p[row * Width + x + 15] >= 90) margins++;
        }
        if (margins < 2) return 0;
        int ink = 255;
        for (int row = y + 7; row <= y + 17; row += 5)
        {
            int peak = 0;
            for (int j = 1; j < 15; j++) peak = Math.Max(peak, p[row * Width + x + j]);
            if (peak < 175) return 0;
            ink = Math.Min(peak, ink);
        }
        return ink - 105;
    }

    // Track only the extra space after the clock. A new death or an
    // extra collectible moves the clock and both labels together.
    // State belongs to one decode stream, never another video or a retry.
    internal sealed class RowTracker
    {
        internal int Extra, Remaining;
    }

    // Look for the crossed strokes of X and the vertical stem of Y at
    // the same time. A number, item or camera icon alone cannot select
    // the row. Measure local contrast so a bright sky works too.
    static (int cross, int stem) Labels(byte[] p, int shift)
    {
        int cross = 0, stem = 0;
        for (int i = 0; i < 14; i++)
        {
            int left = 22 + (7 * Math.Min(i, 13-i) + 5) / 10, right = 54-left;
            int row = (126 + i + shift) * Width;
            cross += p[row+left] + p[row+right] - p[row+left-2] - p[row+right+2];
        }
        for (int i = 184; i <= 189; i++)
        {
            int row = (i + shift) * Width;
            stem += 2*p[row+27] - p[row+25] - p[row+29];
        }
        return (cross, stem);
    }
    internal const int NoRow = int.MinValue;
    internal static int FindLabels(byte[] p, int offset, RowTracker? tracker, int level = 220)
    {
        bool recent = tracker is { Remaining: > 0 };
        int expected = offset + (recent ? tracker!.Extra : 0);
        if (expected < -Row || expected > MaxShift*Row) expected = offset;
        int best = NoRow, score = 0;
        bool partial = false;
        // The recent pair is the fast path. If it disappears, check all
        // rows immediately. Never run the digit network on each candidate.
        for (int i = -2; i <= MaxShift; i++)
        {
            int shift = i == -2 ? expected : i*Row;
            if (i != -2 && shift == expected) continue;
            var (cross, stem) = Labels(p,shift);
            if (i == -2 && recent && (cross >= 5*level || stem >= 3*level)) partial = true;
            if (cross < 5*level || 2*stem < 5*level) continue;
            int strength = Math.Min(cross,2*stem);
            if (strength > score) { score = strength; best = shift; }
            if (i == -2 && strength >= 8*level) break;
        }
        if (best != NoRow && tracker != null)
        {
            tracker.Extra = best - offset;
            tracker.Remaining = Hz/2;
        }
        return best == NoRow && partial ? expected : best;
    }
    public static Sample Read(byte[] p, RowTracker? tracker = null)
    {
        if (tracker is { Remaining: > 0 }) tracker.Remaining--;
        Sample Stats(int count, int offset, int items, int floor = 0)
        {
            int shift = FindLabels(p,offset,tracker);
            return new(count, shift == NoRow ? -1 : Coord(p,shift+121,floor),
                shift == NoRow ? -1 : Coord(p,shift+171,floor),
                Item1: items >= Row ? Item(p, 20) : (short)-1, Item2: items >= 2*Row ? Item(p, 20 + Row) : (short)-1);
        }
        int mean(int x, int y)
        {
            int n = 0;
            for (int i = y; i < y + 4; i++) for (int j = x; j < x + 4; j++) n += p[i * Width + j];
            return n / 16;
        }
        // Counters can appear mid-level. Locate the skull on each frame, falling
        // back to the clock when the player has not died yet.
        int clock = -1;
        for (int y = 0; y <= ExtraRows * Row; y += Row)
        {
            int head = mean(30, y+21) + mean(40, y+21);
            if (head < 335)
            {
                // System messages can cover the crown. Require two dark
                // sockets, the bright bridge and chin, and a clock below.
                if (mean(36, y+33) < 196 || mean(36, y+44) < 196 ||
                    mean(29, y+33) > 60 || mean(44, y+33) > 60 ||
                    mean(29, y+Row+33) + mean(44, y+Row+33) < 380 ||
                    mean(36, y+Row+29) >= 199 || mean(36, y+Row+41) >= 210 ||
                    mean(35, y+Row+35) <= 185) continue;
                head = 2 * mean(36, y+44);
            }
            int eyes = mean(29, y+33) + mean(44, y+33);
            if (eyes > 365 && mean(36, y+29) < 199 && mean(36, y+41) < 210 && mean(35, y+35) > 185 && mean(27, y+25) > 120)
                clock = y;
            if (eyes > 185 || head - eyes < 270) continue;
            int count = 0;
            var (length, ink) = Limit(p, y+20);
            for (int i = 0; i < (length > 0 ? length : 6); i++)
            {
                int x = (int)Math.Round(66 + 16.5 * i);
                if (length < 0 && i > 0 && !HasStroke(p, x, y+20, head / 2)) break;
                int d = Digit(p, x, y+20, ink, length < 0 ? CounterFloor(p, x, y+20) : 0);
                if (d >= 10) { if (length > 0) count = 0; break; }
                count = count * 10 + d;
            }
            // Bright tiles behind the white coordinates are common on timed maps.
            return Stats(count > 0 ? count : -2, y, y, length > 0 ? 145 : 0);
        }
        if (clock >= 0) return Stats(0, clock - Row, clock);
        for (int y = 0; y <= ExtraRows * Row; y += Row)
        {
            int level = (mean(30, y+21) + mean(40, y+21)) / 2;
            if (level is < 20 or > 167) continue;
            int eyes = (mean(29, y+33) + mean(44, y+33)) / 2;
            bool skull = eyes * 3 < level;
            bool timer = eyes >= level && mean(36, y+29) * 10 < eyes * 9 &&
                         mean(36, y+41) * 10 < eyes * 9 && mean(35, y+35) * 5 >= eyes * 4;
            if ((skull || timer) && FindLabels(p, skull ? y : y - Row, null, level) != NoRow)
                return new(-1, -1, -1, (byte)level);
        }
        return new(-1, -1, -1);
    }
}

// A 150 x 150 grayscale crop spanning half the game height. Match the
// mirrored thumbs, buttons and timer as one unit during its zoom animation.
// The title varies by level and a voted thumb can turn green.
internal static class ResultScreen
{
    public static bool Match(byte[] gray) => MatchRating(gray) || MatchStatistics(gray);

    // Timed challenges leave the HUD visible. Their completion card zooms
    // around its fourth row, with four objective rows and two white verdicts.
    internal static bool MatchStatistics(byte[] gray)
    {
        const int side = 150;
        if (gray.Length != side * side) return false;
        for (int pitch = 22; pitch <= 44; pitch++) // twice the row spacing in pixels
        {
            int x = pitch * 5 / 4;
            int Row(int row) => 76 + (int)Math.Round((row - 3) * pitch / 2d);
            bool fits = true;
            for (int row = 0; row < 6; row++)
            {
                int center = Row(row) * side + 75;
                int left = gray[center - x], right = gray[center + x];
                if (left is < 94 or > 144 || Math.Abs(left - right) > 13) { fits = false; break; }
                if (row == 5) break;
                int gap = ((Row(row) + Row(row + 1)) / 2) * side + 75;
                if (gray[gap - x] < 193 || gray[gap + x] < 193 || gray[gap] < 193) { fits = false; break; }
            }
            if (!fits) continue;

            // Plain stacks of menu buttons lack the contrasting text styles.
            int objectives = 0, verdicts = 0;
            for (int row = 0; row < 6; row++)
            {
                int mid = Row(row), ink = 0, bright = 0;
                int background = gray[mid * side + 75 - x];
                for (int y = mid - pitch / 10; y <= mid + pitch / 10; y++)
                    for (int j = 75 - pitch / 2; j <= 75 + pitch / 2; j++)
                    {
                        int p = gray[y * side + j];
                        if (Math.Abs(p - background) > 12) ink++;
                        if (p > 178) bright++;
                    }
                if (row < 4 && ink >= 6 && bright < 4) objectives++;
                if (row >= 4 && bright >= 6) verdicts++;
            }
            if (objectives >= 3 && verdicts == 2) return true;
        }
        return false;
    }

    static bool MatchRating(byte[] gray)
    {
        const int side = 150;
        if (gray.Length != side * side) return false;
        for (int scale = 80; scale <= 165; scale += 5)
        {
            int P(int x, int y) => gray[((7500 + y * scale) / 100) * side + (7500 + x * scale) / 100];
            if (P(-12, -3) > 95 || P(12, -9) > 95 || P(0, 41) > 95) continue;
            int left = P(-26, -3), right = P(26, -9);
            if (Math.Min(left, right) < 108 || Math.Max(left, right) < 184) continue;
            if (P(-22, -3) < 105 || P(22, -9) < 105 || P(-33, -3) < 105 || P(33, -9) < 105 ||
                P(-26, -14) < 105 || P(26, 2) < 105 || P(-34, -14) > 95 || P(34, 2) > 95 ||
                P(-43, -3) > 95 || P(43, -9) > 95) continue;
            // The return button can be disabled while the score is uploaded.
            if (P(-8, 41) + P(-24, 41) < 166 || P(8, 41) + P(24, 41) < 300 ||
                P(-24, 31) > 95 || P(24, 31) > 95) continue;
            int text = 0;
            for (int x = -15; x <= 15; x += 2)
                for (int y = -45; y <= -43; y++)
                    if (P(x, y) > 110) text++;
            if (text >= 6) return true;
        }
        return false;
    }
}
