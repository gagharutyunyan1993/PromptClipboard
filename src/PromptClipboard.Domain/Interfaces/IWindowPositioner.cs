namespace PromptClipboard.Domain.Interfaces;

public struct ScreenPosition
{
    public double X { get; set; }
    public double Y { get; set; }
    public double DpiScale { get; set; }
}

/// <summary>Sizes and results are in device-independent units, as WPF uses them.</summary>
public interface IWindowPositioner
{
    /// <summary>Below the caret of the target window, or below the cursor, inside the monitor's work area.</summary>
    ScreenPosition GetPositionNearCaret(IntPtr targetHwnd, double width, double height);

    /// <summary>Centered on the monitor that has the cursor.</summary>
    ScreenPosition GetCenteredPosition(double width, double height);
}
