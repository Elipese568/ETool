using System.Runtime.InteropServices;

using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

using Windows.UI;

namespace EliTool.Helpers;

// Helper class to workaround custom title bar bugs.
// DISCLAIMER: The resource key names and color values used below are subject to change. Do not depend on them.
// https://github.com/microsoft/TemplateStudio/issues/4516
internal class TitleBarHelper
{
    private const int WAINACTIVE = 0x00;
    private const int WAACTIVE = 0x01;
    private const int WMACTIVATE = 0x0006;

    [DllImport("user32.dll")]
    private static extern IntPtr GetActiveWindow();

    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern IntPtr SendMessage(IntPtr hWnd, int msg, int wParam, IntPtr lParam);

    public static void UpdateTitleBar(ElementTheme theme)
    {
        if (!App.MainWindow.ExtendsContentIntoTitleBar) return;

        var root = App.MainWindow.Content as FrameworkElement;
        if (theme == ElementTheme.Default)
            theme = root?.ActualTheme ?? ElementTheme.Default;
        if (theme == ElementTheme.Default)
            theme = Application.Current.RequestedTheme == ApplicationTheme.Light ? ElementTheme.Light : ElementTheme.Dark;

        var dark = theme == ElementTheme.Dark;
        var foreground = dark ? Colors.White : Colors.Black;
        var inactiveForeground = dark ? Color.FromArgb(0x66, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x66, 0x00, 0x00, 0x00);
        var hoverBackground = dark ? Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x1F, 0x00, 0x00, 0x00);
        var pressedBackground = dark ? Color.FromArgb(0x66, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x33, 0x00, 0x00, 0x00);

        // WinUI's caption buttons in a custom title bar read these resources; keep them in sync
        // for the app title text and as a fallback for hosts that ignore AppWindow.TitleBar colors.
        Application.Current.Resources["WindowCaptionForeground"] = new SolidColorBrush(foreground);
        Application.Current.Resources["WindowCaptionForegroundDisabled"] = new SolidColorBrush(inactiveForeground);
        Application.Current.Resources["WindowCaptionButtonBackgroundPointerOver"] = new SolidColorBrush(hoverBackground);
        Application.Current.Resources["WindowCaptionButtonBackgroundPressed"] = new SolidColorBrush(pressedBackground);
        Application.Current.Resources["WindowCaptionButtonStrokePointerOver"] = new SolidColorBrush(foreground);
        Application.Current.Resources["WindowCaptionButtonStrokePressed"] = new SolidColorBrush(foreground);
        Application.Current.Resources["WindowCaptionBackground"] = new SolidColorBrush(Colors.Transparent);
        Application.Current.Resources["WindowCaptionBackgroundDisabled"] = new SolidColorBrush(Colors.Transparent);

        // Direct AppWindow colors are authoritative for the three caption buttons in WinUI 3.
        // The old resource-only approach could leave them white in a light theme.
        if (App.MainWindow.AppWindow is { } appWindow)
        {
            var titleBar = appWindow.TitleBar;
            titleBar.ButtonForegroundColor = foreground;
            titleBar.ButtonInactiveForegroundColor = inactiveForeground;
            titleBar.ButtonHoverForegroundColor = foreground;
            titleBar.ButtonPressedForegroundColor = foreground;
            titleBar.ButtonBackgroundColor = Colors.Transparent;
            titleBar.ButtonInactiveBackgroundColor = Colors.Transparent;
            titleBar.ButtonHoverBackgroundColor = hoverBackground;
            titleBar.ButtonPressedBackgroundColor = pressedBackground;
        }

        if (App.AppTitlebar is TextBlock titleText)
            titleText.Foreground = new SolidColorBrush(foreground);

        var hwnd = WinRT.Interop.WindowNative.GetWindowHandle(App.MainWindow);
        if (hwnd == GetActiveWindow())
        {
            SendMessage(hwnd, WMACTIVATE, WAINACTIVE, IntPtr.Zero);
            SendMessage(hwnd, WMACTIVATE, WAACTIVE, IntPtr.Zero);
        }
        else
        {
            SendMessage(hwnd, WMACTIVATE, WAACTIVE, IntPtr.Zero);
            SendMessage(hwnd, WMACTIVATE, WAINACTIVE, IntPtr.Zero);
        }
    }

    public static void ApplySystemThemeToCaptionButtons()
    {
        if (App.MainWindow.Content is FrameworkElement root)
            UpdateTitleBar(root.ActualTheme);
    }
}
