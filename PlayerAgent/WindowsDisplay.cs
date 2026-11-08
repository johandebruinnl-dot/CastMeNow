using System.Runtime.InteropServices;

internal static class WindowsDisplay
{
    private const uint ActivePaths = 0x02;
    private const uint VirtualModeAware = 0x10;
    private const uint PathSupportsVirtualMode = 0x08;
    private const uint SourceMode = 1;
    private const uint TargetMode = 2;
    private const uint GetTargetName = 2;
    private const int InsufficientBuffer = 122;

    public static DisplayHardware Read()
    {
        const uint flags = ActivePaths | VirtualModeAware;
        // The active topology can change between the buffer-size query and the data query.
        for (var attempt = 0; attempt < 3; attempt++)
        {
            if (GetDisplayConfigBufferSizes(flags, out var pathCount, out var modeCount) != 0
                || pathCount == 0 || modeCount == 0) break;

            var paths = new PathInfo[pathCount];
            var modes = new ModeInfo[modeCount];
            var result = QueryDisplayConfig(flags, ref pathCount, paths, ref modeCount, modes, IntPtr.Zero);
            if (result == InsufficientBuffer) continue;
            if (result != 0) break;

            var primaryPaths = paths.Take((int)pathCount).Where(path => path.Target.Available != 0
                && IsPrimary(path, modes, modeCount)).Take(2).ToArray();
            // Mirrored outputs can have different displays behind the same primary source.
            if (primaryPaths.Length != 1) break;

            var primary = primaryPaths[0];
            var nameRequest = new TargetName
            {
                Header = new DeviceHeader
                {
                    Type = GetTargetName,
                    Size = (uint)Marshal.SizeOf<TargetName>(),
                    Adapter = primary.Target.Adapter,
                    Id = primary.Target.Id
                }
            };
            var model = DisplayConfigGetDeviceInfo(ref nameRequest) == 0 ? nameRequest.FriendlyName : null;
            var targetIndex = ModeIndex(primary, primary.Target.ModeIndex);
            var signal = targetIndex < modeCount && modes[targetIndex].Type == TargetMode
                ? modes[targetIndex].Data.Signal : default;
            return DisplayHardware.FromReport(model, signal.ActiveWidth, signal.ActiveHeight);
        }

        return DisplayHardware.Unknown;
    }

    private static bool IsPrimary(PathInfo path, ModeInfo[] modes, uint modeCount)
    {
        var index = ModeIndex(path, path.Source.ModeIndex);
        return index < modeCount && modes[index].Type == SourceMode
            && modes[index].Data.Source is { X: 0, Y: 0 };
    }

    private static uint ModeIndex(PathInfo path, uint index)
        => (path.Flags & PathSupportsVirtualMode) == 0 ? index : index >> 16;

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern int GetDisplayConfigBufferSizes(uint flags, out uint pathCount, out uint modeCount);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern int QueryDisplayConfig(uint flags, ref uint pathCount, [Out] PathInfo[] paths,
        ref uint modeCount, [Out] ModeInfo[] modes, IntPtr topology);

    [DllImport("user32.dll", ExactSpelling = true)]
    private static extern int DisplayConfigGetDeviceInfo(ref TargetName name);

    [StructLayout(LayoutKind.Sequential)]
    private struct AdapterId { public uint Low; public int High; }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rational { public uint Numerator; public uint Denominator; }

    [StructLayout(LayoutKind.Sequential)]
    private struct PathSource
    {
        public AdapterId Adapter;
        public uint Id;
        public uint ModeIndex;
        public uint Status;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PathTarget
    {
        public AdapterId Adapter;
        public uint Id;
        public uint ModeIndex;
        public uint OutputTechnology;
        public uint Rotation;
        public uint Scaling;
        public Rational RefreshRate;
        public uint ScanlineOrdering;
        public int Available;
        public uint Status;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PathInfo { public PathSource Source; public PathTarget Target; public uint Flags; }

    [StructLayout(LayoutKind.Sequential)]
    private struct SourceInfo { public uint Width; public uint Height; public uint PixelFormat; public int X; public int Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct VideoSignal
    {
        public ulong PixelRate;
        public Rational HSync;
        public Rational VSync;
        public uint ActiveWidth;
        public uint ActiveHeight;
        public uint TotalWidth;
        public uint TotalHeight;
        public uint Standard;
        public uint ScanlineOrdering;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct ModeData
    {
        [FieldOffset(0)] public SourceInfo Source;
        [FieldOffset(0)] public VideoSignal Signal;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ModeInfo { public uint Type; public uint Id; public AdapterId Adapter; public ModeData Data; }

    [StructLayout(LayoutKind.Sequential)]
    private struct DeviceHeader { public uint Type; public uint Size; public AdapterId Adapter; public uint Id; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct TargetName
    {
        public DeviceHeader Header;
        public uint Flags;
        public uint OutputTechnology;
        public ushort ManufacturerId;
        public ushort ProductCode;
        public uint ConnectorInstance;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string? FriendlyName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string? DevicePath;
    }
}
