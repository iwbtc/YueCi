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

    static void Leaderboard()
    {
        var blank = new Sample(-1, -1, -1);
        var trophy = new Sample(151, 7.68, 6.36);
        // X has gone off-screen at the portal. A single dim frame splits
        // the four visible HUD frames before the rating becomes readable.
        List<Sample> frames = [
            ..Enumerable.Range(0, 190).Select(i => new Sample(151, .1 * i, 8)),
            new Sample(151, -1, 8),
            ..Enumerable.Range(0, 18).Select(i => blank with { DimLevel = (byte)(161 - 8 * i) }),
            ..Enumerable.Repeat(blank, 22),
            trophy, blank with { DimLevel = 164 }, trophy, trophy, trophy,
            ..Enumerable.Repeat(blank, 420)
        ];
        const int start = 236, resume = start + 279;
        // No second seek for a long empty menu, a false hit or an already
        // readable score. A lone HUD flicker without gameplay is ignored.
        foreach (int hits in new[] { 0, 1, 24 })
        {
            for (int j = 0; j < 24; j++) frames[start + j] = blank with { Result = j < hits };
            if (Media.ResultWindows(frames).Any(w => w.From > start))
                throw new Exception("Unnecessary extended score probe");
        }
        if (Media.ResultWindows([blank, blank, trophy, ..Enumerable.Repeat(blank, 90)]).Any())
            throw new Exception("Unrelated HUD flicker triggered a probe");
        for (int i = start; i < start + 24; i++) frames[i] = blank;
        var brief = frames.ToList();
        for (int i = start - 5; i < start - 1; i++) brief[i] = blank;
        if (!Media.ResultWindows(brief).Any(w => w.From == start))
            throw new Exception("Missed rating after a one-frame trophy room");

        // Model the lazy, four-second block reads in Session.Finish. The
        // first nine-frame rating straddles the boundary at frame 240.
        const int block = Reader.Hz * 4;
        foreach (var (from, to) in Media.ResultWindows(frames))
            for (int k = from / block; k * block < to; k++)
                for (int j = Math.Max(from, k * block); j < Math.Min(to, (k + 1) * block); j++)
                    if (j >= start && j < start + 9 || j >= resume && j < resume + 18)
                        frames[j] = blank with { Result = true };
        if (Planner.Build(frames, [], new(Tail: false)).Clips is not
                [{ Reason: "通关界面" } win, { Reason: "通关结算" } vote] ||
            win.End != (start + 8) / 30d || vote.Start != (resume + 1) / 30d || vote.End != (resume + 17) / 30d)
            throw new Exception("Missing clear or leaderboard included in result");
        Console.WriteLine("PASS brief rating and return after nine-second leaderboard");
    }

    internal static void Run()
    {
        Leaderboard();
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
