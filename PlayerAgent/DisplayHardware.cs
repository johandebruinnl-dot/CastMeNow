internal sealed record DisplayHardware(string? DisplayModel = null, int? ActiveWidth = null, int? ActiveHeight = null)
{
    public static readonly DisplayHardware Unknown = new();

    public static DisplayHardware FromReport(string? model, long width, long height)
    {
        model = model?.Trim();
        if (string.IsNullOrEmpty(model) || model.Length > 120 || model.Any(char.IsControl)) model = null;
        return width is > 0 and <= 32768 && height is > 0 and <= 32768
            ? new DisplayHardware(model, (int)width, (int)height)
            : new DisplayHardware(model);
    }
}
