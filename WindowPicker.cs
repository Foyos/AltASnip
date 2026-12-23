using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;

// Remember the window order before the screenshot overlay covers the desktop.
internal sealed class WindowPicker
{
    struct Frame { public IntPtr Handle; public Rectangle Bounds; }
    [StructLayout(LayoutKind.Sequential)]
    struct Rect { public int Left, Top, Right, Bottom; }
    delegate bool EnumCallback(IntPtr handle, IntPtr data);
    [DllImport("user32")] static extern bool EnumWindows(EnumCallback callback, IntPtr data);
    [DllImport("user32")] static extern bool IsWindowVisible(IntPtr handle);
    [DllImport("user32")] static extern bool IsIconic(IntPtr handle);
    [DllImport("user32")] static extern bool GetWindowRect(IntPtr handle, out Rect rect);
    [DllImport("user32")] static extern bool ScreenToClient(IntPtr handle, ref Point point);
    [DllImport("user32")] static extern IntPtr ChildWindowFromPointEx(IntPtr parent, Point point, uint flags);
    [DllImport("user32", CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr handle, StringBuilder name, int capacity);
    [DllImport("dwmapi", EntryPoint="DwmGetWindowAttribute")] static extern int GetFrame(IntPtr h, int attr, out Rect rect, int size);
    [DllImport("dwmapi", EntryPoint="DwmGetWindowAttribute")] static extern int GetCloaked(IntPtr h, int attr, out int value, int size);
    readonly List<Frame> windows = new List<Frame>();

    public WindowPicker()
    {
        EnumWindows(delegate(IntPtr h, IntPtr unused) {
            int cloaked;
            Rect r;
            if (!IsWindowVisible(h) || IsIconic(h) ||
                (GetCloaked(h, 14, out cloaked, 4) == 0 && cloaked != 0)) return true;
            if (GetFrame(h, 9, out r, 16) != 0 && !GetWindowRect(h, out r)) return true;
            var name = new StringBuilder(128);
            GetClassName(h, name, name.Capacity);
            bool desktop = name.ToString() == "Progman" || name.ToString() == "WorkerW";
            windows.Add(new Frame { Handle = desktop ? IntPtr.Zero : h,
                Bounds = Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom) });
            return true;
        }, IntPtr.Zero);
    }

    public Rectangle At(Point screenPoint)
    {
        foreach (Frame frame in windows)
        {
            if (!frame.Bounds.Contains(screenPoint)) continue;
            IntPtr parent = frame.Handle;
            if (parent == IntPtr.Zero) break;
            Rectangle bounds = frame.Bounds;
            while (true)
            {
                Point local = screenPoint;
                if (!ScreenToClient(parent, ref local)) break;
                IntPtr child = ChildWindowFromPointEx(parent, local, 1 | 4); // Skip hidden and transparent children.
                Rect r;
                if (child == IntPtr.Zero || child == parent || !GetWindowRect(child,out r)) break;
                Rectangle clipped = Rectangle.Intersect(bounds, Rectangle.FromLTRB(r.Left,r.Top,r.Right,r.Bottom));
                if (!clipped.Contains(screenPoint)) break;
                parent = child;
                bounds = clipped;
            }
            return bounds;
        }
        return Rectangle.Empty;
    }
}
