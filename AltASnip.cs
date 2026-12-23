using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

class Hotkey : NativeWindow, IDisposable
{
    [DllImport("user32")] static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);
    [DllImport("user32")] static extern bool UnregisterHotKey(IntPtr window, int id);
    [DllImport("user32")] static extern bool SetProcessDpiAwarenessContext(IntPtr value);
    [DllImport("user32")] static extern bool SetProcessDPIAware();
    bool selecting;
    public Hotkey() { CreateHandle(new CreateParams()); }
    public void Dispose() { UnregisterHotKey(Handle, 1); DestroyHandle(); }

    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x0312 && !selecting)
        {
            selecting = true;
            try
            {
                Rectangle bounds = SystemInformation.VirtualScreen;
                using (var image = new Bitmap(bounds.Width, bounds.Height, PixelFormat.Format24bppRgb))
                {
                    using (var g = Graphics.FromImage(image))
                        g.CopyFromScreen(bounds.Location, Point.Empty, bounds.Size);
                    using (var overlay = new Selection(image, bounds)) overlay.ShowDialog();
                }
            }
            catch (Exception ex) { MessageBox.Show(ex.Message, "截图失败"); }
            finally { selecting = false; }
        }
        base.WndProc(ref m);
    }

    [STAThread]
    static void Main()
    {
        try { SetProcessDpiAwarenessContext(new IntPtr(-4)); }
        catch (EntryPointNotFoundException) { SetProcessDPIAware(); }
        Application.EnableVisualStyles();
        using (var key = new Hotkey())
        {
            if (!RegisterHotKey(key.Handle, 1, 0x4001, (uint)Keys.A))
            {
                MessageBox.Show("无法注册 Alt+A。请检查截图工具是否已运行，或更改其他软件占用的快捷键后重试。", "Alt+A 截图");
                return;
            }
            using (var menu = new ContextMenuStrip())
            using (var tray = new NotifyIcon())
            {
                menu.Items.Add("退出", null, delegate { Application.ExitThread(); });
                tray.Icon = SystemIcons.Application;
                tray.Text = "Alt+A 截图";
                tray.ContextMenuStrip = menu;
                tray.Visible = true;
                Application.Run();
            }
        }
    }
}

