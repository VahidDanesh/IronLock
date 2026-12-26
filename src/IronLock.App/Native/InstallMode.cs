namespace IronLock.App;

internal static class InstallMode
{
    public static string Marker => Path.Combine(AppContext.BaseDirectory, "mode.txt");

    public static bool User
    {
        get
        {
            if (File.Exists(Marker))
                return File.ReadAllText(Marker).Trim().Equals("user", StringComparison.OrdinalIgnoreCase);
            string root = Path.GetFullPath(AppContext.BaseDirectory)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string userRoot = Path.GetFullPath(Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Programs", "IronLock"));
            return root.Equals(userRoot, StringComparison.OrdinalIgnoreCase);
        }
    }
}
