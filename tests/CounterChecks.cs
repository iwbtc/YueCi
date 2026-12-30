namespace SpikeCut;

static class CounterChecks
{
    public static void Run()
    {
        var pixels = new byte[Reader.Size];
        void Box(int x, int y, int w, int h, byte value = 255)
        {
            for (int i = y; i < y + h; i++) Array.Fill(pixels, value, i * Reader.Width + x, w);
        }
        void One(int x, byte ink = 255)
        {
            Box(x+8, 23, 2, 18, ink);
            Box(x+4, 26, 4, 2, ink);
            Box(x+6, 24, 2, 2, ink);
        }
        void Check(int expected, string what)
        {
            int actual = Reader.Read(pixels).Count;
            if (actual != expected) throw new Exception($"{what}: expected {expected}, got {actual}");
            Console.WriteLine("PASS " + what);
        }

        Box(26, 20, 24, 28);
        Box(29, 33, 4, 4, 0);
        Box(44, 33, 4, 4, 0);
        One(66);
        Box(88, 23, 9, 18);
        Check(1, "ignore a bright tile adjoining the last digit");

        Box(66, 20, 98, 24, 180);
        One(66);
        One(82);
        Check(11, "separate white strokes from light scenery");

        Box(66, 20, 98, 24, 0);
        One(66);
        One(82, 182);
        Check(11, "retain a softened digit on a dark background");
        foreach (int x in new[] {82, 99, 116, 132, 148}) One(x);
        Check(111111, "read through the sixth death digit");

        Box(26, 20, 24, 10, 100);
        Check(-1, "an obscured skull alone is insufficient");
        Box(26, 70, 24, 26);
        Box(36, 79, 4, 4, 0);
        Box(36, 91, 4, 4, 0);
        Check(111111, "recover an obscured skull above the timer");
        Box(36, 44, 4, 4, 0);
        Check(0, "a timer below an unrelated icon still means zero deaths");
    }
}
