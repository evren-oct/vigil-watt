using System.Runtime.InteropServices;

namespace VigilWatt.App.Services;

/// <summary>
/// 功 能： 在后台读取 Explorer 公开的按钮边界，不把整个任务列表容器当作占用。
/// 2027/01/01 00:41:00 Codex
/// </summary>
internal static class TaskbarButtons
{
    [ComImport, Guid("618736E0-3C3D-11CF-810C-00AA00389B71"), InterfaceType(ComInterfaceType.InterfaceIsIDispatch)]
    private interface IAccessible
    {
        [DispId(-5001)] int ChildCount { get; }
        [DispId(-5006)] object this[[MarshalAs(UnmanagedType.Struct)] object child] { get; }
        [DispId(-5015)] void Location(out int left, out int top, out int width, out int height,
            [MarshalAs(UnmanagedType.Struct)] object child);
    }

    [DllImport("oleacc.dll")]
    private static extern int AccessibleObjectFromWindow(nint hwnd, uint id, ref Guid iid,
        [MarshalAs(UnmanagedType.Interface)] out IAccessible root);

    [DllImport("oleacc.dll")]
    private static extern int AccessibleChildren(IAccessible parent, int start, int count,
        [Out, MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 2, ArraySubType = UnmanagedType.Struct)] object[] children,
        out int returned);

    internal static PixelRect[] Read(nint hwnd, PixelRect bar)
    {
        var result = new List<PixelRect>();
        int remaining = 256;
        try
        {
            var iid = typeof(IAccessible).GUID;
            if (AccessibleObjectFromWindow(hwnd, 0xfffffffc, ref iid, out var root) == 0)
                Visit(root, 0, 0);
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or ArgumentException)
        {
            // Explorer 切换桌面或重建任务栏时，旧的无障碍对象可能立即失效。
        }
        return result.Distinct().ToArray();

        void Visit(IAccessible node, int child, int depth)
        {
            if (remaining-- <= 0 || depth > 12) return;
            // 按钮、切换按钮、列表项、分页项等，仅取任务栏内的可见范围。
            if (node[child] is int role && role is 0x2b or 0x2c or 0x2d or 0x22 or 0x25 or 0x38)
            {
                node.Location(out int x, out int y, out int w, out int h, child);
                if (w > 0 && h > 0 && x < bar.Right && x + w > bar.Left && y < bar.Bottom && y + h > bar.Top &&
                    (TaskbarLayout.IsHorizontal(bar) ? w < bar.Width / 2 : h < bar.Height / 2))
                    result.Add(new PixelRect(x, y, w, h));
                return;
            }
            if (child != 0 || remaining <= 0) return;
            int count = Math.Min(remaining, node.ChildCount);
            if (count <= 0) return;
            var items = new object[count];
            if (AccessibleChildren(node, 0, count, items, out int read) < 0) return;
            for (int i = 0; i < read && remaining > 0; i++)
            {
                if (items[i] is IAccessible next) Visit(next, 0, depth + 1);
                else if (items[i] is int id && id > 0) Visit(node, id, depth + 1);
            }
        }
    }
}
