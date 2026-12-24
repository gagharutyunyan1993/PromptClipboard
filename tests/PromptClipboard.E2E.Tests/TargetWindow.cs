namespace PromptClipboard.E2E.Tests;

using WinForms = System.Windows.Forms;

/// <summary>A window with a text box in its own thread: the "other application" that prompts are pasted into.</summary>
public sealed class TargetWindow : IDisposable
{
    private readonly Thread _thread;
    private WinForms.Form _form = null!;
    private WinForms.TextBox _box = null!;
    private WinForms.IDataObject? _clipboard;

    public TargetWindow()
    {
        using var ready = new ManualResetEventSlim();
        _thread = new Thread(() =>
        {
            _clipboard = CopyClipboard();
            _box = new WinForms.TextBox { Multiline = true, Dock = WinForms.DockStyle.Fill };
            _form = new WinForms.Form { Text = "Prompt Clipboard E2E target", Width = 500, Height = 300, TopMost = true };
            _form.Controls.Add(_box);
            _form.Shown += (_, _) => ready.Set();
            WinForms.Application.Run(_form);

            // The tests must not cost the user what was on the clipboard
            if (_clipboard != null)
                WinForms.Clipboard.SetDataObject(_clipboard, copy: true, retryTimes: 10, retryDelay: 50);
        });
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
        ready.Wait(TimeSpan.FromSeconds(10));
    }

    public string Text => _form.Invoke(() => _box.Text);

    public void Activate()
    {
        _form.Invoke(() =>
        {
            _box.Clear();
            _form.Activate();
            _box.Focus();
        });
        // A click gives the foreground also when Windows refuses Activate
        var center = _form.Invoke(() => _box.PointToScreen(new System.Drawing.Point(_box.Width / 2, _box.Height / 2)));
        FlaUI.Core.Input.Mouse.Click(center);
        Thread.Sleep(200);
    }

    public void Dispose()
    {
        _form.Invoke(_form.Close);
        _thread.Join(TimeSpan.FromSeconds(5));
    }

    private static WinForms.IDataObject? CopyClipboard()
    {
        if (WinForms.Clipboard.GetDataObject() is not { } source) return null;

        var copy = new WinForms.DataObject();
        foreach (var format in source.GetFormats(autoConvert: false))
        {
            try
            {
                if (source.GetData(format, autoConvert: false) is { } data)
                    copy.SetData(format, false, data);
            }
            catch (System.Runtime.InteropServices.ExternalException) { /* not every format can be read */ }
        }
        return copy;
    }
}
