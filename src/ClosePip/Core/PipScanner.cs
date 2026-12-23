using ClosePip.Interop;

namespace ClosePip.Core;

/// <summary>
/// Serializes window scans on worker threads. UI Automation can wait on a busy
/// browser, so neither the UI thread nor the keyboard hook runs a scan.
/// </summary>
internal sealed class PipScanner : IDisposable
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly IDocumentPipProbe _probe;
    private volatile bool _disposed;

    internal PipScanner(IDocumentPipProbe? probe = null)
    {
        _probe = probe ?? new UiaDocumentPipProbe();
    }

    internal async Task<IReadOnlyList<PipWindow>> ScanAsync()
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_disposed) return Array.Empty<PipWindow>();
            return await Task.Run(() => PipDetector.FindAll(_probe)).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
    }

    public void Dispose()
    {
        _disposed = true;
    }
}
