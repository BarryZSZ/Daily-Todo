using System;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using System.IO;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Input;
using Screen = System.Windows.Forms.Screen;

internal static class DesktopWidget
{
    [DllImport("user32.dll")]
    static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int w, int h, uint flags);
    [DllImport("user32.dll")]
    static extern IntPtr GetShellWindow();
    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string className, string title);
    [DllImport("user32.dll")]
    static extern IntPtr GetWindow(IntPtr hwnd, uint command);
    [DllImport("user32.dll")]
    static extern int GetWindowLong(IntPtr hwnd, int index);
    [DllImport("user32.dll")]
    static extern int SetWindowLong(IntPtr hwnd, int index, int value);

    const uint NoMoveSizeActivate = 0x0013;
    static IntPtr DesktopHost()
    {
        var shell = GetShellWindow();
        if (FindWindowEx(shell, IntPtr.Zero, "SHELLDLL_DefView", null) != IntPtr.Zero) return shell;
        var worker = IntPtr.Zero;
        while ((worker = FindWindowEx(IntPtr.Zero, worker, "WorkerW", null)) != IntPtr.Zero)
            if (FindWindowEx(worker, IntPtr.Zero, "SHELLDLL_DefView", null) != IntPtr.Zero) return worker;
        return shell;
    }

    static void Lower(IntPtr handle)
    {
        var desktop = DesktopHost();
        if (desktop == IntPtr.Zero) return;
        const uint Previous = 3;
        var above = GetWindow(desktop, Previous);
        if (above != handle && above != IntPtr.Zero && (GetWindowLong(above, -20) & 8) == 0)
            SetWindowPos(handle, above, 0, 0, 0, 0, NoMoveSizeActivate);
    }

    static Rect WorkArea(Point? saved)
    {
        Rect area = SystemParameters.WorkArea;
        double scale = Screen.PrimaryScreen.WorkingArea.Width / area.Width;
        if (saved.HasValue) {
            var p = saved.Value;
            var monitor = Screen.FromPoint(new System.Drawing.Point((int)(p.X*scale),(int)(p.Y*scale)));
            var r = monitor.WorkingArea;
            area = new Rect(r.Left/scale, r.Top/scale, r.Width/scale, r.Height/scale);
        }
        return area;
    }

    static void Position(Window view, Point? saved)
    {
        Rect area = WorkArea(saved);
        view.MinWidth = Math.Min(332,area.Width);
        view.MinHeight = Math.Min(412,area.Height);
        view.Width = Math.Min(view.Width, area.Width);
        view.Height = Math.Min(view.Height, area.Height);
        var target = saved ?? new Point(area.Right-view.Width-16,area.Top+16);
        view.Left = Math.Max(area.Left,Math.Min(target.X,area.Right-view.Width));
        view.Top = Math.Max(area.Top,Math.Min(target.Y,area.Bottom-view.Height));
    }

    static Point Pointer(Window view)
    {
        var pixel = view.PointToScreen(Mouse.GetPosition(view));
        return PresentationSource.FromVisual(view).CompositionTarget.TransformFromDevice.Transform(pixel);
    }

    static void AddHandle(Window view, int x, int y, Action<bool> resizing)
    {
        var grip = new Thumb {
            HorizontalAlignment = x < 0 ? HorizontalAlignment.Left : x > 0 ? HorizontalAlignment.Right : HorizontalAlignment.Stretch,
            VerticalAlignment = y < 0 ? VerticalAlignment.Top : y > 0 ? VerticalAlignment.Bottom : VerticalAlignment.Stretch,
            Cursor = x == 0 ? Cursors.SizeNS : y == 0 ? Cursors.SizeWE : x == y ? Cursors.SizeNWSE : Cursors.SizeNESW,
            Template = (ControlTemplate)view.FindResource("ResizeHandle"),
            Focusable = false
        };
        if (x != 0) grip.Width = y == 0 ? 7 : 19;
        if (y != 0) grip.Height = x == 0 ? 7 : 19;
        ((Grid)view.FindName("Frame")).Children.Add(grip);
        Rect start = Rect.Empty, area = Rect.Empty;
        Point origin = new Point();
        grip.DragStarted += delegate {
            resizing(true);
            origin = Pointer(view);
            start = new Rect(view.Left, view.Top, view.ActualWidth, view.ActualHeight);
            area = WorkArea(start.TopLeft);
        };
        grip.DragDelta += delegate {
            Vector delta = Pointer(view) - origin;
            if (x != 0) {
                double limit = x < 0 ? start.Right-area.Left : area.Right-start.Left;
                view.Width = Math.Max(view.MinWidth,Math.Min(limit,start.Width+x*delta.X));
                if (x < 0) view.Left = start.Right-view.Width;
            }
            if (y != 0) {
                double limit = y < 0 ? start.Bottom-area.Top : area.Bottom-start.Top;
                view.Height = Math.Max(view.MinHeight,Math.Min(limit,start.Height+y*delta.Y));
                if (y < 0) view.Top = start.Bottom-view.Height;
            }
        };
        grip.DragCompleted += (s,e) => {
            if (e.Canceled) {
                view.Width=start.Width; view.Height=start.Height;
                view.Left=start.Left; view.Top=start.Top;
            }
            resizing(false);
        };
    }

    public static void Attach(Window view, string folder)
    {
        string file = Path.Combine(folder,"position.txt");
        Point? saved = null;
        view.Width = 398;
        view.Height = 628;
        try {
            if (File.Exists(file)) {
                string value = File.ReadAllText(file);
                Point p;
                if (value.Split(',').Length == 2) p = Point.Parse(value);
                else {
                    Rect bounds = Rect.Parse(value);
                    p = bounds.TopLeft;
                    if (bounds.Width > 0 && bounds.Width < 100000 && bounds.Height > 0 && bounds.Height < 100000) {
                        view.Width = bounds.Width;
                        view.Height = bounds.Height;
                    }
                }
                if (Math.Abs(p.X)<1000000 && Math.Abs(p.Y)<1000000) saved = p;
            }
        } catch (Exception) { /* Invalid coordinates fall back to the primary monitor. */ }
        Position(view,saved);
        bool dragging = false;
        Action<bool> gesture = active => {
            dragging = active;
            if (active) return;
            Position(view,new Point(view.Left,view.Top));
            try {
                string temp = file + ".tmp";
                var bounds = new Rect(view.Left,view.Top,view.Width,view.Height);
                File.WriteAllText(temp,bounds.ToString(System.Globalization.CultureInfo.InvariantCulture));
                if (File.Exists(file)) File.Replace(temp,file,null);
                else File.Move(temp,file);
            } catch (Exception ex) {
                ((TextBlock)view.FindName("Status")).Text = "尺寸和位置未保存。" + ex.Message;
            }
        };
        AddHandle(view,-1,0,gesture); AddHandle(view,1,0,gesture);
        AddHandle(view,0,-1,gesture); AddHandle(view,0,1,gesture);
        foreach (int x in new [] {-1,1})
            foreach (int y in new [] {-1,1}) AddHandle(view,x,y,gesture);
        ((DockPanel)view.FindName("Grip")).MouseLeftButtonDown += (s,e) => {
            if (e.LeftButton != MouseButtonState.Pressed) return;
            gesture(true);
            try { view.DragMove(); }
            finally { gesture(false); }
        };
        System.ComponentModel.PropertyChangedEventHandler refresh = (s,e) => {
            if (!dragging && e.PropertyName == "WorkArea") Position(view,new Point(view.Left,view.Top));
        };
        SystemParameters.StaticPropertyChanged += refresh;
        view.Closed += delegate { SystemParameters.StaticPropertyChanged -= refresh; };
        view.SourceInitialized += delegate {
            IntPtr handle = new WindowInteropHelper(view).Handle;
            const int ExStyle = -20, ToolWindow = 0x80;
            SetWindowLong(handle, ExStyle, GetWindowLong(handle, ExStyle) | ToolWindow);
            view.ContentRendered += delegate { Lower(handle); };
            view.Deactivated += delegate { Lower(handle); };
            // Show Desktop can raise the shell above tool windows. Follow its
            // position without activating the widget or moving other windows.
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
            timer.Tick += delegate {
                if (dragging) return;
                if (view.WindowState == WindowState.Minimized) view.WindowState = WindowState.Normal;
                if (!view.IsActive) Lower(handle);
            };
            view.Closed += delegate { timer.Stop(); };
            timer.Start();
        };
    }
}
