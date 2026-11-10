using System.Runtime.InteropServices;

internal static class NativeMethods
{
    private const int WsChild = 0x40000000;
    private const int WsPopup = unchecked((int)0x80000000);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    internal static extern bool IsWindow(IntPtr window);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetClientRect(IntPtr window, out Rect rect);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetLastInputInfo(ref LastInputInfo info);

    internal static void SetPreviewParent(CreateParams parameters, IntPtr parent)
    {
        parameters.Parent = parent;
        parameters.Style = (parameters.Style & ~WsPopup) | WsChild;
    }

    internal static Size? GetPreviewSize(IntPtr parent) => GetClientRect(parent, out var rect)
        ? new Size(rect.Right - rect.Left, rect.Bottom - rect.Top)
        : null;

    internal static uint? GetLastInputTime()
    {
        var info = new LastInputInfo { Size = (uint)Marshal.SizeOf<LastInputInfo>() };
        return GetLastInputInfo(ref info) ? info.Time : null;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct LastInputInfo
    {
        public uint Size, Time;
    }
}
