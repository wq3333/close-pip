namespace ClosePip.Core;

/// <summary>The Win32 properties that matter when deciding whether a window is a PiP window.</summary>
public readonly record struct WindowTraits(
    string ProcessName,
    string ClassName,
    string Title,
    bool IsVisible,
    bool IsMinimized,
    bool IsCloaked,
    bool IsTopmost,
    int Width,
    int Height,
    bool HasResizeFrame = false,
    bool HasMinimizeBox = false,
    bool HasMaximizeBox = false);

/// <summary>
/// Browser-owned controls found in the accessibility tree of a Chromium
/// Picture-in-Picture frame. Page content cannot set these view class names.
/// </summary>
public readonly record struct DocumentPipEvidence(
    bool HasCloseButton,
    bool HasBackToTabButton,
    bool HasOriginControl)
{
    public static DocumentPipEvidence None => default;
}

/// <summary>Pure classification rules; kept separate from Win32 enumeration for testing.</summary>
public static class PipWindowClassifier
{
    private static readonly HashSet<string> ChromiumProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "msedge",
        "chrome",
        "brave",
        "vivaldi",
        "opera",
        "opera_gx",
        "chromium",
    };

    private static readonly HashSet<string> FirefoxProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        "firefox",
    };

    public static bool IsChromiumClass(string? className) =>
        !string.IsNullOrEmpty(className) &&
        className.StartsWith("Chrome_WidgetWin_", StringComparison.OrdinalIgnoreCase);

    public static bool IsFirefoxClass(string? className) =>
        string.Equals(className, "MozillaWindowClass", StringComparison.OrdinalIgnoreCase);

    public static bool IsBrowserClass(string? className) =>
        IsChromiumClass(className) || IsFirefoxClass(className);

    public static bool IsPictureInPicture(in WindowTraits traits)
    {
        if (!traits.IsVisible || traits.IsMinimized || traits.IsCloaked || !traits.IsTopmost) return false;
        if (traits.Width <= 0 || traits.Height <= 0) return false;

        var processName = NormalizeProcessName(traits.ProcessName);
        var classMatchesChromium = IsChromiumClass(traits.ClassName) && ChromiumProcesses.Contains(processName);
        var classMatchesFirefox = IsFirefoxClass(traits.ClassName) && FirefoxProcesses.Contains(processName);
        if (!classMatchesChromium && !classMatchesFirefox) return false;

        return PipTitleCatalog.ContainsTitle(traits.Title);
    }

    /// <summary>
    /// Cheap Win32 checks for a Chromium document-PiP frame. Confirmation still
    /// requires browser-owned accessibility controls via <see cref="IsDocumentPictureInPicture"/>.
    /// </summary>
    public static bool IsDocumentPipCandidate(in WindowTraits traits)
    {
        if (!traits.IsVisible || traits.IsMinimized || traits.IsCloaked || !traits.IsTopmost) return false;
        if (traits.Width <= 0 || traits.Height <= 0) return false;
        if (!traits.HasResizeFrame || traits.HasMinimizeBox || traits.HasMaximizeBox) return false;

        var processName = NormalizeProcessName(traits.ProcessName);
        return IsChromiumClass(traits.ClassName) && ChromiumProcesses.Contains(processName);
    }

    public static bool IsDocumentPictureInPicture(in WindowTraits traits, in DocumentPipEvidence evidence)
    {
        if (!IsDocumentPipCandidate(traits)) return false;
        return evidence.HasCloseButton && (evidence.HasBackToTabButton || evidence.HasOriginControl);
    }

    public static string NormalizeProcessName(string? processName)
    {
        if (string.IsNullOrWhiteSpace(processName)) return string.Empty;
        processName = processName.Trim();
        return processName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            ? processName[..^4]
            : processName;
    }
}
