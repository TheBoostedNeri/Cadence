using System.Runtime.InteropServices;
using Cadence.Services;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using WinRT.Interop;

namespace Cadence.Helpers;

/// <summary>
/// Remembers where the window was and how big, and whether it was maximized, as the Compose
/// desktop app does. A maximized window keeps the place it had before, so un-maximizing it next
/// time puts it back. A place that's no longer on any screen falls back to the default.
/// </summary>
internal static partial class WindowPlacement
{
    private const string StoreName = "window";
    private const int DefaultWidth = 1280;
    private const int DefaultHeight = 840;
    private const int MinimumSize = 480;

    public static void Restore(Window window)
    {
        var store = AppServices.Storage.KeyValueStore(StoreName);
        var hwnd = WindowNative.GetWindowHandle(window);
        if (store.GetDouble("x") is { } x && store.GetDouble("y") is { } y
            && store.GetDouble("width") is { } width && store.GetDouble("height") is { } height
            && width >= MinimumSize && height >= MinimumSize)
        {
            var bounds = new Rect((int)x, (int)y, (int)(x + width), (int)(y + height));
            // The title bar, where it's dragged from, has to be on a screen.
            var titleBar = bounds with { Bottom = bounds.Top + 48 };
            if (MonitorFromRect(ref titleBar, MonitorDefaultToNull) != 0)
            {
                var placement = new Placement
                {
                    Length = Marshal.SizeOf<Placement>(),
                    ShowCommand = ShowNormal,
                    NormalPosition = bounds,
                };
                SetWindowPlacement(hwnd, ref placement);
                if (store.GetBoolean("maximized", false) && window.AppWindow.Presenter is OverlappedPresenter presenter) presenter.Maximize();
                return;
            }
        }
        Center(window);
    }

    public static void Save(Window window)
    {
        var hwnd = WindowNative.GetWindowHandle(window);
        var placement = new Placement { Length = Marshal.SizeOf<Placement>() };
        if (!GetWindowPlacement(hwnd, ref placement)) return;
        var bounds = placement.NormalPosition;
        var store = AppServices.Storage.KeyValueStore(StoreName);
        store.Edit(edit =>
        {
            edit.PutDouble("x", bounds.Left);
            edit.PutDouble("y", bounds.Top);
            edit.PutDouble("width", bounds.Right - bounds.Left);
            edit.PutDouble("height", bounds.Bottom - bounds.Top);
            edit.PutBoolean("maximized", placement.ShowCommand == ShowMaximized);
        });
    }

    private static void Center(Window window)
    {
        var area = DisplayArea.GetFromWindowId(window.AppWindow.Id, DisplayAreaFallback.Primary).WorkArea;
        var scale = Win32Dpi(window) / 96.0;
        var width = Math.Min((int)(DefaultWidth * scale), area.Width);
        var height = Math.Min((int)(DefaultHeight * scale), area.Height);
        window.AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(
            area.X + (area.Width - width) / 2,
            area.Y + (area.Height - height) / 2,
            width,
            height));
    }

    private static uint Win32Dpi(Window window)
    {
        var dpi = GetDpiForWindow(WindowNative.GetWindowHandle(window));
        return dpi == 0 ? 96 : dpi;
    }

    private const int ShowNormal = 1;
    private const int ShowMaximized = 3;
    private const uint MonitorDefaultToNull = 0;

    [StructLayout(LayoutKind.Sequential)]
    private record struct Rect(int Left, int Top, int Right, int Bottom);

    [StructLayout(LayoutKind.Sequential)]
    private struct Point
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Placement
    {
        public int Length;
        public int Flags;
        public int ShowCommand;
        public Point MinPosition;
        public Point MaxPosition;
        public Rect NormalPosition;
    }

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetWindowPlacement(nint hwnd, ref Placement placement);

    [LibraryImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetWindowPlacement(nint hwnd, ref Placement placement);

    [LibraryImport("user32.dll")]
    private static partial nint MonitorFromRect(ref Rect rect, uint flags);

    [LibraryImport("user32.dll")]
    private static partial uint GetDpiForWindow(nint hwnd);
}
