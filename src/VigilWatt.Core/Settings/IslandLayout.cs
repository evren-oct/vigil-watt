namespace VigilWatt.Core.Settings;

/// <summary>
/// 功 能： 计算物理工作区内的顶端居中位置和指针停留延迟。
/// 2026/12/29 23:44:09 agent
/// </summary>
public static class IslandLayout
{
    public static (int X, int Y, int Width, int Height) Place(int left, int top, int width, int height,
        double dpi, double contentWidth, double contentHeight)
    {
        int w = Math.Clamp((int)Math.Ceiling(contentWidth * dpi), 1, width);
        int h = Math.Clamp((int)Math.Ceiling(contentHeight * dpi), 1, height);
        return (left + (width - w) / 2, top + Math.Min(height - h, (int)(16 * dpi)), w, h);
    }

    public static int PointerDelay(bool entered, bool hover, bool capsule, bool pinned, bool keyboard) =>
        entered ? hover && capsule ? 330 : 0 : !pinned && !keyboard && !capsule ? 400 : 0;
}
