namespace PromptClipboard.Infrastructure.Platform;

using PromptClipboard.Domain.Interfaces;
using Serilog;
using System.Runtime.InteropServices;
using System.Windows;

public sealed class Win32ClipboardService : IClipboardService
{
    private readonly ILogger _log;
    private static readonly string MarkerFormat = "PromptClipboard.Marker";
    private static readonly int[] LockedRetryDelaysMs = [30, 60, 120, 250, 500, 1000];

    public Win32ClipboardService(ILogger log)
    {
        _log = log;
    }

    public IClipboardSnapshot Save()
    {
        return RetryClipboardOp(() =>
        {
            var data = Clipboard.GetDataObject();
            if (data == null)
                return new ClipboardSnapshot(null);

            var snapshot = new DataObject();
            foreach (var format in data.GetFormats())
            {
                try
                {
                    var obj = data.GetData(format);
                    if (obj != null)
                        snapshot.SetData(format, obj);
                }
                catch
                {
                    // Some formats may not be retrievable
                }
            }
            return new ClipboardSnapshot(snapshot);
        }, "Save");
    }

    public async Task SetTextWithMarkerAsync(string text, Guid operationId, CancellationToken ct = default)
    {
        // CF_UNICODETEXT ends lines with CRLF; prompts are often stored with LF
        text = text.Replace("\r\n", "\n").Replace("\n", "\r\n");

        for (var attempt = 0; !NativeMethods.OpenClipboard(IntPtr.Zero); attempt++)
        {
            if (attempt == LockedRetryDelaysMs.Length)
                throw new InvalidOperationException("Another application keeps the clipboard locked");

            _log.Debug("Clipboard is locked, attempt {Attempt}, retrying in {Delay}ms...",
                attempt + 1, LockedRetryDelaysMs[attempt]);
            await Task.Delay(LockedRetryDelaysMs[attempt], ct);
        }

        // Native Win32 first — much more reliable than WPF/OLE
        if (SetTextAndClose(text))
        {
            _log.Debug("Clipboard text set via native Win32 API");
            return;
        }

        // Only now that the clipboard is not locked: WPF blocks the thread for a second or more if it is
        _log.Warning("Native clipboard failed, falling back to WPF");
        try
        {
            var data = new DataObject();
            data.SetData(DataFormats.UnicodeText, text);
            data.SetData(MarkerFormat, operationId.ToString());
            Clipboard.SetDataObject(data, true);
        }
        catch (ExternalException ex)
        {
            throw new InvalidOperationException("Could not put text on the clipboard", ex);
        }
    }

    public string? GetText()
    {
        for (var attempt = 1; !NativeMethods.OpenClipboard(IntPtr.Zero); attempt++)
        {
            if (attempt == 5)
            {
                _log.Warning("Failed to read clipboard text: another application keeps the clipboard locked");
                return null;
            }
            Thread.Sleep(25);
        }

        try
        {
            var hGlobal = NativeMethods.GetClipboardData(NativeMethods.CF_UNICODETEXT);
            if (hGlobal == IntPtr.Zero)
                return null;

            var text = Marshal.PtrToStringUni(NativeMethods.GlobalLock(hGlobal));
            NativeMethods.GlobalUnlock(hGlobal);
            return text;
        }
        finally
        {
            NativeMethods.CloseClipboard();
        }
    }

    public bool HasMarker(Guid operationId)
    {
        try
        {
            var data = Clipboard.GetDataObject();
            if (data?.GetDataPresent(MarkerFormat) == true)
            {
                var marker = data.GetData(MarkerFormat) as string;
                return marker == operationId.ToString();
            }
        }
        catch (Exception ex)
        {
            _log.Warning(ex, "Failed to check clipboard marker");
        }
        return false;
    }

    public void Restore(IClipboardSnapshot snapshot)
    {
        if (snapshot is ClipboardSnapshot cs)
        {
            RetryClipboardOp(() =>
            {
                if (cs.Data == null)
                    Clipboard.Clear();
                else
                    Clipboard.SetDataObject(cs.Data, true);
            }, "Restore");
        }
    }

    /// <summary>
    /// Sets the text of the open clipboard using native Win32 API (bypasses WPF/OLE) and closes it.
    /// More reliable — same approach as Windows clipboard (Win+V).
    /// </summary>
    private static bool SetTextAndClose(string text)
    {
        try
        {
            var chars = text.ToCharArray();
            var byteCount = (nuint)((chars.Length + 1) * sizeof(char));
            var hGlobal = NativeMethods.GlobalAlloc(NativeMethods.GMEM_MOVEABLE, byteCount);
            if (hGlobal == IntPtr.Zero)
                return false;

            var ptr = NativeMethods.GlobalLock(hGlobal);
            if (ptr == IntPtr.Zero)
            {
                NativeMethods.GlobalFree(hGlobal);
                return false;
            }

            Marshal.Copy(chars, 0, ptr, chars.Length);
            // Null-terminate
            Marshal.WriteInt16(ptr + chars.Length * sizeof(char), 0);
            NativeMethods.GlobalUnlock(hGlobal);

            // Not earlier: if there is no memory for the text, the user keeps what was on the clipboard
            NativeMethods.EmptyClipboard();
            var result = NativeMethods.SetClipboardData(NativeMethods.CF_UNICODETEXT, hGlobal);
            if (result == IntPtr.Zero)
            {
                // SetClipboardData failed — we still own hGlobal, must free it
                NativeMethods.GlobalFree(hGlobal);
                return false;
            }
            return true;
        }
        finally
        {
            NativeMethods.CloseClipboard();
        }
    }

    private T RetryClipboardOp<T>(Func<T> op, string opName)
    {
        var delays = new[] { 50, 100, 200, 400, 800, 1500 };
        for (var i = 0; i <= delays.Length; i++)
        {
            try
            {
                return op();
            }
            catch (Exception ex) when (i < delays.Length)
            {
                _log.Debug("Clipboard {Op} attempt {Attempt}/{Total} failed: {Msg}, retrying in {Delay}ms...",
                    opName, i + 1, delays.Length, ex.Message, delays[i]);
                Thread.Sleep(delays[i]);
            }
        }
        throw new InvalidOperationException($"Clipboard {opName} failed after {delays.Length} retries");
    }

    private void RetryClipboardOp(Action op, string opName)
    {
        RetryClipboardOp(() => { op(); return 0; }, opName);
    }

    private sealed class ClipboardSnapshot : IClipboardSnapshot
    {
        public DataObject? Data { get; }
        public bool IsEmpty => Data == null;

        public ClipboardSnapshot(DataObject? data)
        {
            Data = data;
        }

        public void Dispose() { }
    }
}
