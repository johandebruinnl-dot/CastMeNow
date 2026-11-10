using System.Buffers.Binary;

internal static class ScreenSaverBundle
{
    private static ReadOnlySpan<byte> Signature => "CastMeNowScrZip1"u8;
    internal const long MaximumBytes = 2L * 1024 * 1024 * 1024;
    internal const int MaximumEntries = 512;
    internal const int MaximumLoopBytes = 8 * 1024 * 1024;
    private const int FooterSize = sizeof(long) + 16;

    internal static byte[] CreateFooter(long bundleLength)
    {
        if (bundleLength is <= 0 or > MaximumBytes)
            throw new InvalidDataException("The screen saver project bundle has an invalid size.");

        var footer = new byte[FooterSize];
        BinaryPrimitives.WriteInt64LittleEndian(footer, bundleLength);
        Signature.CopyTo(footer.AsSpan(sizeof(long)));
        return footer;
    }

    internal static long ReadLength(Stream executable)
    {
        if (executable.Length <= FooterSize) return 0;

        Span<byte> footer = stackalloc byte[FooterSize];
        executable.Seek(-FooterSize, SeekOrigin.End);
        executable.ReadExactly(footer);
        if (!footer[sizeof(long)..].SequenceEqual(Signature)) return 0;

        var length = BinaryPrimitives.ReadInt64LittleEndian(footer);
        if (length is <= 0 or > MaximumBytes || length >= executable.Length - FooterSize)
            throw new InvalidDataException("The screen saver project bundle is incomplete.");
        return length;
    }

    internal static long GetBundleOffset(long executableLength, long bundleLength) =>
        executableLength - FooterSize - bundleLength;
}
