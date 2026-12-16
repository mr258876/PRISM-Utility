namespace PRISM_Utility.Core.Services;

/// <summary>Excludes other PRISM hosts from the scanner for the lifetime of a USB lease.</summary>
public sealed class ScannerProcessLock
{
    public const string BusyMessage = "Scanner is busy. Disconnect it in the other PRISM process and retry.";
    private readonly string _name;

    public ScannerProcessLock() : this(@"Global\PRISM.FilmScanner.UsbLease")
    {
    }

    internal ScannerProcessLock(string name) => _name = name;

    // Creating the named object is atomic. Only its creator keeps a handle. Closing that
    // handle from any thread (or terminating the process) releases the name without a wait.
    internal IDisposable? TryAcquire()
    {
        try
        {
            var handle = new EventWaitHandle(false, EventResetMode.ManualReset, _name, out var created);
            if (created)
                return handle;

            handle.Dispose();
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            // An existing handle in a different Windows account may deny access.
            return null;
        }
    }
}
