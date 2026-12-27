using SpikeCut;

internal static class ResultPanelChecks
{
    // A diagram of the score card. No game frames or artwork are needed.
    static byte[] Card(int spacing, bool menu)
    {
        var image = Enumerable.Repeat((byte)236, 150 * 150).ToArray();
        for (int row = 0; row < 6; row++)
        {
            int mid = 76 + (row - 3) * spacing;
            for (int y = mid - spacing / 3; y <= mid + spacing / 3; y++)
                Array.Fill(image, (byte)118, y * 150 + 75 - 3 * spacing, 6 * spacing);
            for (int y = mid - 2; y <= mid + 2; y++)
                for (int x = 68; x <= 82; x += 3)
                    image[y * 150 + x] = row >= 4 || menu ? (byte)228 : (byte)144;
        }
        return image;
    }

    internal static void Run()
    {
        foreach (int spacing in new[] { 12, 16, 20 })
            if (!ResultScreen.Match(Card(spacing, false)) || ResultScreen.MatchStatistics(Card(spacing, true)))
                throw new Exception("Statistics card and generic buttons confused");

        var frames = Enumerable.Range(0, 116).Select(i => new Sample(41, i * .1, 8)).ToList();
        if (Media.ResultWindows(frames).Any()) throw new Exception("Moving HUD triggered a statistics probe");
        var still = new Sample(41, 13, 8);
        frames.AddRange(Enumerable.Repeat(still, 12));
        if (Media.ResultWindows(frames).Single() != (116, 128)) throw new Exception("Stationary suffix missed");
        foreach (int i in new[] { 116, 117, 119, 120, 121, 122 }) frames[i] = still with { Result = true };
        Media.ConfirmStatistics(frames);
        if (frames[116] != still || frames[117] != still ||
            frames.Skip(119).Take(4).Any(f => f != new Sample(-1, -1, -1, 0, true)) ||
            Planner.Build(frames, [], new(Tail: false), true).Clips is not [{ Reason: "通关界面" }])
            throw new Exception("Cross-segment statistics or brief false positives handled incorrectly");
        Console.WriteLine("PASS challenge result card across a four-second boundary");
    }
}
