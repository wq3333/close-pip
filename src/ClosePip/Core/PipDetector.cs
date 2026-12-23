using System.Diagnostics;
using System.Text;
using ClosePip.Interop;

namespace ClosePip.Core;

public enum PipKind
{
    Video,
    Document,
}

public sealed record PipWindow(
    IntPtr Handle,
    uint ProcessId,
    string ProcessName,
    string ClassName,
    string Title,
    PipKind Kind);

/// <summary>Finds top-level browser PiP windows in z-order (topmost first).</summary>
public static class PipDetector
{
    public static IReadOnlyList<PipWindow> FindAll() => FindAll(new UiaDocumentPipProbe());

    internal static IReadOnlyList<PipWindow> FindAll(IDocumentPipProbe probe)
    {
        var result = new List<PipWindow>();
        EnumWindowsProc callback = (hWnd, _) =>
        {
            try
            {
                var window = Describe(hWnd, probe);
                if (window is not null) result.Add(window);
            }
            catch
            {
                // One inaccessible window must not break the enumeration.
            }

            return true;
        };

        NativeMethods.EnumWindows(callback, IntPtr.Zero);
        GC.KeepAlive(callback);
        return result;
    }

    public static PipWindow? FindTopmost() => FindAll().FirstOrDefault();

    private static PipWindow? Describe(IntPtr hWnd, IDocumentPipProbe probe)
    {
        if (hWnd == IntPtr.Zero || !NativeMethods.IsWindowVisible(hWnd) || NativeMethods.IsIconic(hWnd))
        {
            return null;
        }

        var className = GetClassName(hWnd);
        if (!PipWindowClassifier.IsBrowserClass(className)) return null;

        var extendedStyle = NativeMethods.GetWindowLongPtrW(hWnd, NativeMethods.GWL_EXSTYLE).ToInt64();
        var isTopmost = (extendedStyle & NativeMethods.WS_EX_TOPMOST) != 0;
        if (!isTopmost) return null;

        var style = NativeMethods.GetWindowLongPtrW(hWnd, NativeMethods.GWL_STYLE).ToInt64();
        var hasResizeFrame = (style & NativeMethods.WS_THICKFRAME) != 0;
        var hasMinimizeBox = (style & NativeMethods.WS_MINIMIZEBOX) != 0;
        var hasMaximizeBox = (style & NativeMethods.WS_MAXIMIZEBOX) != 0;

        var title = GetWindowText(hWnd);
        var titleMatches = PipTitleCatalog.ContainsTitle(title);
        var looksLikeDocumentFrame = hasResizeFrame && !hasMinimizeBox && !hasMaximizeBox;
        if (!titleMatches && !looksLikeDocumentFrame) return null;

        if (IsCloaked(hWnd)) return null;

        if (!NativeMethods.GetWindowRect(hWnd, out var rect)) return null;
        var width = rect.Right - rect.Left;
        var height = rect.Bottom - rect.Top;
        if (width <= 0 || height <= 0) return null;

        _ = NativeMethods.GetWindowThreadProcessId(hWnd, out var processId);
        if (processId == 0) return null;
        var processName = GetProcessName(processId);
        if (string.IsNullOrEmpty(processName)) return null;

        var traits = new WindowTraits(
            processName,
            className,
            title,
            IsVisible: true,
            IsMinimized: false,
            IsCloaked: false,
            IsTopmost: isTopmost,
            Width: width,
            Height: height,
            HasResizeFrame: hasResizeFrame,
            HasMinimizeBox: hasMinimizeBox,
            HasMaximizeBox: hasMaximizeBox);

        if (titleMatches && PipWindowClassifier.IsPictureInPicture(traits))
        {
            return new PipWindow(hWnd, processId, processName, className, title, PipKind.Video);
        }

        if (!PipWindowClassifier.IsDocumentPipCandidate(traits)) return null;

        var evidence = probe.Probe(hWnd);
        if (!PipWindowClassifier.IsDocumentPictureInPicture(traits, evidence)) return null;

        return new PipWindow(hWnd, processId, processName, className, title, PipKind.Document);
    }

    private static string GetWindowText(IntPtr hWnd)
    {
        var buffer = new StringBuilder(1024);
        _ = NativeMethods.GetWindowTextW(hWnd, buffer, buffer.Capacity);
        return buffer.ToString();
    }

    private static string GetClassName(IntPtr hWnd)
    {
        var buffer = new StringBuilder(256);
        _ = NativeMethods.GetClassNameW(hWnd, buffer, buffer.Capacity);
        return buffer.ToString();
    }

    private static bool IsCloaked(IntPtr hWnd)
    {
        var hr = NativeMethods.DwmGetWindowAttribute(
            hWnd,
            NativeMethods.DWMWA_CLOAKED,
            out var cloaked,
            sizeof(int));
        return hr == 0 && cloaked != 0;
    }

    private static string? GetProcessName(uint processId)
    {
        var processHandle = NativeMethods.OpenProcess(
            NativeMethods.PROCESS_QUERY_LIMITED_INFORMATION,
            false,
            processId);
        if (processHandle != IntPtr.Zero)
        {
            try
            {
                var path = new StringBuilder(1024);
                var length = (uint)path.Capacity;
                if (NativeMethods.QueryFullProcessImageNameW(processHandle, 0, path, ref length) && length > 0)
                {
                    return Path.GetFileNameWithoutExtension(path.ToString());
                }
            }
            finally
            {
                NativeMethods.CloseHandle(processHandle);
            }
        }

        try
        {
            using var process = Process.GetProcessById(unchecked((int)processId));
            return process.ProcessName;
        }
        catch
        {
            return null;
        }
    }
}
