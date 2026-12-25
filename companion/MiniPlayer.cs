// The floating player window. Chrome starts this program when the extension
// opens the player (native messaging) and they exchange JSON over stdin/stdout:
//   extension -> window: the player state from player.js, or null
//   window -> extension: { "action": "toggle" | "seek" | ..., "value": number }
// Written for the C# 5 compiler that is part of Windows, see install.ps1.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using System.Windows.Shell;
using System.Windows.Threading;
using Path = System.Windows.Shapes.Path;

static class Program
{
    static readonly Stream Output = Console.OpenStandardOutput();
    static readonly JavaScriptSerializer Json = new JavaScriptSerializer();

    [STAThread]
    static void Main()
    {
        ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
        var window = new PlayerWindow();
        var reader = new Thread(delegate() { ReadMessages(window); });
        reader.IsBackground = true;
        reader.Start();
        new Application().Run(window);
    }

    static void ReadMessages(PlayerWindow window)
    {
        try
        {
            var input = Console.OpenStandardInput();
            while (true)
            {
                int length = BitConverter.ToInt32(ReadExactly(input, 4), 0);
                string text = Encoding.UTF8.GetString(ReadExactly(input, length));
                var message = Json.DeserializeObject(text) as Dictionary<string, object>;
                object state;
                if (message == null || !message.TryGetValue("state", out state)) continue;
                window.Dispatcher.BeginInvoke(new Action(delegate
                {
                    window.SetState(state as Dictionary<string, object>);
                }));
            }
        }
        catch (EndOfStreamException) { } // Chrome or the extension closed
        catch (IOException) { }
        window.Dispatcher.BeginInvoke(new Action(window.Close));
    }

    static byte[] ReadExactly(Stream input, int count)
    {
        var buffer = new byte[count];
        for (int read = 0; read < count; )
        {
            int n = input.Read(buffer, read, count - read);
            if (n == 0) throw new EndOfStreamException();
            read += n;
        }
        return buffer;
    }

    public static void Send(string action, double value)
    {
        var message = new Dictionary<string, object> { { "action", action }, { "value", value } };
        byte[] body = Encoding.UTF8.GetBytes(Json.Serialize(message));
        try
        {
            Output.Write(BitConverter.GetBytes(body.Length), 0, 4);
            Output.Write(body, 0, body.Length);
            Output.Flush();
        }
        catch (IOException) { }
    }
}

/// <summary>A thin slider: a track, a fill, and a knob while hovered.</summary>
class Bar : FrameworkElement
{
    static readonly Brush Track = Ui.Freeze(new SolidColorBrush(Color.FromArgb(70, 255, 255, 255)));
    public event Action<double, bool> Moved; // value 0-1, and whether the drag ended
    public bool Dragging { get; private set; }
    public bool Square; // no rounding, for the line along the window's edge
    double value;

    public Bar()
    {
        Cursor = Cursors.Hand;
        MouseEnter += delegate { InvalidateVisual(); };
        MouseLeave += delegate { InvalidateVisual(); };
    }

    public void Show(double newValue)
    {
        if (Dragging) return;
        value = Math.Max(0, Math.Min(1, newValue));
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        bool active = IsMouseOver || Dragging;
        double w = ActualWidth, h = ActualHeight;
        double thick = active ? 6 : 4;
        double y = Square ? h - thick : (h - thick) / 2;
        double r = Square ? 0 : thick / 2;
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h)); // takes the mouse
        dc.DrawRoundedRectangle(Track, null, new Rect(0, y, w, thick), r, r);
        if (value > 0) dc.DrawRoundedRectangle(Brushes.White, null, new Rect(0, y, w * value, thick), r, r);
        if (active && !Square)
            dc.DrawEllipse(Brushes.White, null, new Point(Math.Max(6, Math.Min(w - 6, w * value)), h / 2), 6, 6);
    }

    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        e.Handled = true;
        Dragging = CaptureMouse();
        Move(e, false);
    }
    protected override void OnMouseMove(MouseEventArgs e)
    {
        if (Dragging) Move(e, false);
    }
    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        if (!Dragging) return;
        e.Handled = true;
        Move(e, true);
        ReleaseMouseCapture();
    }
    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        Dragging = false;
        InvalidateVisual();
    }
    void Move(MouseEventArgs e, bool done)
    {
        value = Math.Max(0, Math.Min(1, e.GetPosition(this).X / Math.Max(1, ActualWidth)));
        InvalidateVisual();
        if (Moved != null) Moved(value, done);
    }
}

/// <summary>A round icon button.</summary>
class IconButton : Border
{
    static readonly Brush Hover = Ui.Freeze(new SolidColorBrush(Color.FromArgb(45, 255, 255, 255)));
    readonly Path icon = new Path
    {
        Stretch = Stretch.None,
        StrokeThickness = 1.9,
        StrokeLineJoin = PenLineJoin.Round,
        StrokeStartLineCap = PenLineCap.Round,
        StrokeEndLineCap = PenLineCap.Round,
    };
    readonly Viewbox box = new Viewbox();
    readonly bool solid;
    public bool Outlined; // a line drawing that is only filled while active
    public event Action Click;

    public IconButton(string data, string tip, bool solid)
    {
        this.solid = solid;
        var canvas = new Canvas { Width = 24, Height = 24 };
        canvas.Children.Add(icon);
        box.Child = canvas;
        Child = box;
        Cursor = Cursors.Hand;
        Background = solid ? Brushes.White : Brushes.Transparent;
        Set(data, tip, false);
        MouseEnter += delegate { if (!solid) Background = Hover; else Opacity = 0.88; };
        MouseLeave += delegate { if (!solid) Background = Brushes.Transparent; else Opacity = 1; };
        MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e) { e.Handled = true; CaptureMouse(); };
        MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
        {
            if (!IsMouseCaptured) return;
            ReleaseMouseCapture();
            e.Handled = true;
            var p = e.GetPosition(this);
            bool inside = p.X >= 0 && p.Y >= 0 && p.X <= ActualWidth && p.Y <= ActualHeight;
            if (inside && Click != null) Click();
        };
    }

    public void Set(string data, string tip, bool active)
    {
        icon.Data = Geometry.Parse(data);
        Brush brush = active ? Ui.Accent : solid ? Ui.Dark : Brushes.White;
        icon.Fill = Outlined && !active ? Brushes.Transparent : brush;
        icon.Stroke = Outlined ? brush : null;
        ToolTip = tip;
    }

    public void Place(double x, double y, double size)
    {
        Ui.Place(this, x, y, size, size);
        CornerRadius = new CornerRadius(size / 2);
        box.Margin = new Thickness(size * 0.2);
    }
}

static class Ui
{
    /// <summary>Not frozen: changing its color repaints everything that uses it.</summary>
    public static readonly SolidColorBrush Accent = new SolidColorBrush(Color.FromRgb(255, 48, 64));
    public static readonly Brush Dark = Freeze(new SolidColorBrush(Color.FromRgb(23, 18, 15)));
    public static readonly Brush Soft = Freeze(new SolidColorBrush(Color.FromArgb(190, 255, 255, 255)));

    public static Brush Freeze(Brush brush) { brush.Freeze(); return brush; }

    public static void Place(FrameworkElement e, double x, double y, double w, double h)
    {
        Canvas.SetLeft(e, x);
        Canvas.SetTop(e, y);
        e.Width = Math.Max(0, w);
        e.Height = Math.Max(0, h);
    }

    public static void Show(UIElement e, bool visible)
    {
        e.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
    }
}

/// <summary>The small settings menu: button color and ambient light.</summary>
class Settings : Popup
{
    static readonly string[] Colors = { "#FF3040", "#FF7A2F", "#FFC93C", "#1ED760", "#3EA6FF", "#A974FF", "#FF6FB5" };
    static readonly string File = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "settings.txt");
    readonly List<Border> swatches = new List<Border>();
    readonly Border track = new Border { Width = 36, Height = 20, CornerRadius = new CornerRadius(10), Cursor = Cursors.Hand };
    readonly Border knob = new Border { Width = 14, Height = 14, CornerRadius = new CornerRadius(7), Background = Brushes.White, Margin = new Thickness(3, 0, 3, 0) };
    string color = Colors[0];
    int ticksAway;
    public bool Ambient = true;
    public event Action Changed;

    public Settings()
    {
        AllowsTransparency = true;
        Placement = PlacementMode.Center;
        PopupAnimation = PopupAnimation.Fade;

        var colors = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, -4, 14) };
        foreach (string item in Colors)
        {
            string picked = item;
            var swatch = new Border
            {
                Width = 24,
                Height = 24,
                CornerRadius = new CornerRadius(12),
                BorderThickness = new Thickness(2),
                Margin = new Thickness(0, 0, 4, 0),
                Cursor = Cursors.Hand,
                Background = Brushes.Transparent,
                Child = new Border
                {
                    CornerRadius = new CornerRadius(8),
                    Margin = new Thickness(2),
                    Background = Ui.Freeze(new SolidColorBrush(Parse(item))),
                },
                Tag = item,
            };
            swatch.MouseLeftButtonUp += delegate { color = picked; Apply(); Save(); };
            swatches.Add(swatch);
            colors.Children.Add(swatch);
        }

        track.Child = knob;
        DockPanel.SetDock(track, Dock.Right);
        var light = new DockPanel { Background = Brushes.Transparent, Cursor = Cursors.Hand };
        light.Children.Add(track);
        light.Children.Add(Text("Ambient light"));
        light.MouseLeftButtonUp += delegate { Ambient = !Ambient; Apply(); Save(); };

        var rows = new StackPanel();
        rows.Children.Add(Text("Color"));
        rows.Children.Add(colors);
        rows.Children.Add(light);
        Child = new Border
        {
            Background = Ui.Freeze(new SolidColorBrush(Color.FromRgb(34, 32, 32))),
            BorderBrush = Ui.Freeze(new SolidColorBrush(Color.FromArgb(40, 255, 255, 255))),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(14, 12, 14, 14),
            Child = rows,
        };
        Load();
        Apply();
    }

    public void Toggle()
    {
        ticksAway = 0;
        IsOpen = !IsOpen;
    }

    /// <summary>Called twice a second: closes the menu 2 s after the mouse left.</summary>
    public void CloseWhenLeft(bool overPlayer)
    {
        ticksAway = overPlayer || Child.IsMouseOver ? 0 : ticksAway + 1;
        if (IsOpen && ticksAway >= 4) IsOpen = false;
    }

    static Color Parse(string value) { return (Color)ColorConverter.ConvertFromString(value); }

    static TextBlock Text(string value)
    {
        return new TextBlock
        {
            Text = value,
            Foreground = Brushes.White,
            FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI"),
            FontSize = 13,
            VerticalAlignment = VerticalAlignment.Center,
        };
    }

    void Apply()
    {
        Ui.Accent.Color = Parse(color);
        foreach (var swatch in swatches)
            swatch.BorderBrush = color.Equals(swatch.Tag) ? Brushes.White : Brushes.Transparent;
        track.Background = Ambient ? (Brush)Ui.Accent : Brushes.Gray;
        knob.HorizontalAlignment = Ambient ? HorizontalAlignment.Right : HorizontalAlignment.Left;
        if (Changed != null) Changed();
    }

    void Load()
    {
        try
        {
            string[] saved = System.IO.File.ReadAllText(File).Split(' ');
            if (Array.IndexOf(Colors, saved[0]) >= 0) color = saved[0];
            Ambient = saved.Length < 2 || saved[1] != "off";
        }
        catch (IOException) { } // nothing changed yet
    }

    void Save()
    {
        try { System.IO.File.WriteAllText(File, color + (Ambient ? " on" : " off")); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}

class PlayerWindow : Window
{
    const string Play = "M8 5v14l11-7z";
    const string Pause = "M6 5h4v14H6zM14 5h4v14h-4z";
    const string Next = "M6 18l8.5-6L6 6zM16 6v12h2V6z";
    const string Previous = "M6 6h2v12H6zM9.5 12l8.5 6V6z";
    const string Shuffle = "M10.6 9.2L5.4 4 4 5.4l5.2 5.2zM14.5 4l2 2L4 18.6 5.4 20 18 7.500l2 2V4zM14.8 13.4l-1.4 1.4 3.1 3.2-2 2H20v-5.500l-2 2z";
    const string Repeat = "M7 7h10v3l4-4-4-4v3H5v6h2zM17 17H7v-3l-4 4 4 4v-3h12v-6h-2z";
    const string RepeatOne = Repeat + "M13 15V9h-1l-2 1v1h1.5v4z";
    const string Thumb = "M7 10v12M15 5.88L14 10h5.83a2 2 0 0 1 1.92 2.56l-2.33 8A2 2 0 0 1 17.5 22H4a2 2 0 0 1 -2 -2v-8a2 2 0 0 1 2 -2h2.76a2 2 0 0 0 1.79 -1.11L12 2a3.13 3.13 0 0 1 3 3.88z";
    const string Sliders = "M3 17v2h6v-2zM3 5v2h10V5zM13 21v-2h8v-2h-8v-2h-2v6zM7 9v2H3v2h4v2h2V9zM21 13v-2H11v2zM15 9h2V7h4V5h-4V3h-2z";
    const string Cross = "M19 6.4L17.6 5 12 10.6 6.400 5 5 6.400 10.600 12 5 17.600 6.400 19 12 13.400 17.600 19 19 17.600 13.400 12z";
    const string Speaker = "M3 9v6h4l5 5V4L7 9zM16.500 12A4.500 4.500 0 0 0 14 8v8a4.500 4.500 0 0 0 2.500-4z";

    readonly Canvas root = new Canvas { ClipToBounds = true, Background = Ui.Dark };
    readonly Image light1 = new Image { Stretch = Stretch.Fill };
    readonly Image light2 = new Image { Stretch = Stretch.Fill, Opacity = 0.5 };
    readonly Rectangle shade = new Rectangle { Fill = Ui.Freeze(new SolidColorBrush(Color.FromArgb(105, 0, 0, 0))) };
    readonly Border cover = new Border();
    readonly TextBlock title = Label(FontWeights.Bold, Brushes.White);
    readonly TextBlock artist = Label(FontWeights.Normal, Ui.Soft);
    readonly TextBlock time = Label(FontWeights.Normal, Ui.Soft);
    readonly TextBlock total = Label(FontWeights.Normal, Ui.Soft);
    readonly Bar seek = new Bar();
    readonly Bar volume = new Bar();
    readonly Path speaker = new Path { Data = Geometry.Parse(Speaker), Fill = Ui.Soft, Stretch = Stretch.Uniform };
    readonly IconButton toggle = new IconButton(Play, "Play", true);
    readonly IconButton previous = new IconButton(Previous, "Previous", false);
    readonly IconButton next = new IconButton(Next, "Next", false);
    readonly IconButton shuffle = new IconButton(Shuffle, "Shuffle queue", false);
    readonly IconButton repeat = new IconButton(Repeat, "Repeat", false);
    readonly IconButton like = new IconButton(Thumb, "Like", false) { Outlined = true };
    readonly IconButton close = new IconButton(Cross, "Close", false);
    readonly IconButton gear = new IconButton(Sliders, "Settings", false);
    readonly Settings settings = new Settings();
    readonly string settingsFile = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "window.txt");

    bool hasSong, paused = true;
    double position, duration, level = 100;
    DateTime positionAt = DateTime.UtcNow;
    string coverUrl = "";

    static TextBlock Label(FontWeight weight, Brush brush)
    {
        return new TextBlock
        {
            FontFamily = new FontFamily("Segoe UI Variable Display, Segoe UI"),
            FontWeight = weight,
            Foreground = brush,
            TextTrimming = TextTrimming.CharacterEllipsis,
            IsHitTestVisible = false,
        };
    }

    public PlayerWindow()
    {
        Title = "YT Music Mini Player";
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.CanResize;
        Topmost = true;
        ShowActivated = false;
        ShowInTaskbar = false;
        MinWidth = 220;
        MinHeight = 64;
        Background = Ui.Dark;
        UseLayoutRounding = true;
        WindowChrome.SetWindowChrome(this, new WindowChrome
        {
            CaptionHeight = 0,
            ResizeBorderThickness = new Thickness(6),
            GlassFrameThickness = new Thickness(0),
            CornerRadius = new CornerRadius(0),
        });
        RestorePlace();

        light2.RenderTransformOrigin = new Point(0.5, 0.5);
        Drift(light1, 1, 11, 17);
        Drift(light2, -1, 13, 19);
        foreach (UIElement e in new UIElement[] { light1, light2, shade, cover, title, artist, time, total,
            speaker, volume, shuffle, previous, toggle, next, repeat, like, seek, gear, close })
            root.Children.Add(e);
        Content = root;

        toggle.Click += delegate { Program.Send("toggle", 0); };
        previous.Click += delegate { Program.Send("previous", 0); };
        next.Click += delegate { Program.Send("next", 0); };
        shuffle.Click += delegate { Program.Send("shuffle", 0); };
        repeat.Click += delegate { Program.Send("repeat", 0); };
        like.Click += delegate { Program.Send("like", 0); };
        close.Click += Close;
        gear.Click += settings.Toggle;
        settings.PlacementTarget = this;
        settings.Changed += Arrange;
        // Also on right-click, for when the player is tiny.
        MouseRightButtonUp += delegate { settings.Toggle(); };
        PreviewMouseLeftButtonDown += delegate { if (!gear.IsMouseOver) settings.IsOpen = false; };
        Closing += delegate { settings.IsOpen = false; };
        seek.Moved += delegate(double v, bool done)
        {
            position = v * duration;
            positionAt = DateTime.UtcNow;
            time.Text = Clock(position);
            if (done) Program.Send("seek", Math.Round(position, 1));
        };
        volume.Moved += delegate(double v, bool done) { SetVolume(v * 100); };
        MouseWheel += delegate(object s, MouseWheelEventArgs e)
        {
            SetVolume(level + (e.Delta > 0 ? 5 : -5));
            volume.Show(level / 100);
        };

        root.MouseLeftButtonDown += delegate { DragMove(); };
        MouseEnter += delegate { Arrange(); };
        MouseLeave += delegate { Arrange(); };
        root.SizeChanged += delegate { Arrange(); };
        StateChanged += delegate { WindowState = WindowState.Normal; };
        Closing += delegate { SavePlace(); };

        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        timer.Tick += delegate { ShowTime(); KeepOnTop(); settings.CloseWhenLeft(IsMouseOver); };
        timer.Start();
        SetState(null);
    }

    void SetVolume(double newLevel)
    {
        level = Math.Max(0, Math.Min(100, newLevel));
        Program.Send("volume", Math.Round(level));
    }

    // ---- Layout -------------------------------------------------------------

    /// <summary>Tall: like Spotify's mini player. Wide: cover on the left with
    /// everything beside it. Small: controls replace the artist on hover.</summary>
    void Arrange()
    {
        double w = root.ActualWidth, h = root.ActualHeight;
        if (w < 1 || h < 1) return;
        bool hover = IsMouseOver;
        Ui.Place(light1, -w * 0.2, -h * 0.2, w * 1.4, h * 1.4);
        Ui.Place(light2, -w * 0.2, -h * 0.2, w * 1.4, h * 1.4);
        Ui.Place(shade, 0, 0, w, h);
        foreach (UIElement e in new UIElement[] { light1, light2, shade }) Ui.Show(e, settings.Ambient);
        Ui.Show(close, hover);
        Ui.Show(gear, hover);

        bool tall = h >= 260 && h >= w * 0.95;
        bool roomy = tall || h >= 150;
        seek.Square = !roomy;
        foreach (UIElement e in new UIElement[] { time, total, shuffle, repeat, like }) Ui.Show(e, roomy);
        artist.TextAlignment = title.TextAlignment = TextAlignment.Left;

        if (tall) ArrangeTall(w, h);
        else if (roomy) ArrangeWide(w, h);
        else ArrangeSmall(w, h, hover);
        seek.InvalidateVisual();
    }

    void ArrangeTall(double w, double h)
    {
        double k = Math.Max(0.85, Math.Min(1.5, w / 320));
        double pad = 16 * k;
        bool showVolume = h >= w * 1.45;
        double below = (24 + 20 + 14 + 18 + 18 + 48 + (showVolume ? 30 : 0)) * k;
        double side = Math.Max(40, Math.Min(w - 2 * pad, h - below - 2 * pad));
        double y = pad + Math.Max(0, (h - below - 2 * pad - side) / 2);
        PlaceCover((w - side) / 2, y, side, 10 * k);
        y = h - pad - below + 12 * k;

        double inner = w - 2 * pad;
        PlaceText(title, pad, y, inner - 40 * k, 17 * k);
        PlaceText(artist, pad, y + 24 * k, inner - 40 * k, 13 * k);
        like.Place(w - pad - 32 * k, y + 5 * k, 32 * k);
        y += 50 * k;
        PlaceSeek(pad, y, inner, k);
        y += 34 * k;
        PlaceButtons(pad, y, inner, k, true);
        Ui.Show(volume, showVolume);
        Ui.Show(speaker, showVolume);
        y += 50 * k;
        Ui.Place(speaker, pad + 4 * k, y + 3 * k, 14 * k, 14 * k);
        Ui.Place(volume, pad + 28 * k, y, inner - 28 * k, 20 * k);
        close.Place(w - 32, 8, 24);
        gear.Place(w - 60, 8, 24);
    }

    void ArrangeWide(double w, double h)
    {
        double pad = 14;
        double side = Math.Min(h - 2 * pad, w * 0.42);
        PlaceCover(pad, (h - side) / 2, side, 10);
        double x = pad + side + 16, inner = w - x - pad;
        double k = Math.Max(0.8, Math.Min(1.4, Math.Min(inner / 230, h / 170)));
        double y = (h - 134 * k) / 2;
        PlaceText(title, x, y, inner - 40 * k, 16 * k);
        PlaceText(artist, x, y + 23 * k, inner - 40 * k, 13 * k);
        like.Place(x + inner - 32 * k, y + 5 * k, 32 * k);
        PlaceSeek(x, y + 48 * k, inner, k);
        PlaceButtons(x, y + 84 * k, inner, k, true);
        Ui.Show(volume, false);
        Ui.Show(speaker, false);
        close.Place(w - 26, 3, 20);
        gear.Place(w - 48, 3, 20);
    }

    void ArrangeSmall(double w, double h, bool hover)
    {
        double side = Math.Min(h, w * 0.4);
        PlaceCover(0, 0, side, 0);
        cover.Height = h;
        double x = side + 14, inner = w - x - 12;
        double k = Math.Max(0.9, Math.Min(1.4, h / 84));
        bool controls = (hover || paused) && inner > 90;
        double top = (h - 54 * k) / 2 - 2;
        PlaceText(title, x, top, inner - (hover ? 40 : 0), 14 * k);
        PlaceText(artist, x, top + 23 * k, inner, 12.5 * k);
        Ui.Show(artist, !controls);
        foreach (UIElement e in new UIElement[] { previous, toggle, next }) Ui.Show(e, controls);
        double size = 30 * k, y = top + 23 * k;
        previous.Place(x - 6, y, size);
        toggle.Place(x - 6 + size + 4, y, size);
        next.Place(x - 6 + 2 * (size + 4), y, size);
        double vx = x + 3 * (size + 4) + 4;
        bool showVolume = controls && w - vx > 60;
        Ui.Show(volume, showVolume);
        Ui.Show(speaker, showVolume);
        Ui.Place(speaker, vx, y + size / 2 - 6, 12, 12);
        Ui.Place(volume, vx + 18, y + size / 2 - 10, Math.Min(90, w - vx - 32), 20);
        Ui.Place(seek, side, h - 12, w - side, 12);
        close.Place(w - 24, 3, 20);
        gear.Place(w - 46, 3, 20);
    }

    void PlaceCover(double x, double y, double side, double radius)
    {
        Ui.Place(cover, x, y, side, side);
        cover.CornerRadius = new CornerRadius(radius);
    }

    static void PlaceText(TextBlock text, double x, double y, double width, double size)
    {
        Ui.Place(text, x, y, width, size * 1.45);
        text.FontSize = size;
        text.Visibility = Visibility.Visible;
    }

    void PlaceSeek(double x, double y, double width, double k)
    {
        Ui.Place(seek, x, y, width, 16 * k);
        PlaceText(time, x, y + 15 * k, 60 * k, 11 * k);
        PlaceText(total, x + width - 60 * k, y + 15 * k, 60 * k, 11 * k);
        total.TextAlignment = TextAlignment.Right;
    }

    void PlaceButtons(double x, double y, double width, double k, bool visible)
    {
        double small = 34 * k, big = 44 * k;
        var all = new[] { shuffle, previous, toggle, next, repeat };
        double gap = Math.Min(18 * k, (width - 4 * small - big) / 4);
        double left = x + (width - 4 * small - big - 4 * gap) / 2;
        foreach (var button in all)
        {
            double size = button == toggle ? big : small;
            button.Place(left, y + (big - size) / 2, size);
            Ui.Show(button, visible);
            left += size + gap;
        }
    }

    // ---- State --------------------------------------------------------------

    static double Number(Dictionary<string, object> state, string key)
    {
        object value;
        return state.TryGetValue(key, out value) && value != null
            ? Convert.ToDouble(value, CultureInfo.InvariantCulture) : 0;
    }
    static string Text(Dictionary<string, object> state, string key)
    {
        object value;
        return state.TryGetValue(key, out value) ? value as string ?? "" : "";
    }

    public void SetState(Dictionary<string, object> state)
    {
        bool wasPaused = paused;
        hasSong = state != null;
        paused = !hasSong || true.Equals(state["paused"]);
        title.Text = hasSong ? Text(state, "title") : "Nothing is playing";
        artist.Text = hasSong ? Text(state, "artist") : "Press play to start";
        toggle.Set(paused ? Play : Pause, paused ? "Play" : "Pause", false);
        if (hasSong)
        {
            duration = Number(state, "duration");
            if (!seek.Dragging)
            {
                position = Number(state, "time");
                positionAt = DateTime.UtcNow;
            }
            if (!volume.Dragging) level = Number(state, "volume");
            volume.Show(level / 100);
            string mode = Text(state, "repeat");
            repeat.Set(mode == "ONE" ? RepeatOne : Repeat, mode == "ONE" ? "Repeat: one" : mode == "ALL" ? "Repeat: all" : "Repeat: off",
                mode == "ONE" || mode == "ALL");
            object shuffled;
            state.TryGetValue("shuffled", out shuffled);
            bool liked = true.Equals(state["liked"]);
            like.Set(Thumb, liked ? "Unlike" : "Like", liked);
            shuffle.Set(Shuffle, "Shuffle queue", true.Equals(shuffled));
        }
        LoadCover(hasSong ? Text(state, "artwork") : "");
        ShowTime();
        if (wasPaused != paused) Arrange();
    }

    static string Clock(double seconds)
    {
        int s = (int)Math.Max(0, seconds);
        return s / 60 + ":" + (s % 60).ToString("00");
    }

    void ShowTime()
    {
        if (seek.Dragging) return;
        double now = position + (paused ? 0 : (DateTime.UtcNow - positionAt).TotalSeconds);
        if (duration > 0) now = Math.Min(now, duration);
        time.Text = hasSong ? Clock(now) : "";
        total.Text = hasSong ? Clock(duration) : "";
        seek.Show(hasSong && duration > 0 ? now / duration : 0);
    }

    // ---- Cover and ambient light --------------------------------------------

    void LoadCover(string url)
    {
        if (url == coverUrl) return;
        coverUrl = url;
        if (!url.StartsWith("https://")) { ShowCover(null); return; }
        ThreadPool.QueueUserWorkItem(delegate
        {
            // Not every Windows can read WebP, and the same covers exist as JPEG.
            string jpeg = url.Contains("/vi_webp/")
                ? url.Replace("/vi_webp/", "/vi/").Replace(".webp", ".jpg") : url;
            BitmapImage image = null;
            try
            {
                using (var client = new WebClient())
                using (var data = new MemoryStream(client.DownloadData(jpeg)))
                {
                    image = new BitmapImage();
                    image.BeginInit();
                    image.CacheOption = BitmapCacheOption.OnLoad;
                    image.StreamSource = data;
                    image.EndInit();
                    image.Freeze();
                }
            }
            catch (WebException) { image = null; }
            catch (NotSupportedException) { image = null; }
            Dispatcher.BeginInvoke(new Action(delegate { if (url == coverUrl) ShowCover(image); }));
        });
    }

    void ShowCover(BitmapSource image)
    {
        if (image == null)
        {
            cover.Background = Ui.Freeze(new SolidColorBrush(Color.FromArgb(20, 255, 255, 255)));
            light1.Source = light2.Source = null;
            return;
        }
        cover.Background = new ImageBrush(image) { Stretch = Stretch.UniformToFill };
        light1.Source = light2.Source = Blur(image);
        cover.BeginAnimation(OpacityProperty, new DoubleAnimation(0.2, 1, TimeSpan.FromMilliseconds(350)));
    }

    /// <summary>Blurs the cover once, so the moving light costs almost nothing.</summary>
    static BitmapSource Blur(BitmapSource image)
    {
        const int size = 160;
        var picture = new Rectangle
        {
            Width = size + 80,
            Height = size + 80,
            Fill = new ImageBrush(image) { Stretch = Stretch.UniformToFill },
            Effect = new BlurEffect { Radius = 44, RenderingBias = RenderingBias.Quality },
        };
        var frame = new Canvas { Width = size, Height = size, ClipToBounds = true };
        Canvas.SetLeft(picture, -40);
        Canvas.SetTop(picture, -40);
        frame.Children.Add(picture);
        frame.Measure(new Size(size, size));
        frame.Arrange(new Rect(0, 0, size, size));
        var bitmap = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(frame);
        return Saturate(bitmap, 1.9);
    }

    static BitmapSource Saturate(BitmapSource image, double amount)
    {
        int stride = image.PixelWidth * 4;
        var pixels = new byte[stride * image.PixelHeight];
        image.CopyPixels(pixels, stride, 0);
        for (int i = 0; i < pixels.Length; i += 4)
        {
            double gray = pixels[i] * 0.11 + pixels[i + 1] * 0.59 + pixels[i + 2] * 0.3;
            for (int c = i; c < i + 3; c++)
                pixels[c] = (byte)Math.Max(0, Math.Min(255, gray + (pixels[c] - gray) * amount));
            pixels[i + 3] = 255;
        }
        var result = BitmapSource.Create(image.PixelWidth, image.PixelHeight, 96, 96,
            PixelFormats.Bgr32, null, pixels, stride);
        result.Freeze();
        return result;
    }

    static void Drift(Image image, int direction, double secondsX, double secondsY)
    {
        var move = new TranslateTransform();
        var group = new TransformGroup();
        group.Children.Add(new ScaleTransform(direction, 1));
        group.Children.Add(move);
        image.RenderTransform = group;
        move.BeginAnimation(TranslateTransform.XProperty, Wave(38, secondsX));
        move.BeginAnimation(TranslateTransform.YProperty, Wave(24, secondsY));
    }

    static DoubleAnimation Wave(double distance, double seconds)
    {
        var wave = new DoubleAnimation(-distance, distance, TimeSpan.FromSeconds(seconds))
        {
            AutoReverse = true,
            RepeatBehavior = RepeatBehavior.Forever,
            EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
        };
        Timeline.SetDesiredFrameRate(wave, 20); // plenty for slow light, easy on games
        return wave;
    }

    // ---- Window -------------------------------------------------------------

    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr window, int index);
    [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr window, int index, int value);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int w, int h, uint flags);
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var handle = new WindowInteropHelper(this).Handle;
        // Clicking the player must not take the keyboard from a game
        // (WS_EX_NOACTIVATE), and it stays out of Alt+Tab (WS_EX_TOOLWINDOW).
        SetWindowLong(handle, -20, GetWindowLong(handle, -20) | 0x08000000 | 0x00000080);
        int round = 2; // rounded corners on Windows 11; ignored on Windows 10
        DwmSetWindowAttribute(handle, 33, ref round, 4);
    }

    void KeepOnTop()
    {
        if (settings.IsOpen) return; // or the player would cover its own menu
        // Some borderless games also mark themselves topmost: go above them again.
        var handle = new WindowInteropHelper(this).Handle;
        if (handle != IntPtr.Zero) SetWindowPos(handle, new IntPtr(-1), 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010);
    }

    void RestorePlace()
    {
        Width = 300;
        Height = 440;
        var area = SystemParameters.WorkArea;
        Left = area.Right - Width - 24;
        Top = area.Bottom - Height - 24;
        try
        {
            string[] saved = File.ReadAllText(settingsFile).Split(' ');
            double x = double.Parse(saved[0], CultureInfo.InvariantCulture);
            double y = double.Parse(saved[1], CultureInfo.InvariantCulture);
            double w = double.Parse(saved[2], CultureInfo.InvariantCulture);
            double h = double.Parse(saved[3], CultureInfo.InvariantCulture);
            var screens = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop,
                SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
            if (w < MinWidth || h < MinHeight || !screens.Contains(new Rect(x, y, w, h))) return;
            Left = x; Top = y; Width = w; Height = h;
        }
        catch (IOException) { }      // first run
        catch (FormatException) { }
        catch (IndexOutOfRangeException) { }
    }

    void SavePlace()
    {
        try
        {
            File.WriteAllText(settingsFile, string.Format(CultureInfo.InvariantCulture,
                "{0} {1} {2} {3}", Left, Top, ActualWidth, ActualHeight));
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}
