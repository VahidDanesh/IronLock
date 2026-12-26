using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Media;

namespace IronLock.App;

internal static class DwmGlassHelper
{
    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
    [DllImport("dwmapi.dll")]
    private static extern int DwmExtendFrameIntoClientArea(IntPtr hwnd, ref ThicknessInt margins);
    [StructLayout(LayoutKind.Sequential)]
    private struct ThicknessInt { public int Left, Right, Top, Bottom; }
    public static void Attach(Window w, bool modal = true)
    {
        w.SourceInitialized += (_, _) => Apply(w, modal);
        w.SetResourceReference(Window.ForegroundProperty, "Ink");
        w.SetResourceReference(Window.BackgroundProperty, "Base");
        w.FontFamily = new("Segoe UI");
        w.FontSize = 14;
    }
    public static void Apply(Window w, bool modal)
    {
        var hwnd = new WindowInteropHelper(w).Handle;
        if (hwnd == IntPtr.Zero) return;
        int dark = App.Light ? 0 : 1, radius = 1, type = 1;
        DwmSetWindowAttribute(hwnd, 20, ref dark, 4);
        DwmSetWindowAttribute(hwnd, 33, ref radius, 4);
        DwmSetWindowAttribute(hwnd, 38, ref type, 4);
        if (HwndSource.FromHwnd(hwnd) is { CompositionTarget: { } target } &&
            Application.Current.FindResource("Base") is SolidColorBrush baseBrush)
            target.BackgroundColor = baseBrush.Color;
    }
}
