using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Windows.Forms;

internal class Selection : Form
{
    enum Mode { Adjust, Pen, Ellipse, Box, Arrow, Mosaic, Text, Eraser }
    [Flags] enum Edge { None=0, Left=1, Right=2, Top=4, Bottom=8 }
    readonly Bitmap desktop;
    readonly Bitmap canvas;
    Bitmap mosaic;
    readonly Bitmap mosaicIcon = CreateMosaicIcon();
    readonly Font symbols = new Font("Segoe MDL2 Assets", 13);
    readonly ToolStrip bar = new ToolStrip();
    readonly List<Mark> history = new List<Mark>();
    int applied;
    ToolStripItem undo, redo;
    Mode mode;
    Color color = Color.Crimson;
    Rectangle region, original;
    Point start;
    bool dragging, editing;
    readonly WindowPicker picker = new WindowPicker();
    bool moved, windowSelection;
    Edge edge;
    Mark draft;
    delegate IntPtr MouseHook(int code, IntPtr message, IntPtr data);
    [DllImport("user32", SetLastError=true)] static extern IntPtr SetWindowsHookEx(int kind, MouseHook callback, IntPtr module, uint thread);
    [DllImport("kernel32")] static extern uint GetCurrentThreadId();
    [DllImport("user32")] static extern bool UnhookWindowsHookEx(IntPtr hook);
    [DllImport("user32")] static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr message, IntPtr data);
    [DllImport("user32")] static extern IntPtr GetLastActivePopup(IntPtr window);
    [DllImport("user32")] static extern bool IsWindowEnabled(IntPtr window);
    [DllImport("user32")] static extern bool PostMessage(IntPtr window, uint message, IntPtr w, IntPtr l);
    readonly MouseHook rightClick;
    IntPtr mouseHook;
    readonly Timer cancelDialogs = new Timer { Interval = 30 };
    bool cancelPending;

    IntPtr OnSessionMouse(int code, IntPtr message, IntPtr data)
    {
        // WH_MOUSE on this UI thread also sees input inside native modal dialog loops.
        if (code == 0)
        {
            int msg = message.ToInt32();
            if (msg == 0x204 || msg == 0xA4 || msg == 0x206 || msg == 0xA6)
                return new IntPtr(1);
            if (msg == 0x205 || msg == 0xA5)
            {
                if (!cancelPending)
                {
                    cancelPending = true;
                    BeginInvoke((MethodInvoker)CancelSession);
                }
                return new IntPtr(1);
            }
        }
        return CallNextHookEx(mouseHook, code, message, data);
    }

    void CancelSession()
    {
        dragging = false;
        Capture = false;
        if (IsWindowEnabled(Handle))
        {
            cancelDialogs.Stop();
            Close();
            return;
        }
        IntPtr popup = GetLastActivePopup(Handle);
        if (popup != Handle && popup != IntPtr.Zero)
            PostMessage(popup, 0x10, IntPtr.Zero, IntPtr.Zero); // WM_CLOSE cancels the innermost dialog.
        cancelDialogs.Start();
    }

    sealed class Mark
    {
        public Mode Tool;
        public Color Ink;
        public Rectangle Clip;
        public string Text;
        public readonly List<Point> Points = new List<Point>();
        Brush StrokeBrush(Bitmap source, Bitmap mosaic)
        {
            if (Tool == Mode.Eraser) return new TextureBrush(source);
            if (Tool == Mode.Mosaic) return new TextureBrush(mosaic);
            return new SolidBrush(Ink);
        }
        public void Draw(Graphics g, Bitmap source, Bitmap mosaic)
        {
            var state = g.Save();
            try
            {
                g.SetClip(Clip, CombineMode.Intersect);
                Point a = Points[0], b = Points[Points.Count-1];
                Rectangle box = Between(a,b);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                using (Brush brush = StrokeBrush(source,mosaic))
                using (var pen = new Pen(brush, Tool == Mode.Mosaic ? 32 : Tool == Mode.Eraser ? 22 : 3))
                {
                    pen.LineJoin = LineJoin.Round;
                    pen.StartCap = pen.EndCap = LineCap.Round;
                    switch (Tool)
                    {
                        case Mode.Mosaic:
                        case Mode.Pen:
                        case Mode.Eraser:
                            float r = pen.Width / 2;
                            g.FillEllipse(brush,a.X-r,a.Y-r,2*r,2*r);
                            if (Points.Count > 1) g.DrawLines(pen, Points.ToArray());
                            break;
                        case Mode.Box: if (box.Width* (long)box.Height > 0) g.DrawRectangle(pen,box); break;
                        case Mode.Ellipse: if (box.Width > 0 && box.Height > 0) g.DrawEllipse(pen,box); break;
                        case Mode.Arrow:
                            pen.EndCap = LineCap.ArrowAnchor;
                            g.DrawLine(pen,a,b);
                            break;
                        case Mode.Text:
                            using (var font = new Font(SystemFonts.MessageBoxFont.FontFamily,20,GraphicsUnit.Pixel))
                                g.DrawString(Text,font,brush,a);
                            break;
                    }
                }
            }
            finally { g.Restore(state); }
        }
    }

    void PrepareMosaic()
    {
        if (mosaic != null) return;
        const int block = 12;
        int cols = (desktop.Width + block - 1) / block;
        int rows = (desktop.Height + block - 1) / block;
        using (var small = new Bitmap(cols,rows))
        {
            for (int y=0; y<rows; y++)
                for (int x=0; x<cols; x++)
                    small.SetPixel(x,y,desktop.GetPixel(x*block,y*block));
            mosaic = new Bitmap(desktop.Width,desktop.Height,PixelFormat.Format24bppRgb);
            using (var g = Graphics.FromImage(mosaic))
            {
                g.InterpolationMode = InterpolationMode.NearestNeighbor;
                g.PixelOffsetMode = PixelOffsetMode.Half;
                g.DrawImage(small,new Rectangle(0,0,cols*block,rows*block),0,0,cols,rows,GraphicsUnit.Pixel);
            }
        }
    }
    static Rectangle Between(Point a, Point b)
    {
        return Rectangle.FromLTRB(Math.Min(a.X,b.X),Math.Min(a.Y,b.Y),Math.Max(a.X,b.X),Math.Max(a.Y,b.Y));
    }
    static int Limit(int n,int min,int max) { return Math.Max(min, Math.Min(max,n)); }

    public Selection(Bitmap image, Rectangle bounds)
    {
        desktop = image;
        canvas = (Bitmap)image.Clone();
        AutoScaleMode = AutoScaleMode.None;
        FormBorderStyle = FormBorderStyle.None;
        StartPosition = FormStartPosition.Manual;
        Bounds = bounds;
        TopMost = DoubleBuffered = true;
        ShowInTaskbar = false;
        Cursor = Cursors.Cross;
        bar.Dock = DockStyle.None;
        bar.GripStyle = ToolStripGripStyle.Hidden;
        bar.Visible = false;
        Controls.Add(bar);
        string[] labels = { "调整","画笔","圆圈","方框","箭头","马赛克","文字","橡皮" };
        foreach (Mode tool in Enum.GetValues(typeof(Mode)))
        {
            Mode choice = tool;
            var button = new ToolStripButton(labels[(int)tool]);
            button.Checked = tool == Mode.Adjust;
            button.Tag = tool;
            button.Click += delegate {
                mode = choice;
                if (mode == Mode.Mosaic) PrepareMosaic();
                foreach (ToolStripItem item in bar.Items)
                    if (item.Tag is Mode) ((ToolStripButton)item).Checked = (Mode)item.Tag == choice;
            };
            bar.Items.Add(button);
        }
        var palette = bar.Items.Add("颜色");
        palette.ForeColor = color;
        palette.Click += delegate {
            using (var picker = new ColorDialog { Color = color })
                if (picker.ShowDialog(this) == DialogResult.OK) palette.ForeColor = color = picker.Color;
        };
        bar.Items.Add(new ToolStripSeparator());
        undo = bar.Items.Add("撤销",null,delegate { History(-1); });
        redo = bar.Items.Add("重做",null,delegate { History(1); });
        undo.Enabled = redo.Enabled = false;
        bar.Items.Add("保存",null,delegate { Finish(true); });
        bar.Items.Add("取消",null,delegate { Close(); }).ForeColor = Color.Firebrick;
        bar.Items.Add("复制",null,delegate { Finish(false); }).ForeColor = Color.ForestGreen;
        // Windows system icon font, in toolbar order (excluding separators).
        string[] glyphs = { "\uE7C2","\uE70F","\uEA3A","\uE739","\uE72A","", "\uE8D2","\uE75C",
                            "\uE91B","\uE7A7","\uE7A6","\uE74E","\uE711","\uE73E" };
        int icon = 0;
        foreach (ToolStripItem item in bar.Items)
        {
            if (item is ToolStripSeparator) continue;
            item.AccessibleName = item.ToolTipText = item.Text;
            item.Font = symbols;
            item.Text = glyphs[icon++];
            item.DisplayStyle = ToolStripItemDisplayStyle.Text;
            item.Padding = new Padding(3);
            if (item.Tag is Mode && (Mode)item.Tag == Mode.Mosaic)
            {
                item.Image = mosaicIcon;
                item.ImageScaling = ToolStripItemImageScaling.None;
                item.DisplayStyle = ToolStripItemDisplayStyle.Image;
            }
        }
        rightClick = OnSessionMouse;
        cancelDialogs.Tick += delegate { CancelSession(); };
        Shown += delegate {
            mouseHook = SetWindowsHookEx(7, rightClick, IntPtr.Zero, GetCurrentThreadId());
            if (mouseHook == IntPtr.Zero) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
            Activate();
            Preview(PointToClient(Cursor.Position));
        };
    }

    void Preview(Point p)
    {
        Rectangle screen = picker.At(PointToScreen(p));
        Rectangle next = screen.IsEmpty ? Rectangle.Empty : Rectangle.Intersect(ClientRectangle, RectangleToClient(screen));
        if (region == next) return;
        region = next;
        Invalidate();
    }

    static Bitmap CreateMosaicIcon()
    {
        // Leave the zero cells transparent so the selected button background shows through.
        byte[,] shades = {
            {  85,   0, 162, 210 },
            { 130,  52,   0,  95 },
            {   0, 180,  72,   0 },
            { 108,   0, 145,  58 }
        };
        var icon = new Bitmap(19, 19);
        using (var graphics = Graphics.FromImage(icon))
            for (int y = 0; y < 4; y++)
                for (int x = 0; x < 4; x++)
                {
                    byte gray = shades[y, x];
                    if (gray == 0) continue;
                    using (var brush = new SolidBrush(Color.FromArgb(gray, gray, gray)))
                        graphics.FillRectangle(brush, x * 5, y * 5, 4, 4);
                }
        return icon;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            if (mouseHook != IntPtr.Zero) { UnhookWindowsHookEx(mouseHook); mouseHook = IntPtr.Zero; }
            cancelDialogs.Dispose();
            canvas.Dispose();
            if (mosaic != null) mosaic.Dispose();
            mosaicIcon.Dispose();
            symbols.Dispose();
        }
        base.Dispose(disposing);
    }
    void PlaceBar()
    {
        var monitor = RectangleToClient(Screen.FromRectangle(RectangleToScreen(region)).Bounds);
        bar.AutoSize = false;
        var ideal = bar.GetPreferredSize(Size.Empty);
        bar.Size = new Size(Math.Min(ideal.Width+8,monitor.Width),ideal.Height);
        int y = region.Bottom+8;
        if (y+bar.Height > monitor.Bottom) y = region.Top-bar.Height-8;
        if (y < monitor.Top) y = monitor.Bottom-bar.Height-8;
        bar.Location = new Point(Limit(region.Left,monitor.Left,monitor.Right-bar.Width), y);
        bar.Visible = true;
    }

    Edge Hit(Point p)
    {
        if (!editing) return Edge.None;
        var around = region;
        around.Inflate(6,6);
        if (!around.Contains(p)) return Edge.None;
        Edge hit = Edge.None;
        if (Math.Abs(p.X-region.Left)<=5) hit |= Edge.Left;
        else if (Math.Abs(p.X-region.Right)<=5) hit |= Edge.Right;
        if (Math.Abs(p.Y-region.Top)<=5) hit |= Edge.Top;
        else if (Math.Abs(p.Y-region.Bottom)<=5) hit |= Edge.Bottom;
        return hit;
    }
    Cursor Pointer(Point p)
    {
        switch (Hit(p))
        {
            case Edge.Left: case Edge.Right: return Cursors.SizeWE;
            case Edge.Top: case Edge.Bottom: return Cursors.SizeNS;
            case Edge.Top|Edge.Left: case Edge.Bottom|Edge.Right: return Cursors.SizeNWSE;
            case Edge.Top|Edge.Right: case Edge.Bottom|Edge.Left: return Cursors.SizeNESW;
        }
        return editing && mode == Mode.Adjust && region.Contains(p) ? Cursors.SizeAll : Cursors.Cross;
    }

    protected override void OnMouseDown(MouseEventArgs e)
    {
        if (e.Button != MouseButtons.Left || dragging) return;
        start = e.Location;
        moved = false;
        if (!editing) Preview(start);
        original = region;
        edge = Hit(start);
        if (editing && edge == Edge.None)
        {
            if (!region.Contains(start)) return;
            if (mode != Mode.Adjust)
            {
                draft = new Mark { Tool=mode, Ink=color, Clip=region };
                draft.Points.Add(start);
                if (mode == Mode.Text)
                {
                    using (var dialog = new Form { Text="添加文字", ClientSize=new Size(320,116),
                        FormBorderStyle=FormBorderStyle.FixedDialog, StartPosition=FormStartPosition.CenterParent,
                        MinimizeBox=false, MaximizeBox=false, ShowInTaskbar=false })
                    using (var input = new TextBox { Multiline=true, Bounds=new Rectangle(8,8,304,64) })
                    using (var ok = new Button { Text="添加", DialogResult=DialogResult.OK, Bounds=new Rectangle(232,80,80,28) })
                    {
                        dialog.Controls.AddRange(new Control[] {input,ok});
                        dialog.AcceptButton = ok;
                        if (dialog.ShowDialog(this)==DialogResult.OK && !String.IsNullOrWhiteSpace(input.Text))
                        {
                            draft.Text=input.Text;
                            Commit();
                        }
                        draft=null;
                    }
                    Invalidate();
                    return;
                }
            }
        }
        dragging = Capture = true;
        bar.Visible = false;
    }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (!dragging)
        {
            if (!editing) Preview(e.Location);
            Cursor=Pointer(e.Location);
            return;
        }
        Size threshold = SystemInformation.DragSize;
        moved |= Math.Abs(e.X-start.X) > threshold.Width/2 || Math.Abs(e.Y-start.Y) > threshold.Height/2;
        if (!moved && draft == null && edge == Edge.None) return;
        int x=Limit(e.X,0,ClientSize.Width), y=Limit(e.Y,0,ClientSize.Height);
        if (draft != null)
        {
            Point p = new Point(Limit(x,region.Left,region.Right-1),Limit(y,region.Top,region.Bottom-1));
            var points=draft.Points;
            if (points[points.Count-1]!=p)
            {
                if (mode!=Mode.Pen && mode!=Mode.Eraser && mode!=Mode.Mosaic && points.Count==2) points[1]=p;
                else points.Add(p);
            }
        }
        else if (!editing) region=Between(start,new Point(x,y));
        else if (edge==Edge.None)
            region.Location=new Point(Limit(original.X+x-start.X,0,ClientSize.Width-original.Width),
                                      Limit(original.Y+y-start.Y,0,ClientSize.Height-original.Height));
        else
        {
            int l=original.Left,r=original.Right,t=original.Top,b=original.Bottom;
            if ((edge & Edge.Left)!=0) l=Limit(original.Left+x-start.X,0,r-1);
            if ((edge & Edge.Right)!=0) r=Limit(original.Right+x-start.X,l+1,ClientSize.Width);
            if ((edge & Edge.Top)!=0) t=Limit(original.Top+y-start.Y,0,b-1);
            if ((edge & Edge.Bottom)!=0) b=Limit(original.Bottom+y-start.Y,t+1,ClientSize.Height);
            region=Rectangle.FromLTRB(l,t,r,b);
        }
        Invalidate();
    }
    protected override void OnMouseUp(MouseEventArgs e)
    {
        if (cancelPending || !dragging || e.Button!=MouseButtons.Left) return;
        OnMouseMove(e);
        dragging=Capture=false;
        if (editing && windowSelection && !moved && edge == Edge.None && mode == Mode.Adjust)
        {
            PlaceBar();
            Finish(false);
            return;
        }
        if (!editing) windowSelection = !moved && !region.IsEmpty;
        if (draft!=null) { Commit(); draft=null; }
        editing=region.Width>0 && region.Height>0;
        if (editing) PlaceBar();
        Invalidate();
    }
    void Commit()
    {
        history.RemoveRange(applied,history.Count-applied);
        history.Add(draft);
        using (var g=Graphics.FromImage(canvas)) draft.Draw(g,desktop,mosaic);
        applied++;
        undo.Enabled=true;
        redo.Enabled=false;
    }
    void History(int step)
    {
        int next=Limit(applied+step,0,history.Count);
        if (next==applied) return;
        applied=next;
        using (var g=Graphics.FromImage(canvas))
        {
            g.DrawImageUnscaled(desktop,0,0);
            for (int i=0;i<applied;i++) history[i].Draw(g,desktop,mosaic);
        }
        undo.Enabled=applied>0;
        redo.Enabled=applied<history.Count;
        Invalidate();
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        var g=e.Graphics;
        g.DrawImageUnscaled(desktop,0,0);
        using (var shade=new SolidBrush(Color.FromArgb(95,Color.Black))) g.FillRectangle(shade,ClientRectangle);
        if (region.Width<1 || region.Height<1) return;
        g.DrawImage(canvas,region,region,GraphicsUnit.Pixel);
        if (dragging && draft!=null) draft.Draw(g,desktop,mosaic);
        g.DrawRectangle(Pens.DeepSkyBlue,region);
        if (!editing) return;
        int[] xs={region.Left,region.Left+region.Width/2,region.Right};
        int[] ys={region.Top,region.Top+region.Height/2,region.Bottom};
        foreach (int x in xs) foreach (int y in ys)
            if (x!=xs[1] || y!=ys[1]) g.FillRectangle(Brushes.White,x-2,y-2,5,5);
    }
    void Finish(bool save)
    {
        if (cancelPending) return;
        try
        {
            using (Bitmap crop=canvas.Clone(region,PixelFormat.Format24bppRgb))
            {
                if (save)
                {
                    using (var dialog=new SaveFileDialog { Filter="PNG 图片 (*.png)|*.png",DefaultExt="png",
                        FileName="截图-"+DateTime.Now.ToString("yyyyMMdd-HHmmss") })
                    {
                        if (dialog.ShowDialog(this)!=DialogResult.OK) return;
                        crop.Save(dialog.FileName,ImageFormat.Png);
                    }
                }
                else Clipboard.SetDataObject(new DataObject(DataFormats.Bitmap,crop),true,10,80);
            }
            Close();
        }
        catch (Exception ex) { MessageBox.Show(this,ex.Message,save ? "保存失败" : "复制失败"); }
    }
    protected override bool ProcessCmdKey(ref Message msg, Keys key)
    {
        if (key==Keys.Escape) { Close(); return true; }
        if (editing && !dragging)
        {
            switch(key)
            {
                case Keys.Control|Keys.Z: History(-1); return true;
                case Keys.Control|Keys.Y: History(1); return true;
                case Keys.Control|Keys.S: Finish(true); return true;
                case Keys.Control|Keys.C: case Keys.Enter: Finish(false); return true;
            }
        }
        return base.ProcessCmdKey(ref msg,key);
    }
}

