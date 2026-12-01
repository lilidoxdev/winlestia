// Edge-aware Windows appbar geometry shared by the dock and the screen frame.
using System;
namespace PanneauxGlass;

internal static class DockBarGeometry
{
    const int FrameMargin = 4;

    internal static int FrameInset(int thickness, double scale)
        => scale > 0 ? Math.Max(0, (int)Math.Round((thickness + FrameMargin) * scale)) : 0;

    internal static int BarInset(double logicalSize, double scale)
        => logicalSize > 0 && scale > 0 ? Math.Max(1, (int)Math.Round(logicalSize * scale)) : 0;

    // Dock size is width on left/right edges and height on top/bottom edges.
    internal static int EdgeInset(bool frameOn, int thickness, double logicalSize, double scale)
        => Math.Max(frameOn ? FrameInset(thickness, scale) : 0, BarInset(logicalSize, scale));

    internal static int BottomInset(bool frameOn, int thickness, double logicalBarHeight, double scale)
        => EdgeInset(frameOn, thickness, logicalBarHeight, scale);

    internal static Native.Rect EdgeRect(Native.Rect bounds, uint edge, int inset) => edge switch
    {
        0 => new Native.Rect
        {
            Left = bounds.Left, Top = bounds.Top,
            Right = bounds.Left + Math.Clamp(inset, 0, Math.Max(0, bounds.Right - bounds.Left)), Bottom = bounds.Bottom
        },
        1 => new Native.Rect
        {
            Left = bounds.Left, Top = bounds.Top, Right = bounds.Right,
            Bottom = bounds.Top + Math.Clamp(inset, 0, Math.Max(0, bounds.Bottom - bounds.Top))
        },
        2 => new Native.Rect
        {
            Left = bounds.Right - Math.Clamp(inset, 0, Math.Max(0, bounds.Right - bounds.Left)),
            Top = bounds.Top, Right = bounds.Right, Bottom = bounds.Bottom
        },
        3 => new Native.Rect
        {
            Left = bounds.Left, Top = bounds.Bottom - Math.Clamp(inset, 0, Math.Max(0, bounds.Bottom - bounds.Top)),
            Right = bounds.Right, Bottom = bounds.Bottom
        },
        _ => throw new ArgumentOutOfRangeException(nameof(edge))
    };

    internal static Native.Rect BottomRect(Native.Rect bounds, int inset) => EdgeRect(bounds, 3, inset);

    internal static bool Honoured(uint edge, Native.Rect reserved, Native.Rect work) => edge switch
    {
        0 => work.Left >= reserved.Right,
        1 => work.Top >= reserved.Bottom,
        2 => work.Right <= reserved.Left,
        3 => work.Bottom <= reserved.Top,
        _ => true
    };
}
