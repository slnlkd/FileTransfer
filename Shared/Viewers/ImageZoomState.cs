namespace RemoteFiles.Desktop;

/// <summary>
/// 管理图片浏览器的缩放比例、适应窗口模式与百分比计算。
/// </summary>
public sealed class ImageZoomState
{
    public const double MinZoom = 0.05;
    public const double MaxZoom = 8.0;

    public double Zoom { get; private set; } = 1.0;
    public bool FitMode { get; set; } = true;

    public static double Clamp(double value) => Math.Clamp(value, MinZoom, MaxZoom);

    public void SetZoom(double value, bool fitMode)
    {
        Zoom = Clamp(value);
        FitMode = fitMode;
    }

    public static double CalculateFitZoom(double availableWidth, double availableHeight, int pixelWidth, int pixelHeight)
    {
        if (availableWidth <= 0 || availableHeight <= 0 || pixelWidth <= 0 || pixelHeight <= 0)
            return 1.0;
        double fit = Math.Min(availableWidth / pixelWidth, availableHeight / pixelHeight);
        return Clamp(Math.Min(fit, 1.0));
    }

    public string FormatPercent() => $"{Math.Round(Zoom * 100)}%";

    public static bool TryParsePercent(string? text, out double zoom)
    {
        zoom = 1.0;
        if (string.IsNullOrWhiteSpace(text)) return false;
        string trimmed = text.Trim().TrimEnd('%', ' ');
        if (!double.TryParse(trimmed, out double percent) || !double.IsFinite(percent))
            return false;
        zoom = Clamp(percent / 100.0);
        return true;
    }
}
