using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using Idm.Application.Intake;
using Idm.Domain.Intake;
using Idm.Domain.Settings;

namespace Idm.App.Intake;

/// <summary>
/// Listens for clipboard text on the window thread.
/// A change is decided by <see cref="ClipboardIntake.Read"/>. A match opens the add-download path.
/// An empty <see cref="AppSettings.CaptureExtensions"/> list removes the listener, which turns watching off.
/// This type does not read the network or write a file. Clipboard text is not written to a log.
/// </summary>
public sealed partial class ClipboardWatcher : IDisposable
{
    private readonly Window _window;
    private readonly Action<DownloadIntent> _openAdd;
    private HwndSource? _source;
    private string[] _extensions = [];
    private uint _seenSequence = uint.MaxValue;
    private bool _waitingForSource;
    private bool _listening;
    private bool _disposed;

    /// <summary>
    /// Watches <paramref name="window"/>'s thread.
    /// <paramref name="openAdd"/> receives a clipboard intent and must run the add-download path.
    /// </summary>
    public ClipboardWatcher(Window window, Action<DownloadIntent> openAdd)
    {
        ArgumentNullException.ThrowIfNull(window);
        ArgumentNullException.ThrowIfNull(openAdd);
        window.Dispatcher.VerifyAccess();
        _window = window;
        _openAdd = openAdd;
    }

    /// <summary>True while the native clipboard listener is attached.</summary>
    public bool IsWatching => _listening;

    /// <summary>
    /// Applies <see cref="AppSettings.CaptureExtensions"/>.
    /// An empty list stops listening. Call this on the window thread.
    /// </summary>
    public void Apply(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        _window.Dispatcher.VerifyAccess();
        ObjectDisposedException.ThrowIf(_disposed, this);
        _extensions = CopyExtensions(settings.CaptureExtensions);
        if (_extensions.Length == 0)
        {
            StopListening();
            return;
        }

        StartListening();
    }

    /// <summary>
    /// Decides <paramref name="text"/> with the current capture extensions and opens the add path on a match.
    /// Does not read the clipboard. The window thread calls this after a clipboard change.
    /// An empty capture list ignores the text.
    /// </summary>
    public void Consider(string? text)
    {
        _window.Dispatcher.VerifyAccess();
        if (_disposed || _extensions.Length == 0)
        {
            return;
        }

        var intent = ClipboardIntake.Read(text, _extensions);
        if (intent is null)
        {
            return;
        }

        _openAdd(intent);
    }

    /// <summary>Stops listening. The window can close after this returns.</summary>
    public void Dispose()
    {
        if (_window.Dispatcher.CheckAccess())
        {
            DisposeOnWindowThread();
            return;
        }

        // Closing can race a queued clipboard change. The window thread releases the listener.
        _ = _window.Dispatcher.InvokeAsync(DisposeOnWindowThread);
    }

    private void DisposeOnWindowThread()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _extensions = [];
        StopListening();
    }

    private void StartListening()
    {
        if (_listening || _waitingForSource)
        {
            return;
        }

        if (TryHook())
        {
            return;
        }

        _waitingForSource = true;
        _window.SourceInitialized += OnSourceInitialized;
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        _window.SourceInitialized -= OnSourceInitialized;
        _waitingForSource = false;
        if (_disposed || _extensions.Length == 0 || _listening)
        {
            return;
        }

        _ = TryHook();
    }

    private bool TryHook()
    {
        var hwnd = new WindowInteropHelper(_window).Handle;
        if (hwnd == IntPtr.Zero)
        {
            return false;
        }

        var source = HwndSource.FromHwnd(hwnd);
        if (source is null)
        {
            return false;
        }

        source.AddHook(WndProc);
        if (Native.AddClipboardFormatListener(hwnd) == 0)
        {
            source.RemoveHook(WndProc);
            return false;
        }

        _source = source;
        _listening = true;
        return true;
    }

    private void StopListening()
    {
        _window.SourceInitialized -= OnSourceInitialized;
        _waitingForSource = false;

        var source = _source;
        _source = null;
        _listening = false;
        if (source is null)
        {
            return;
        }

        try
        {
            var handle = source.Handle;
            if (handle != IntPtr.Zero)
            {
                _ = Native.RemoveClipboardFormatListener(handle);
            }
        }
        catch (ObjectDisposedException)
        {
            // The window handle is already gone.
        }
        catch (InvalidOperationException)
        {
            // The window handle is already gone.
        }

        try
        {
            source.RemoveHook(WndProc);
        }
        catch (ObjectDisposedException)
        {
            // The source is already disposed.
        }
        catch (InvalidOperationException)
        {
            // The source is already disposed.
        }
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == Native.WmClipboardUpdate)
        {
            OnClipboardChanged();
        }

        return IntPtr.Zero;
    }

    private void OnClipboardChanged()
    {
        if (_disposed || _extensions.Length == 0)
        {
            return;
        }

        var sequence = Native.GetClipboardSequenceNumber();
        if (sequence == _seenSequence)
        {
            return;
        }

        _seenSequence = sequence;

        string? text;
        try
        {
            text = ReadClipboardText();
        }
        catch (ExternalException)
        {
            return;
        }

        // Leave the clipboard message before opening the add dialog.
        _ = _window.Dispatcher.InvokeAsync(() => Consider(text));
    }

    private static string? ReadClipboardText()
    {
        if (!Clipboard.ContainsText())
        {
            return null;
        }

        return Clipboard.GetText();
    }

    private static string[] CopyExtensions(IReadOnlyList<string> extensions)
    {
        var copy = new List<string>(extensions.Count);
        foreach (var extension in extensions)
        {
            if (!string.IsNullOrWhiteSpace(extension))
            {
                copy.Add(extension);
            }
        }

        return copy.ToArray();
    }

    /// <summary>Clipboard listener messages. The call runs on the window thread.</summary>
    private static partial class Native
    {
        internal const int WmClipboardUpdate = 0x031D;

        [LibraryImport("user32.dll")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        internal static partial uint GetClipboardSequenceNumber();

        [LibraryImport("user32.dll", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        internal static partial int AddClipboardFormatListener(IntPtr hwnd);

        [LibraryImport("user32.dll", SetLastError = true)]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        internal static partial int RemoveClipboardFormatListener(IntPtr hwnd);
    }
}
