using System.Diagnostics;
using System.Windows.Threading;
using Forms = System.Windows.Forms;

namespace IronLock.App;

public partial class App : Application
{
    private Mutex? single;
    private EventWaitHandle? reopen;
    private RegisteredWaitHandle? listener;
    private Forms.NotifyIcon? tray;
    private PipeClientService? client;
    private MainWindow? desktop;
    private static string Preferences => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "IronLock", "theme.txt");
    private static string CustomPreferences => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "IronLock", "theme-custom.txt");
    public static string ThemeName { get; private set; } = "dark";
    public static string CustomBase { get; private set; } = "dark";
    public static string CustomAccent { get; private set; } = "#5EB1C4";
    public static bool Light => ThemeName is "light" or "classic-light" || ThemeName == "custom" && CustomBase == "light";

    public static void Theme(string name, bool save = true)
    {
        foreach (var key in new[] { "Accent", "Primary", "OnPrimary", "Selected", "Hover" })
            Current.Resources.Remove(key);
        ThemeName = name is "classic" or "classic-light" or "light" or "ocean" or "custom" ? name : "dark";
        string file = ThemeName switch
        {
            "classic" => "Classic",
            "classic-light" => "ClassicLight",
            "light" => "Light",
            "ocean" => "Ocean",
            "custom" => CustomBase == "light" ? "ClassicLight" : "Classic",
            _ => "Dark"
        };
        Current.Resources.MergedDictionaries[0] = new ResourceDictionary { Source = new Uri($"Themes/Glass{file}.xaml", UriKind.Relative) };
        if (ThemeName == "custom") ApplyAccent(CustomAccent);
        foreach (Window w in Current.Windows) DwmGlassHelper.Apply(w, w != Current.MainWindow);
        if (save)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(Preferences)!);
            File.WriteAllText(Preferences, ThemeName);
        }
    }

    public static void Custom(string basis, string accent, bool save = true)
    {
        CustomBase = basis == "light" ? "light" : "dark";
        CustomAccent = NormalizeAccent(accent) ?? CustomAccent;
        Theme("custom", save);
        if (save)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(CustomPreferences)!);
            File.WriteAllText(CustomPreferences, CustomBase + Environment.NewLine + CustomAccent);
        }
    }

    public static string? NormalizeAccent(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        string hex = value.Trim();
        if (!hex.StartsWith('#')) hex = "#" + hex;
        if (hex.Length == 4)
            hex = $"#{hex[1]}{hex[1]}{hex[2]}{hex[2]}{hex[3]}{hex[3]}";
        try
        {
            var color = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(hex)!;
            return $"#{color.R:X2}{color.G:X2}{color.B:X2}";
        }
        catch (FormatException) { return null; }
        catch (NotSupportedException) { return null; }
    }

    static void LoadCustom()
    {
        if (!File.Exists(CustomPreferences)) return;
        var lines = File.ReadAllLines(CustomPreferences);
        if (lines.Length > 0) CustomBase = lines[0].Trim() == "light" ? "light" : "dark";
        if (lines.Length > 1) CustomAccent = NormalizeAccent(lines[1]) ?? CustomAccent;
    }

    static void ApplyAccent(string hex)
    {
        var accent = (System.Windows.Media.Color)System.Windows.Media.ColorConverter.ConvertFromString(hex)!;
        Paint("Accent", accent);
        Paint("Primary", accent);
        Paint("OnPrimary", Luma(accent) > 160 ? System.Windows.Media.Color.FromRgb(0x11, 0x11, 0x11) : System.Windows.Media.Colors.White);
        Paint("Selected", Mix(ColorOf("Selected"), accent, Light ? 0.22 : 0.32));
        Paint("Hover", Mix(ColorOf("Hover"), accent, Light ? 0.10 : 0.16));
    }

    static void Paint(string key, System.Windows.Media.Color color)
    {
        var brush = new System.Windows.Media.SolidColorBrush(color);
        Current.Resources[key] = brush;
        Current.Resources.MergedDictionaries[0][key] = brush;
    }

    static System.Windows.Media.Color ColorOf(string key) =>
        ((System.Windows.Media.SolidColorBrush)Current.FindResource(key)).Color;

    static double Luma(System.Windows.Media.Color color) => 0.299 * color.R + 0.587 * color.G + 0.114 * color.B;

    static System.Windows.Media.Color Mix(System.Windows.Media.Color from, System.Windows.Media.Color to, double amount) =>
        System.Windows.Media.Color.FromRgb(
            (byte)(from.R + (to.R - from.R) * amount),
            (byte)(from.G + (to.G - from.G) * amount),
            (byte)(from.B + (to.B - from.B) * amount));

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        bool test = e.Args.Contains("--self-test"), local = test || e.Args.Contains("--local-dev");
        var instance = @"Local\IronLock.UI" + (test ? Process.GetCurrentProcess().Id.ToString() : local ? ".Demo" : "");
        single = new Mutex(true, instance, out var first);
        reopen = new EventWaitHandle(false, EventResetMode.AutoReset, instance + ".Open");
        if (!first) { reopen.Set(); Shutdown(); return; }
        try
        {
            if (!test)
            {
                LoadCustom();
                if (File.Exists(Preferences)) Theme(File.ReadAllText(Preferences).Trim(), false);
            }
            client = new(local);
            var main = desktop = new MainWindow(client, test);
            MainWindow = main;
            if (test) { main.Loaded += async (_, _) => await main.SelfTest(); main.Show(); return; }
            void Show()
            {
                main.Show();
                if (main.WindowState == WindowState.Minimized) main.WindowState = WindowState.Normal;
                main.Activate();
            }
            listener = ThreadPool.RegisterWaitForSingleObject(reopen, (_, _) => Dispatcher.BeginInvoke(Show), null, -1, false);
            var menu = new Forms.ContextMenuStrip();
            menu.Items.Add("Open IronLock", null, (_, _) => Show());
            menu.Items.Add("Exit tray", null, (_, _) => Shutdown());
            tray = new Forms.NotifyIcon
            {
                Icon = System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!),
                Text = local ? "IronLock · Simulation" : InstallMode.User ? "IronLock · This account" : "IronLock",
                Visible = true,
                ContextMenuStrip = menu
            };
            tray.DoubleClick += (_, _) => Show();
            if (!e.Args.Contains("--tray")) Show();
            if (!local) main.Loaded += (_, _) => main.ShowWelcome();
        }
        catch (Exception ex)
        {
            if (test) File.WriteAllText("self-test-failure.log", ex.ToString());
            else MessageBox.Show(ex.Message, "IronLock");
            Shutdown(1);
        }
    }
    protected override void OnExit(ExitEventArgs e)
    {
        desktop?.StopTracking();
        tray?.Dispose();
        listener?.Unregister(null);
        reopen?.Dispose();
        single?.Dispose();
        client?.Dispose();
        base.OnExit(e);
    }
}
