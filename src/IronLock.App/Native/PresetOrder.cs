namespace IronLock.App;

internal static class PresetOrder
{
    private static readonly string PathName = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "IronLock", "preset-order.txt");

    public static Preset[] Load()
    {
        var known = BuiltInPresets.All.ToDictionary(p => p.Name, StringComparer.OrdinalIgnoreCase);
        var ordered = new List<Preset>();
        if (File.Exists(PathName))
        {
            foreach (var name in File.ReadAllLines(PathName))
            {
                if (known.Remove(name.Trim(), out var preset)) ordered.Add(preset);
            }
        }
        bool placeYouTubeVideo = known.Remove(BuiltInPresets.YouTubeVideo.Name, out var youtubeVideo);
        foreach (var preset in BuiltInPresets.All)
            if (known.ContainsKey(preset.Name)) ordered.Add(preset);
        if (placeYouTubeVideo && youtubeVideo != null)
        {
            int shortsIndex = ordered.FindIndex(p => p.Name == "YouTube Shorts");
            if (shortsIndex >= 0) ordered.Insert(shortsIndex + 1, youtubeVideo);
            else ordered.Add(youtubeVideo);
        }
        return [.. ordered];
    }

    public static void Save(IEnumerable<Preset> presets)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(PathName)!);
        File.WriteAllLines(PathName, presets.Select(p => p.Name));
    }

    public static Preset[] Move(Preset[] order, int index, int delta) =>
        MoveTo(order, index, index + delta);

    public static Preset[] MoveTo(Preset[] order, int from, int to)
    {
        if (from < 0 || to < 0 || from >= order.Length || to >= order.Length || from == to) return order;
        var item = order[from];
        if (from < to) Array.Copy(order, from + 1, order, from, to - from);
        else Array.Copy(order, to, order, to + 1, from - to);
        order[to] = item;
        Save(order);
        return order;
    }

    public static void SaveVisible(Preset[] order, IEnumerable<string> visibleNames, int visibleCount)
    {
        var visible = visibleNames.Select(name => order.First(p => p.Name == name)).ToArray();
        Save(visible.Concat(order.Skip(visibleCount)));
    }

    public static int LogoIndex(Preset preset) =>
        preset.Name == BuiltInPresets.YouTubeVideo.Name ? 2 :
        Array.FindIndex(BuiltInPresets.All, x => x.Name == preset.Name);

    public static int LogoIndexFor(string name)
    {
        if (string.IsNullOrWhiteSpace(name)) return -1;
        string clean = name.Trim().Split('/')[0];
        if (clean.StartsWith("www.", StringComparison.OrdinalIgnoreCase)) clean = clean[4..];
        else if (clean.StartsWith("m.", StringComparison.OrdinalIgnoreCase)) clean = clean[2..];
        else if (clean.StartsWith("web.", StringComparison.OrdinalIgnoreCase)) clean = clean[4..];
        foreach (var preset in BuiltInPresets.All)
        {
            if (preset.Apps.Any(a => a.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
                return LogoIndex(preset);
            if (preset.Sites.Any(s =>
            {
                string host = s.Split('/')[0];
                return host.Equals(name, StringComparison.OrdinalIgnoreCase) || host.Equals(clean, StringComparison.OrdinalIgnoreCase);
            }))
                return LogoIndex(preset);
        }
        return -1;
    }
}
