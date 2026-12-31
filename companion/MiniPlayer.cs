// The floating player window. Chrome starts this program when the extension
// opens the player (native messaging) and they exchange JSON over stdin/stdout:
//   extension -> window: the player state from player.js, or null
//   window -> extension: { "action": "toggle" | "seek" | ..., "value": number },
//                        and once { "action": "ready" } when it is on the screen
// Written for the C# 5 compiler that is part of Windows, see install.ps1.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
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
    public double Edge; // 0: a rounded slider, 1: a plain line along the bottom edge
    double value;

    // What is drawn follows these, so they can be animated.
    static readonly DependencyProperty FillProperty = DependencyProperty.Register("Fill", typeof(double), typeof(Bar),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));
    static readonly DependencyProperty GrowProperty = DependencyProperty.Register("Grow", typeof(double), typeof(Bar),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    public Bar()
    {
        Cursor = Cursors.Hand;
        MouseEnter += delegate { Grow(); };
        MouseLeave += delegate { Grow(); };
    }

    void Grow() { Ui.Animate(this, GrowProperty, null, IsMouseOver || Dragging ? 1 : 0, 130); }

    public void Show(double newValue)
    {
        if (Dragging) return;
        newValue = Math.Max(0, Math.Min(1, newValue));
        if (newValue == value) return;
        // Glide over jumps, such as a new song; normal progress is tiny steps.
        Ui.Animate(this, FillProperty, null, newValue, Math.Abs(newValue - value) > 0.02 ? 280 : 0);
        value = newValue;
    }

    protected override void OnRender(DrawingContext dc)
    {
        double grow = (double)GetValue(GrowProperty), fill = (double)GetValue(FillProperty);
        double w = ActualWidth, h = ActualHeight;
        double thick = 4 + 2 * grow;
        double y = (h - thick) / 2 * (1 + Edge);
        double r = thick / 2 * (1 - Edge);
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(0, 0, w, h)); // takes the mouse
        dc.DrawRoundedRectangle(Track, null, new Rect(0, y, w, thick), r, r);
        if (fill > 0) dc.DrawRoundedRectangle(Brushes.White, null, new Rect(0, y, w * fill, thick), r, r);
        if (grow > 0 && Edge < 0.5)
            dc.DrawEllipse(Brushes.White, null, new Point(Math.Max(6, Math.Min(w - 6, w * fill)), h / 2), 6 * grow, 6 * grow);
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
        Grow();
    }
    void Move(MouseEventArgs e, bool done)
    {
        value = Math.Max(0, Math.Min(1, e.GetPosition(this).X / Math.Max(1, ActualWidth)));
        Ui.Animate(this, FillProperty, null, value, 0);
        if (Moved != null) Moved(value, done);
    }
}

/// <summary>A round icon button. Its icon is one shape, or several with a | between
/// them; a shape that starts with "x,y:" is an arrow that points that way, and one
/// of "loop:n" is an arrow on a square track, see Loop.</summary>
class IconButton : Border
{
    readonly SolidColorBrush hover = new SolidColorBrush(Colors.White) { Opacity = 0 };
    readonly ScaleTransform press = new ScaleTransform(), pop = new ScaleTransform();
    string shownData;
    bool shownActive;
    DateTime shotAt;
    readonly List<Path> shapes = new List<Path>();
    readonly Canvas canvas = new Canvas { Width = 24, Height = 24 };
    readonly Viewbox box = new Viewbox();
    readonly bool solid;
    readonly bool outlined; // a line drawing that is only filled while active
    public event Action Click;

    public IconButton(string data, string tip, bool solid, bool outlined = false)
    {
        this.solid = solid;
        this.outlined = outlined;
        box.Child = canvas;
        Child = box;
        Cursor = Cursors.Hand;
        Background = solid ? Brushes.White : hover;
        RenderTransformOrigin = box.RenderTransformOrigin = new Point(0.5, 0.5);
        RenderTransform = press;
        box.RenderTransform = pop;
        Set(data, tip, false);
        MouseEnter += delegate { Rest(); };
        MouseLeave += delegate { Rest(); };
        LostMouseCapture += delegate { Rest(); };
        MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
        {
            e.Handled = true;
            CaptureMouse();
            Ui.Scale(press, null, 0.86, 80, null);
        };
        MouseLeftButtonUp += delegate(object s, MouseButtonEventArgs e)
        {
            if (!IsMouseCaptured) return;
            ReleaseMouseCapture();
            e.Handled = true;
            var p = e.GetPosition(this);
            bool inside = p.X >= 0 && p.Y >= 0 && p.X <= ActualWidth && p.Y <= ActualHeight;
            if (!inside) return;
            Move();
            if (Click != null) Click();
        };
    }

    /// <summary>Back to normal after a press; the round play button grows on hover.</summary>
    void Rest()
    {
        Ui.Scale(press, null, solid && IsMouseOver ? 1.07 : 1, 240, Ui.Spring);
        Ui.Animate(hover, Brush.OpacityProperty, null, IsMouseOver ? 0.18 : 0, 140);
    }

    public void Set(string data, string tip, bool active)
    {
        if (data == shownData && active == shownActive) return;
        bool first = shownData == null;
        if (data != shownData) Draw(data.Split('|'), !first);
        shownData = data;
        shownActive = active;
        Brush brush = active ? Ui.Accent : solid ? Ui.Dark : Brushes.White;
        foreach (var shape in shapes)
        {
            shape.Fill = outlined && !active ? Brushes.Transparent : brush;
            shape.Stroke = outlined ? brush : null;
        }
        ToolTip = tip;
        if (first) return;
        // Arrows shoot, unless they just did for the click that caused this. Other
        // icons pop when they change, most of all when a song is liked.
        if (shapes[0].Tag == null) Ui.Scale(pop, outlined && active ? 0.4 : 0.7, 1, outlined && active ? 420 : 260, Ui.Spring);
        else if ((DateTime.UtcNow - shotAt).TotalSeconds > 2) Move();
    }

    /// <summary>Shows these shapes. Those already there stay, as they may be moving.</summary>
    void Draw(string[] parts, bool animate)
    {
        for (int i = 0; i < parts.Length; i++)
        {
            string[] part = parts[i].Split(':');
            bool loop = part[0] == "loop";
            if (loop && i < shapes.Count) continue;
            double start = loop ? double.Parse(part[1], CultureInfo.InvariantCulture) : 0;
            var data = loop ? Loop(start) : Geometry.Parse(part[part.Length - 1]);
            if (i < shapes.Count) { shapes[i].Data = data; continue; }
            var shape = new Path
            {
                Data = data,
                StrokeThickness = 1.9,
                StrokeLineJoin = PenLineJoin.Round,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
            };
            if (loop) shape.Tag = start;
            else if (part.Length > 1)
            {
                shape.Tag = Vector.Parse(part[0]);
                shape.RenderTransform = new TranslateTransform();
            }
            else if (animate) // such as the 1 of repeat one, between its arrows
            {
                var scale = new ScaleTransform(1, 1, 12, 12);
                shape.RenderTransform = scale;
                Ui.Scale(scale, 0, 1, 360, Ui.Spring);
            }
            shapes.Add(shape);
            canvas.Children.Add(shape);
        }
        while (shapes.Count > parts.Length)
        {
            canvas.Children.Remove(shapes[shapes.Count - 1]);
            shapes.RemoveAt(shapes.Count - 1);
        }
    }

    /// <summary>Straight arrows draw back, fly off the way they point, and return
    /// from behind, one just after the other. Those on a track do a lap.</summary>
    void Move()
    {
        shotAt = DateTime.UtcNow;
        if (!SystemParameters.ClientAreaAnimation) return;
        int delay = 0;
        foreach (var shape in shapes)
        {
            if (shape.Tag is double) Lap(shape);
            if (!(shape.Tag is Vector)) continue;
            var way = (Vector)shape.Tag;
            shape.RenderTransform.BeginAnimation(TranslateTransform.XProperty, Flight(way.X, delay));
            shape.RenderTransform.BeginAnimation(TranslateTransform.YProperty, Flight(way.Y, delay));
            var fade = new DoubleAnimationUsingKeyFrames { BeginTime = TimeSpan.FromMilliseconds(delay) };
            Key(fade, 1, 130, null);
            Key(fade, 0, 220, null);
            Key(fade, 0, 240, null);
            Key(fade, 1, 380, null);
            shape.BeginAnimation(OpacityProperty, fade);
            delay += 70;
        }
    }

    // The track of the repeat arrows: clockwise from the bottom left corner.
    const double Side = 12, Track = 4 * Side;

    static Point OnTrack(double at)
    {
        at = (at % Track + Track) % Track;
        double along = at % Side;
        switch ((int)(at / Side))
        {
            case 0: return new Point(6, 18 - along);
            case 1: return new Point(6 + along, 6);
            case 2: return new Point(18, 6 + along);
            default: return new Point(18 - along, 18);
        }
    }

    /// <summary>An arrow whose tail is this far along the track. Its line bends
    /// around the corners, and its head turns while it passes one.</summary>
    static Geometry Loop(double tail)
    {
        double neck = tail + 16;
        var line = new PathFigure { StartPoint = OnTrack(tail) };
        for (double corner = (Math.Floor(tail / Side) + 1) * Side; corner < neck; corner += Side)
            line.Segments.Add(new LineSegment(OnTrack(corner), true));
        line.Segments.Add(new LineSegment(OnTrack(neck), true));
        var body = new PathGeometry(new[] { line }).GetWidenedPathGeometry(new Pen(Brushes.White, 2));

        Point at = OnTrack(neck);
        Vector ahead = OnTrack(neck + 0.9) - OnTrack(neck - 3);
        ahead.Normalize();
        var across = new Vector(-ahead.Y, ahead.X);
        // Smaller away from its resting places, to stay clear of the 1 in the middle.
        double away = Math.Sin(Math.PI * (neck - 23) / 24), size = 4 - 1.2 * away * away;
        var head = new PathFigure(at + across * size, new[]
        {
            new LineSegment(at + ahead * size, false),
            new LineSegment(at - across * size, false),
        }, true);
        return Geometry.Combine(body, new PathGeometry(new[] { head }), GeometryCombineMode.Union, null);
    }

    /// <summary>How far an arrow has gone from its place on the track.</summary>
    static readonly DependencyProperty TravelProperty = DependencyProperty.RegisterAttached("Travel", typeof(double),
        typeof(IconButton), new PropertyMetadata(0.0, delegate(DependencyObject d, DependencyPropertyChangedEventArgs e)
        {
            var arrow = (Path)d;
            arrow.Data = Loop((double)arrow.Tag + (double)e.NewValue);
        }));

    static void Lap(Path arrow)
    {
        double travel = (double)arrow.GetValue(TravelProperty) % Track;
        bool still = travel <= 0;
        var lap = new DoubleAnimationUsingKeyFrames();
        lap.KeyFrames.Add(new DiscreteDoubleKeyFrame(travel, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        if (still) Key(lap, -2.5, 110, Ui.Smooth);
        // Pressed again on the way: on to the end of one more lap.
        Key(lap, still ? Track : 2 * Track, still ? 900 : 1000, new SineEase { EasingMode = EasingMode.EaseInOut });
        arrow.BeginAnimation(TravelProperty, lap);
    }

    static DoubleAnimationUsingKeyFrames Flight(double way, int delay)
    {
        var flight = new DoubleAnimationUsingKeyFrames { BeginTime = TimeSpan.FromMilliseconds(delay) };
        Key(flight, way * -2.5, 80, Ui.Smooth);
        Key(flight, way * 15, 220, new CubicEase { EasingMode = EasingMode.EaseIn });
        flight.KeyFrames.Add(new DiscreteDoubleKeyFrame(way * -13, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(230))));
        Key(flight, 0, 560, Ui.Spring);
        return flight;
    }

    static void Key(DoubleAnimationUsingKeyFrames animation, double value, int ms, IEasingFunction ease)
    {
        animation.KeyFrames.Add(new EasingDoubleKeyFrame(value, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(ms)), ease));
    }

    public void Place(double x, double y, double size)
    {
        Ui.Place(this, x, y, size, size);
        CornerRadius = new CornerRadius(Width / 2);
        box.Margin = new Thickness(Width * 0.2);
    }
}

static class Ui
{
    /// <summary>Not frozen: changing its color repaints everything that uses it.</summary>
    public static readonly SolidColorBrush Accent = new SolidColorBrush(Color.FromRgb(255, 48, 64));
    public static readonly Brush Dark = Freeze(new SolidColorBrush(Color.FromRgb(23, 18, 15)));
    public static readonly Brush Soft = Freeze(new SolidColorBrush(Color.FromArgb(190, 255, 255, 255)));

    public static Brush Freeze(Brush brush) { brush.Freeze(); return brush; }

    // When the layout changes, elements glide from where they were: until Morph
    // reaches 1, Place puts them between their old place and the new one.
    public static double Morph = 1;
    static readonly Dictionary<FrameworkElement, Rect> OldPlaces = new Dictionary<FrameworkElement, Rect>();

    /// <summary>Remembers where the visible elements are now. Hidden ones just
    /// fade in at their new place.</summary>
    public static void StartMorph(IEnumerable<FrameworkElement> elements)
    {
        OldPlaces.Clear();
        foreach (var e in elements)
            if (IsShown(e) && !double.IsNaN(Canvas.GetLeft(e)))
                OldPlaces[e] = new Rect(Canvas.GetLeft(e), Canvas.GetTop(e), e.Width, e.Height);
        Morph = 0;
    }

    public static double Blend(double from, double to) { return from + (to - from) * Morph; }

    public static void Place(FrameworkElement e, double x, double y, double w, double h)
    {
        Rect old;
        if (Morph < 1 && OldPlaces.TryGetValue(e, out old))
        {
            x = Blend(old.X, x);
            y = Blend(old.Y, y);
            w = Blend(old.Width, w);
            h = Blend(old.Height, h);
        }
        Canvas.SetLeft(e, x);
        Canvas.SetTop(e, y);
        e.Width = Math.Max(0, w);
        e.Height = Math.Max(0, h);
    }

    public static readonly IEasingFunction Smooth = new CubicEase { EasingMode = EasingMode.EaseOut };
    public static readonly IEasingFunction Spring = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.6 };
    static readonly DependencyProperty ShownProperty =
        DependencyProperty.RegisterAttached("Shown", typeof(bool), typeof(Ui), new PropertyMetadata(true));

    public static bool IsShown(UIElement e) { return (bool)e.GetValue(ShownProperty); }

    /// <summary>Fades an element in or out.</summary>
    public static void Show(UIElement e, bool visible, int ms = 140)
    {
        if (IsShown(e) == visible) return;
        e.SetValue(ShownProperty, visible);
        if (visible) e.Visibility = Visibility.Visible;
        Animate(e, UIElement.OpacityProperty, null, visible ? 1 : 0, ms, null,
            delegate { if (!IsShown(e)) e.Visibility = Visibility.Collapsed; });
    }

    /// <summary>Moves a value to its new place; from null means from where it is now.
    /// Jumps there if animations are turned off in Windows.</summary>
    public static void Animate(IAnimatable target, DependencyProperty property, double? from, double to, int ms,
        IEasingFunction ease = null, Action done = null)
    {
        if (!SystemParameters.ClientAreaAnimation) ms = 0;
        var animation = new DoubleAnimation(to, TimeSpan.FromMilliseconds(ms)) { From = from, EasingFunction = ease ?? Smooth };
        if (done != null) animation.Completed += delegate { done(); };
        target.BeginAnimation(property, animation);
    }

    public static void Scale(ScaleTransform target, double? from, double to, int ms, IEasingFunction ease)
    {
        Animate(target, ScaleTransform.ScaleXProperty, from, to, ms, ease);
        Animate(target, ScaleTransform.ScaleYProperty, from, to, ms, ease);
    }
}

/// <summary>The ambient light of one song: its blurred cover, twice, drifting slowly.</summary>
class Glow : Canvas
{
    const double DriftX = 38, DriftY = 24;
    readonly Image light1 = new Image { Stretch = Stretch.Fill };
    readonly Image light2 = new Image { Stretch = Stretch.Fill, Opacity = 0.5 };

    public Glow()
    {
        Opacity = 0;
        light2.RenderTransformOrigin = new Point(0.5, 0.5);
        Drift(light1, 1, 11, 17);
        Drift(light2, -1, 13, 19);
        Children.Add(light1);
        Children.Add(light2);
    }

    public ImageSource Source { set { light1.Source = light2.Source = value; } }

    public void Resize(double w, double h)
    {
        // Past the edges by more than it drifts, or a dark strip would show.
        double x = Math.Max(w * 0.2, DriftX + 6), y = Math.Max(h * 0.2, DriftY + 6);
        foreach (var light in new[] { light1, light2 }) Ui.Place(light, -x, -y, w + 2 * x, h + 2 * y);
    }

    static void Drift(Image image, int direction, double secondsX, double secondsY)
    {
        var move = new TranslateTransform();
        var group = new TransformGroup();
        group.Children.Add(new ScaleTransform(direction, 1));
        group.Children.Add(move);
        image.RenderTransform = group;
        move.BeginAnimation(TranslateTransform.XProperty, Wave(DriftX, secondsX));
        move.BeginAnimation(TranslateTransform.YProperty, Wave(DriftY, secondsY));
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
}

/// <summary>The small settings menu: button color and ambient light.</summary>
class Settings : Popup
{
    static readonly string[] Colors = { "#FF3040", "#FF7A2F", "#FFC93C", "#1ED760", "#3EA6FF", "#A974FF", "#FF6FB5" };
    static readonly string File = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "settings.txt");
    readonly List<Border> swatches = new List<Border>();
    readonly Border track = new Border { Width = 36, Height = 20, CornerRadius = new CornerRadius(10), Cursor = Cursors.Hand };
    readonly TranslateTransform slide = new TranslateTransform();
    readonly Border knob = new Border { Width = 14, Height = 14, CornerRadius = new CornerRadius(7), Background = Brushes.White, Margin = new Thickness(3, 0, 3, 0), HorizontalAlignment = HorizontalAlignment.Left };
    string color = Colors[0];
    int ticksAway;
    public bool Ambient = true, Lyrics;
    public double ButtonBottom; // of the settings button, from the player's top
    public event Action Changed;

    public Settings()
    {
        AllowsTransparency = true;
        Placement = PlacementMode.Custom;
        CustomPopupPlacementCallback = Around;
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
        knob.RenderTransform = slide;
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

    /// <summary>Under its button in a big player; next to a small one, so it stays visible.
    /// Windows gets the places in order and uses the first that fits the screen.</summary>
    CustomPopupPlacement[] Around(Size menu, Size player, Point offset)
    {
        double x, y = (player.Height - menu.Height) / 2, gap = 8;
        if (player.Height >= menu.Height * 2.3)
        {
            double scale = player.Height / PlacementTarget.RenderSize.Height;
            x = player.Width - menu.Width - 8 * scale;
            return new[] { new CustomPopupPlacement(new Point(x, (ButtonBottom + 6) * scale), PopupPrimaryAxis.None) };
        }
        x = player.Width - menu.Width;
        return new[]
        {
            new CustomPopupPlacement(new Point(x, -menu.Height - gap), PopupPrimaryAxis.Horizontal),
            new CustomPopupPlacement(new Point(0, -menu.Height - gap), PopupPrimaryAxis.Horizontal),
            new CustomPopupPlacement(new Point(x, player.Height + gap), PopupPrimaryAxis.Horizontal),
            new CustomPopupPlacement(new Point(0, player.Height + gap), PopupPrimaryAxis.Horizontal),
            new CustomPopupPlacement(new Point(-menu.Width - gap, y), PopupPrimaryAxis.Vertical),
            new CustomPopupPlacement(new Point(player.Width + gap, y), PopupPrimaryAxis.Vertical),
        };
    }

    public void Toggle()    {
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
        Ui.Accent.BeginAnimation(SolidColorBrush.ColorProperty,
            new ColorAnimation(Parse(color), TimeSpan.FromMilliseconds(250)));
        foreach (var swatch in swatches)
            swatch.BorderBrush = color.Equals(swatch.Tag) ? Brushes.White : Brushes.Transparent;
        track.Background = Ambient ? (Brush)Ui.Accent : Brushes.Gray;
        Ui.Animate(slide, TranslateTransform.XProperty, null, Ambient ? 16 : 0, 180);
        if (Changed != null) Changed();
    }

    public void ToggleLyrics()
    {
        Lyrics = !Lyrics;
        Save();
        if (Changed != null) Changed();
    }

    void Load()
    {
        try
        {
            string[] saved = System.IO.File.ReadAllText(File).Split(' ');
            if (Array.IndexOf(Colors, saved[0]) >= 0) color = saved[0];
            Ambient = saved.Length < 2 || saved[1] != "off";
            Lyrics = saved.Length > 2 && saved[2] == "lyrics";
        }
        catch (IOException) { } // nothing changed yet
    }

    void Save()
    {
        try { System.IO.File.WriteAllText(File, color + (Ambient ? " on" : " off") + (Lyrics ? " lyrics" : "")); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }
}

class LyricLine
{
    public double Time; // in seconds, or -1 when the lyrics are not timed
    public string Text;
}

/// <summary>Looks up lyrics at lrclib.net, a free database that anyone can add to.</summary>
static class LyricsFinder
{
    static readonly Regex Stamp = new Regex(@"\[(\d+):(\d+(?:\.\d+)?)\]");
    static readonly Regex Extras = new Regex(@"\s*[\(\[][^\)\]]*\b(official|video|audio|lyrics?|visuali[sz]er|mv|hd|4k|remaster(ed)?)\b[^\)\]]*[\)\]]", RegexOptions.IgnoreCase);

    /// <summary>Returns null if there are none. Throws WebException without a connection.</summary>
    public static List<LyricLine> Find(string title, string artist, double duration)
    {
        title = Extras.Replace(title, "").Trim();
        artist = artist.Split('\u2022')[0].Trim();
        var lines = Search(title, artist, duration);
        string first = Regex.Split(artist, @"\s*(?:,|&|\bfeat\.?|\bft\.?|\band\b)\s*", RegexOptions.IgnoreCase)[0];
        if (lines == null && first != "" && first != artist) lines = Search(title, first, duration);
        return lines;
    }

    static List<LyricLine> Search(string title, string artist, double duration)
    {
        var request = (HttpWebRequest)WebRequest.Create("https://lrclib.net/api/search?track_name="
            + Uri.EscapeDataString(title) + "&artist_name=" + Uri.EscapeDataString(artist));
        request.UserAgent = "MiniPlayer";
        request.Timeout = request.ReadWriteTimeout = 12000;
        object[] found;
        using (var response = request.GetResponse())
        using (var reader = new StreamReader(response.GetResponseStream(), Encoding.UTF8))
            found = new JavaScriptSerializer { MaxJsonLength = 20000000 }.DeserializeObject(reader.ReadToEnd()) as object[];
        if (found == null) return null;

        // Times only fit a recording of the same length; other versions of the song
        // are still good for their words.
        string timed = null, plain = null;
        double bestTimed = 4, bestPlain = double.MaxValue;
        foreach (var item in found)
        {
            var song = item as Dictionary<string, object>;
            if (song == null) continue;
            object value;
            double length = song.TryGetValue("duration", out value) && value != null
                ? Convert.ToDouble(value, CultureInfo.InvariantCulture) : 0;
            double off = Math.Abs(length - duration);
            string words = song.TryGetValue("syncedLyrics", out value) ? value as string : null;
            if (!string.IsNullOrEmpty(words) && off < bestTimed) { timed = words; bestTimed = off; }
            words = song.TryGetValue("plainLyrics", out value) ? value as string : null;
            if (!string.IsNullOrEmpty(words) && off < bestPlain) { plain = words; bestPlain = off; }
        }
        return timed != null ? Timed(timed) : plain != null ? Plain(plain) : null;
    }

    /// <summary>Each line is "[minutes:seconds] words", with several times if it repeats.</summary>
    public static List<LyricLine> Timed(string text)
    {
        var lines = new List<LyricLine>();
        foreach (string line in text.Split('\n'))
        {
            var stamps = Stamp.Matches(line);
            if (stamps.Count == 0) continue;
            string words = Regex.Replace(Stamp.Replace(line, ""), @"<\d+:\d+(\.\d+)?>", "").Trim();
            foreach (Match stamp in stamps)
                lines.Add(new LyricLine
                {
                    Time = int.Parse(stamp.Groups[1].Value) * 60 + double.Parse(stamp.Groups[2].Value, CultureInfo.InvariantCulture),
                    Text = words == "" ? "\u266A" : words,
                });
        }
        lines.Sort(delegate(LyricLine a, LyricLine b) { return a.Time.CompareTo(b.Time); });
        for (int i = lines.Count - 1; i > 0; i--)
            if (lines[i].Text == "\u266A" && lines[i - 1].Text == "\u266A") lines.RemoveAt(i);
        return lines.Count > 0 ? lines : null;
    }

    static List<LyricLine> Plain(string text)
    {
        var lines = new List<LyricLine>();
        foreach (string line in text.Trim().Split('\n')) lines.Add(new LyricLine { Time = -1, Text = line.Trim() });
        return lines;
    }
}

/// <summary>Scrolls along with the song and lights up the line that is being sung.</summary>
class LyricsView : Canvas
{
    const double Middle = 0.42; // where the current line goes, from the top
    readonly StackPanel panel = new StackPanel();
    readonly TranslateTransform scroll = new TranslateTransform();
    readonly List<TextBlock> blocks = new List<TextBlock>();
    // In pixels, as the text itself is much higher than this view.
    readonly LinearGradientBrush edges = new LinearGradientBrush { MappingMode = BrushMappingMode.Absolute };
    readonly GradientStop top = new GradientStop(Colors.Black, 0), bottom = new GradientStop(Colors.Black, 1);
    List<LyricLine> lines = new List<LyricLine>();
    double[] light = new double[0];
    int current = -1;
    double target;
    DateTime lookingUntil; // the user scrolled away

    public bool Timed { get { return lines.Count > 0 && lines[0].Time >= 0; } }

    public LyricsView()
    {
        ClipToBounds = true;
        Background = Brushes.Transparent;
        panel.RenderTransform = scroll;
        Children.Add(panel);
        edges.GradientStops.Add(top);
        edges.GradientStops.Add(new GradientStop(Colors.Black, 0.14));
        edges.GradientStops.Add(new GradientStop(Colors.Black, 0.8));
        edges.GradientStops.Add(bottom);
        OpacityMask = edges;
        MouseWheel += delegate(object s, MouseWheelEventArgs e)
        {
            if (lines.Count == 0) return; // changes the volume, as elsewhere
            e.Handled = true;
            lookingUntil = DateTime.UtcNow.AddSeconds(3);
            ScrollTo(target + e.Delta * 0.6, 220);
        };
    }

    /// <summary>Comes in once the controls have moved out of the way.</summary>
    public void Enter()
    {
        var fade = new DoubleAnimationUsingKeyFrames();
        fade.KeyFrames.Add(new DiscreteDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        fade.KeyFrames.Add(new DiscreteDoubleKeyFrame(0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(230))));
        fade.KeyFrames.Add(new LinearDoubleKeyFrame(1, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(430))));
        BeginAnimation(OpacityProperty, fade);
    }

    public void Say(string message)
    {
        lines = new List<LyricLine>();
        Fill(new[] { message }, TextAlignment.Center);
    }

    public void Show(List<LyricLine> newLines)
    {
        lines = newLines;
        var texts = new List<string>();
        foreach (var line in lines) texts.Add(line.Text);
        Fill(texts, TextAlignment.Left);
    }

    void Fill(IEnumerable<string> texts, TextAlignment alignment)
    {
        panel.Children.Clear();
        blocks.Clear();
        current = -1;
        lookingUntil = DateTime.MinValue;
        foreach (string text in texts)
        {
            var block = new TextBlock
            {
                Text = text,
                TextWrapping = TextWrapping.Wrap,
                TextAlignment = alignment,
                FontFamily = new FontFamily("Segoe UI Variable Display, Segoe UI"),
                FontWeight = FontWeights.Bold,
                Foreground = Brushes.White,
                Background = Brushes.Transparent, // so that all of it can be clicked
                Padding = new Thickness(0, 5, 0, 5),
                Tag = blocks.Count,
                Cursor = Timed ? Cursors.Hand : null,
            };
            blocks.Add(block);
            panel.Children.Add(block);
        }
        light = new double[blocks.Count];
        for (int i = 0; i < light.Length; i++) blocks[i].Opacity = light[i] = Timed ? 0.4 : 0.85;
        Ui.Animate(panel, OpacityProperty, 0, 1, 350);
        Center(0);
    }

    public void Fit(double x, double y, double w, double h)
    {
        SetLeft(this, x);
        SetTop(this, y);
        w = Math.Max(0, w);
        h = Math.Max(0, h);
        if (w == Width && h == Height) return;
        Width = panel.Width = w;
        Height = h;
        edges.EndPoint = new Point(0, h);
        TextBlock.SetFontSize(panel, Math.Max(13, Math.Min(34, Math.Min(w / 13, h / 7))));
        Center(0);
    }

    /// <summary>Once the text has its new place.</summary>
    void Center(int ms)
    {
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, new Action(delegate
        {
            if (blocks.Count == 0 || double.IsNaN(Height)) return;
            if (DateTime.UtcNow < lookingUntil) return;
            var block = blocks[Math.Max(0, current)];
            double place = VisualTreeHelper.GetOffset(block).Y + block.ActualHeight / 2;
            ScrollTo(lines.Count > 0 && !Timed ? 0 : Height * Middle - place, ms);
        }));
    }

    /// <summary>Leaves no empty space above the first line or below the last one, and
    /// fades out only the ends where there is more. A message goes anywhere.</summary>
    void ScrollTo(double y, int ms)
    {
        double end = Math.Min(0, Height - panel.ActualHeight);
        if (lines.Count > 0) y = Math.Max(end, Math.Min(0, y));
        Fade(top, lines.Count > 0 && y < -1);
        Fade(bottom, lines.Count > 0 && y > end + 1);
        target = y;
        Ui.Animate(scroll, TranslateTransform.YProperty, null, y, ms);
    }

    static void Fade(GradientStop edge, bool more)
    {
        edge.BeginAnimation(GradientStop.ColorProperty,
            new ColorAnimation(more ? Colors.Transparent : Colors.Black, TimeSpan.FromMilliseconds(250)));
    }

    /// <summary>Called several times a second with the time in the song.</summary>
    public void Follow(double now)
    {
        if (!Timed) return;
        int next = -1;
        while (next + 1 < lines.Count && lines[next + 1].Time <= now + 0.2) next++; // the change takes a moment
        bool back = lookingUntil != DateTime.MinValue && DateTime.UtcNow >= lookingUntil;
        if (back) lookingUntil = DateTime.MinValue;
        if (next == current && !back) return;
        current = next;
        for (int i = 0; i < blocks.Count; i++)
        {
            double wanted = i == current ? 1 : i < current ? 0.55 : 0.4;
            if (light[i] != wanted) Ui.Animate(blocks[i], OpacityProperty, null, light[i] = wanted, 260);
        }
        Center(520);
    }

    /// <summary>The time of the line that was clicked, or -1.</summary>
    public double TimeOf(object clicked)
    {
        var block = clicked as TextBlock;
        if (!Timed || block == null || !blocks.Contains(block)) return -1;
        lookingUntil = DateTime.MinValue;
        return lines[(int)block.Tag].Time;
    }
}

class PlayerWindow : Window
{
    const string Play = "M8 5v14l11-7z";
    const string Pause = "M6 5h4v14H6zM14 5h4v14h-4z";
    const string Next = "M6 18l8.5-6L6 6zM16 6v12h2V6z";
    const string Previous = "M6 6h2v12H6zM9.5 12l8.5 6V6z";
    const string Shuffle = "1,-1:M14.5 4l2 2L4 18.6 5.4 20 18 7.500l2 2V4z|1,1:M10.6 9.2L5.4 4 4 5.4l5.2 5.2zM14.8 13.4l-1.4 1.4 3.1 3.2-2 2H20v-5.500l-2 2z";
    const string Repeat = "loop:7|loop:31";
    const string RepeatOne = Repeat + "|M13 15V9h-1l-2 1v1h1.5v4z";
    const string Thumb = "M7 10v12M15 5.88L14 10h5.83a2 2 0 0 1 1.92 2.56l-2.33 8A2 2 0 0 1 17.5 22H4a2 2 0 0 1 -2 -2v-8a2 2 0 0 1 2 -2h2.76a2 2 0 0 0 1.79 -1.11L12 2a3.13 3.13 0 0 1 3 3.88z";
    const string Microphone = "M12 14a3 3 0 0 0 3-3V5a3 3 0 0 0-6 0v6a3 3 0 0 0 3 3zM17 11a5 5 0 0 1-10 0H5a7 7 0 0 0 6 6.920V21h2v-3.080A7 7 0 0 0 19 11z";
    const string Sliders = "M3 17v2h6v-2zM3 5v2h10V5zM13 21v-2h8v-2h-8v-2h-2v6zM7 9v2H3v2h4v2h2V9zM21 13v-2H11v2zM15 9h2V7h4V5h-4V3h-2z";
    const string Cross = "M19 6.4L17.6 5 12 10.6 6.400 5 5 6.400 10.600 12 5 17.600 6.400 19 12 13.400 17.600 19 19 17.600 13.400 12z";
    const string Speaker = "M3 9v6h4l5 5V4L7 9zM16.500 12A4.500 4.500 0 0 0 14 8v8a4.500 4.500 0 0 0 2.500-4z";

    readonly Canvas root = new Canvas { ClipToBounds = true, Background = Ui.Dark };
    readonly Canvas ambient = new Canvas();
    readonly Glow[] glows = { new Glow(), new Glow() }; // two, to blend from song to song
    int glowing;
    readonly Rectangle shade = new Rectangle { Fill = Ui.Freeze(new SolidColorBrush(Color.FromArgb(105, 0, 0, 0))) };
    readonly Border cover = new Border(), oldCover = new Border();
    readonly ScaleTransform coverScale = new ScaleTransform();
    double coverSize = 1;
    int layout = -1;
    double oldRadius, oldEdge, coverRadius;
    static readonly DependencyProperty MorphProperty = DependencyProperty.Register("Morph", typeof(double), typeof(PlayerWindow),
        new PropertyMetadata(1.0, delegate(DependencyObject window, DependencyPropertyChangedEventArgs e)
        {
            Ui.Morph = (double)e.NewValue;
            ((PlayerWindow)window).Arrange();
        }));
    int direction = 1; // new songs slide in from the right, or the left after Previous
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
    readonly IconButton like = new IconButton(Thumb, "Like", false, true);
    readonly IconButton words = new IconButton(Microphone, "Lyrics", false);
    readonly LyricsView lyrics = new LyricsView();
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
        MinWidth = SmallestWidth;
        MinHeight = SmallestHeight;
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
        FitLyrics();

        foreach (UIElement e in new UIElement[] { glows[0], glows[1], shade }) ambient.Children.Add(e);
        foreach (var e in new[] { cover, oldCover })
        {
            e.RenderTransformOrigin = new Point(0.5, 0.5);
            e.RenderTransform = coverScale;
        }
        title.RenderTransform = new TranslateTransform();
        artist.RenderTransform = new TranslateTransform();
        foreach (UIElement e in new UIElement[] { ambient, oldCover, cover, lyrics, title, artist, time, total,
            speaker, volume, shuffle, previous, toggle, next, repeat, like, words, seek, gear, close })
            root.Children.Add(e);
        Content = root;

        toggle.Click += delegate { Program.Send("toggle", 0); };
        previous.Click += delegate { direction = -1; Program.Send("previous", 0); };
        next.Click += delegate { direction = 1; Program.Send("next", 0); };
        shuffle.Click += delegate { Program.Send("shuffle", 0); };
        repeat.Click += delegate { Program.Send("repeat", 0); };
        like.Click += delegate { Program.Send("like", 0); };
        words.Click += settings.ToggleLyrics;
        close.Click += Close;
        gear.Click += settings.Toggle;
        settings.PlacementTarget = this;
        settings.Changed += delegate { FitLyrics(); FindLyrics(); Arrange(); };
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

        root.MouseLeftButtonDown += delegate(object s, MouseButtonEventArgs e)
        {
            double x = Left, y = Top;
            try { DragMove(); }
            catch (InvalidOperationException) { } // the button is already up again
            if (Left != x || Top != y) return;
            double line = lyrics.TimeOf(e.OriginalSource); // a click, not a drag
            if (line < 0) return;
            position = line;
            positionAt = DateTime.UtcNow;
            ShowTime();
            lyrics.Follow(line);
            Program.Send("seek", Math.Round(line, 1));
        };
        MouseEnter += delegate { Arrange(); };
        MouseLeave += delegate { Arrange(); };
        root.SizeChanged += delegate { Arrange(); };
        StateChanged += delegate { WindowState = WindowState.Normal; };
        Closing += delegate { SavePlace(); };

        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        timer.Tick += delegate { ShowTime(); KeepOnTop(); settings.CloseWhenLeft(IsMouseOver); };
        timer.Start();
        // Quicker, as a game that comes to the front does not wait.
        var watch = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(150) };
        watch.Tick += delegate { StepAside(GameHasScreen()); };
        watch.Start();
        var singing = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(100) };
        singing.Tick += delegate { if (settings.Lyrics && hasSong && !seek.Dragging) { lyrics.Follow(Now()); } };
        singing.Start();
        ContentRendered += delegate { Program.Send("ready", 0); };
        SetState(null);
        Loaded += delegate { Ui.Animate(root, OpacityProperty, 0, 1, 260); };
    }

    void SetVolume(double newLevel)
    {
        level = Math.Max(0, Math.Min(100, newLevel));
        Program.Send("volume", Math.Round(level));
    }

    // ---- Layout -------------------------------------------------------------

    /// <summary>Tall: like Spotify's mini player. Wide: cover on the left with
    /// everything beside it. Card: for about square windows, with the seek bar and
    /// buttons below the cover and title. Small: a strip with small buttons.</summary>
    void Arrange()
    {
        double w = root.ActualWidth, h = root.ActualHeight;
        if (w < 1 || h < 1) return;
        bool hover = IsMouseOver;
        foreach (var glow in glows) glow.Resize(w, h);
        Ui.Place(shade, 0, 0, w, h);
        Ui.Show(ambient, settings.Ambient, 450);
        Ui.Show(close, hover);
        Ui.Show(gear, hover);

        // Each layout gets the shapes that it can fill without big gaps.
        bool tall = h >= Math.Max(w * 1.22, w * 0.7 + 146);
        bool roomy = tall || h >= 150;
        // Wide only if all five buttons fit beside the cover.
        bool wide = h <= w * 0.6 && w - WideCover(w, h) - 44 >= 168;
        // With lyrics, the usual layout goes in the left part if it can fill that.
        double part = Math.Max(230, Math.Min(w * 0.46, w - 210));
        bool reading = roomy && settings.Lyrics;
        bool beside = reading && w >= 440 && h <= Limit(part, h).Height;
        if (beside)
        {
            tall = h >= Math.Max(part * 1.22, part * 0.7 + 146);
            wide = h <= part * 0.6 && part - WideCover(part, h) - 44 >= 168;
        }
        int newLayout = (tall ? 2 : roomy ? (wide ? 1 : 3) : 4 + (int)SmallKind(w, h)) + (beside ? 10 : 0);
        if (reading && !beside) newLayout = 20;
        bool moving = layout >= 0 && newLayout != layout && SystemParameters.ClientAreaAnimation;
        if (moving)
        {
            var parts = new List<FrameworkElement>();
            foreach (FrameworkElement e in root.Children) if (e != ambient) parts.Add(e);
            Ui.StartMorph(parts);
            oldRadius = coverRadius;
            oldEdge = seek.Edge;
            Ui.Animate(this, MorphProperty, 0, 1, 340);
        }
        layout = newLayout;
        seek.Edge = Ui.Blend(oldEdge, roomy ? 0 : 1);
        // The cover sinks back a little while paused.
        double size = paused && roomy ? 0.93 : 1;
        if (size != coverSize) Ui.Scale(coverScale, null, coverSize = size, 380, Ui.Spring);
        if (roomy) Ui.Show(artist, true);
        Ui.Show(lyrics, reading, 0); // at once, as the controls move through here
        if (reading && moving) lyrics.Enter();
        foreach (UIElement e in new UIElement[] { time, total, shuffle, repeat, like }) Ui.Show(e, roomy);
        words.Set(Microphone, "Lyrics", settings.Lyrics);
        artist.TextAlignment = title.TextAlignment = TextAlignment.Left;

        if (reading && !beside) ArrangeLyrics(w, h);
        else if (beside)
        {
            if (tall) ArrangeTall(part, h);
            else if (wide) ArrangeWide(part, h);
            else ArrangeCard(part, h, hover);
            lyrics.Fit(part + 8, 18, w - part - 22, h - 32);
            close.Place(w - 26, 3, 20);
            gear.Place(w - 48, 3, 20);
            if (!Ui.IsShown(words) || Canvas.GetTop(words) < 4) words.Place(w - 70, 3, 20);
        }
        else if (tall) ArrangeTall(w, h);
        else if (roomy && wide) ArrangeWide(w, h);
        else if (roomy) ArrangeCard(w, h, hover);
        else ArrangeSmall(w, h, hover);
        settings.ButtonBottom = Canvas.GetTop(gear) + gear.Height;
        seek.InvalidateVisual();
    }

    /// <summary>The cover with the lyrics to its right, above the controls. The song
    /// goes below the cover if that leaves the cover big, else in a row of its own.</summary>
    void ArrangeLyrics(double w, double h)
    {
        double pad = Math.Max(14, Math.Min(w, h) * 0.035), inner = w - 2 * pad;
        double k = Math.Max(0.75, Math.Min(1.8, Math.Min(w / 300, h / 330)));
        double room = h - 1.8 * pad - 114 * k, y = pad + room + 10 * k;
        PlaceSeek(pad, y, inner, k);
        PlaceButtons(pad, y + 34 * k, inner, k, true);
        PlaceVolume(pad, y + 84 * k, inner, k);

        double side = Math.Min(inner * 0.46, room - 84 * k);
        if (side >= inner * 0.4)
        {
            y = pad + (room - side - 84 * k) / 2;
            PlaceCover(pad, y, side, side, 8);
            y += side + 8 * k;
            PlaceText(title, pad, y, side, 15 * k);
            PlaceText(artist, pad, y + 21 * k, side, 12.5 * k);
            words.Place(pad - 6 * k, y + 43 * k, 32 * k);
            like.Place(pad + 30 * k, y + 43 * k, 32 * k);
        }
        else
        {
            room -= 46 * k;
            side = Math.Min(inner * 0.46, room);
            PlaceCover(pad, pad + (room - side) / 2, side, side, 8);
            y = pad + room + 8 * k;
            PlaceText(title, pad, y, inner - 76 * k, 15 * k);
            PlaceText(artist, pad, y + 21 * k, inner - 76 * k, 12.5 * k);
            like.Place(w - pad - 32 * k, y + 4 * k, 32 * k);
            words.Place(w - pad - 68 * k, y + 4 * k, 32 * k);
        }
        Ui.Show(words, true);
        lyrics.Fit(pad + side + 12, 18, w - 2 * pad - side - 12, pad + room - 18);
        close.Place(w - 26, 3, 20);
        gear.Place(w - 48, 3, 20);
    }

    void ArrangeTall(double w, double h)
    {
        double k = Math.Max(Math.Max(0.85, w / 480), Math.Min(w / 300, (h - w) / 172));
        double pad = 16 * k;
        double below = (24 + 20 + 14 + 18 + 18 + 48 + 30) * k;
        double side = Math.Max(40, Math.Min(w - 2 * pad, h - below - 2 * pad));
        double y = pad + Math.Max(0, (h - below - 2 * pad - side) / 2);
        PlaceCover((w - side) / 2, y, side, side, 10 * k);
        y = h - pad - below + 12 * k;

        // One column, about as wide as the cover when the window is much wider.
        double inner = Math.Min(w - 2 * pad, Math.Max(side, 300 * k)), left = (w - inner) / 2;
        PlaceText(title, left, y, inner - 76 * k, 17 * k);
        PlaceText(artist, left, y + 24 * k, inner - 76 * k, 13 * k);
        like.Place(left + inner - 32 * k, y + 5 * k, 32 * k);
        words.Place(left + inner - 68 * k, y + 5 * k, 32 * k);
        Ui.Show(words, true);
        y += 50 * k;
        PlaceSeek(left, y, inner, k);
        y += 34 * k;
        PlaceButtons(left, y, inner, k, true);
        PlaceVolume(left, y + 50 * k, inner, k);
        close.Place(w - 32, 8, 24);
        gear.Place(w - 60, 8, 24);
    }

    static double WideCover(double w, double h) { return Math.Min(h - 28, w * 0.5); }

    void ArrangeWide(double w, double h)
    {
        double pad = 14;
        double side = WideCover(w, h);
        PlaceCover(pad, (h - side) / 2, side, side, 10);
        double x = pad + side + 16, inner = w - x - pad;
        double k = Math.Max(0.8, Math.Min(2.4, Math.Min(inner / 230, h / 190)));
        double y = (h - 158 * k) / 2;
        PlaceText(title, x, y, inner - 76 * k, 16 * k);
        PlaceText(artist, x, y + 23 * k, inner - 76 * k, 13 * k);
        like.Place(x + inner - 32 * k, y + 5 * k, 32 * k);
        words.Place(x + inner - 68 * k, y + 5 * k, 32 * k);
        Ui.Show(words, true);
        PlaceSeek(x, y + 48 * k, inner, k);
        PlaceButtons(x, y + 84 * k, inner, k, true);
        PlaceVolume(x, y + 136 * k, inner, k);
        close.Place(w - 26, 3, 20);
        gear.Place(w - 48, 3, 20);
    }

    void ArrangeCard(double w, double h, bool hover)
    {
        double pad = Math.Max(14, Math.Min(w, h) * 0.035), inner = w - 2 * pad, tallest = h - 1.4 * pad;
        // Controls as big as fits below a cover of at least a third of the width.
        double k = Math.Max(0.75, Math.Min(2.2, Math.Min(w / 250, (tallest - inner * 0.34) / 114)));
        double below = 114 * k;
        double side = Math.Min(tallest - below, Math.Min(inner * 0.55, Math.Max(inner * 0.4, inner - 142)));
        double y = (h - side - below) / 2;
        PlaceCover(pad, y, side, side, 8);

        double x = pad + side + 12 * Math.Max(1, k), width = w - pad - x;
        bool likeBelow = side >= 76 * k; // leaves the title the whole width
        double top = y + (side - (likeBelow ? 76 : 42) * k) / 2;
        bool underButtons = hover && top < 24; // the settings and close buttons
        PlaceText(title, x, top, width - (likeBelow ? (underButtons ? 34 : 0) : 36 * k), 16 * k);
        PlaceText(artist, x, top + 23 * k, width - (likeBelow ? 0 : 36 * k), 13 * k);
        if (likeBelow) like.Place(x + 30 * k, top + 45 * k, 32 * k);
        else like.Place(w - pad - 32 * k, top + 8 * k, 32 * k);
        if (likeBelow) words.Place(x - 6 * k, top + 45 * k, 32 * k);
        else words.Place(w - 70, 3, 20);
        Ui.Show(words, likeBelow || hover);

        y += side + 10 * k;
        PlaceSeek(pad, y, inner, k);
        PlaceButtons(pad, y + 34 * k, inner, k, true);
        PlaceVolume(pad, y + 84 * k, inner, k);
        close.Place(w - 26, 3, 20);
        gear.Place(w - 48, 3, 20);
    }

    /// <summary>Row: small buttons beside the artist. Stacked: buttons on a line
    /// of their own. Beside: buttons to the right of all the text.</summary>
    enum Small { Row, Stacked, Beside }

    static double BesideScale(double w, double h) { return Math.Max(0.9, Math.Min(1.4, h / 84)); }

    static Small SmallKind(double w, double h)
    {
        double text = w - Math.Min(h, w * 0.4) - 98 * BesideScale(w, h) - 30;
        return text >= 138 ? Small.Beside : h >= 82 ? Small.Stacked : Small.Row;
    }

    void ArrangeSmall(double w, double h, bool hover)
    {
        Small kind = SmallKind(w, h);
        double side = Math.Min(h, w * (kind == Small.Row ? 0.3 : 0.4));
        PlaceCover(0, 0, side, h, 0);
        double x = side + 14, inner = w - x - 12;
        double k = kind == Small.Beside ? BesideScale(w, h)
            : kind == Small.Stacked ? Math.Max(0.9, Math.Min(1.4, Math.Min((h - 14) / 74, inner / 92)))
            : Math.Max(0.9, h / 84);

        double size = (kind == Small.Beside ? 30 : kind == Small.Stacked ? 28 : 23) * k;
        double gap = kind == Small.Row ? 2 : 4;
        double left = w - 8 - 3 * size - 2 * gap, room = left - x - 8;
        double top = kind == Small.Stacked ? (h - 12 - 74 * k) / 2 : (h - 54 * k) / 2 - 2;
        double line = top + 23 * k; // of the artist
        double y = kind == Small.Beside ? Math.Max(22, (h - size) / 2 - 2)
            : kind == Small.Stacked ? top + 45 * k
            : line + 9 * k - size / 2;
        previous.Place(left, y, size);
        toggle.Place(left + size + gap, y, size);
        next.Place(left + 2 * (size + gap), y, size);
        // These two fade out here; let them leave along with their neighbors.
        shuffle.Place(left, y, size);
        repeat.Place(left + 2 * (size + gap), y, size);
        foreach (UIElement e in new UIElement[] { previous, toggle, next }) Ui.Show(e, true);

        // The volume bar has its own spot when stacked or when there is much room
        // beside the text, else it replaces the artist while the mouse is here.
        double volumeX = x, volumeWidth = room, textWidth = room;
        bool between = kind == Small.Beside && room >= 196;
        if (between)
        {
            volumeWidth = Math.Max(86, room * 0.42);
            textWidth = room - volumeWidth - 14;
            volumeX = x + textWidth + 14;
        }
        bool showVolume = room >= 54 && (hover || between || kind == Small.Stacked);
        double middle = kind == Small.Stacked || between ? y + size / 2 : line + 9 * k;
        Ui.Place(speaker, volumeX, middle - 6, 12, 12);
        Ui.Place(volume, volumeX + 18, middle - 10, Math.Max(0, volumeWidth - 18), 20);
        Ui.Show(volume, showVolume);
        Ui.Show(speaker, showVolume);
        PlaceText(title, x, top, kind == Small.Beside ? textWidth : inner - (hover ? 62 : 0), 14 * k);
        PlaceText(artist, x, line, kind == Small.Stacked ? inner : textWidth, 12.5 * k);
        Ui.Show(artist, kind == Small.Stacked || between || !showVolume);
        Ui.Place(seek, side, h - 12, w - side, 12);
        close.Place(w - 24, 3, 20);
        gear.Place(w - 46, 3, 20);
        words.Place(w - 68, 3, 20);
        Ui.Show(words, hover);
    }

    void PlaceCover(double x, double y, double w, double h, double radius)
    {
        coverRadius = Ui.Blend(oldRadius, radius);
        foreach (var e in new[] { cover, oldCover })
        {
            Ui.Place(e, x, y, w, h);
            e.CornerRadius = new CornerRadius(coverRadius);
        }
    }

    static void PlaceText(TextBlock text, double x, double y, double width, double size)
    {
        Ui.Place(text, x, y, width, size * 1.45);
        text.FontSize = Math.Max(1, text.Height / 1.45); // also between two sizes
    }

    void PlaceSeek(double x, double y, double width, double k)
    {
        Ui.Place(seek, x, y, width, 16 * k);
        PlaceText(time, x, y + 15 * k, 60 * k, 11 * k);
        PlaceText(total, x + width - 60 * k, y + 15 * k, 60 * k, 11 * k);
        total.TextAlignment = TextAlignment.Right;
    }

    void PlaceVolume(double x, double y, double width, double k)
    {
        Ui.Place(speaker, x + 4 * k, y + 3 * k, 14 * k, 14 * k);
        Ui.Place(volume, x + 28 * k, y, width - 28 * k, 20 * k);
        Ui.Show(volume, true);
        Ui.Show(speaker, true);
    }

    void PlaceButtons(double x, double y, double width, double k, bool visible)
    {
        k = Math.Min(k, width / 200); // never let them overlap
        double small = 34 * k, big = 44 * k;
        var all = new[] { shuffle, previous, toggle, next, repeat };
        double gap = Math.Min(30 * k, (width - 4 * small - big) / 4);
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
        string newTitle = hasSong ? Text(state, "title") : "Nothing is playing";
        bool newSong = newTitle != title.Text;
        title.Text = newTitle;
        artist.Text = hasSong ? Text(state, "artist") : "Press play to start";
        if (newSong) SlideIn();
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
        FindLyrics();
        ShowTime();
        if (wasPaused != paused) Arrange();
    }

    string lyricsSong, seenSong = ""; // lyricsSong is "?" until the length is known
    readonly Dictionary<string, List<LyricLine>> knownLyrics = new Dictionary<string, List<LyricLine>>();

    /// <summary>Gets the lyrics of this song, but only while they are turned on.</summary>
    void FindLyrics()
    {
        string song = hasSong ? title.Text + "\n" + artist.Text : "";
        // Right after a change the page may still give the length of the last song.
        bool settled = song == seenSong && duration > 0;
        seenSong = song;
        if (!settings.Lyrics || song == lyricsSong) return;
        if (song == "") { lyricsSong = song; lyrics.Say("Play a song to see its lyrics"); return; }
        List<LyricLine> known;
        if (knownLyrics.TryGetValue(song, out known)) { lyricsSong = song; ShowLyrics(known); return; }
        if (!settled)
        {
            if (lyricsSong != "?") lyrics.Say("Looking for lyrics\u2026");
            lyricsSong = "?";
            return;
        }
        lyricsSong = song;
        lyrics.Say("Looking for lyrics\u2026");
        string name = title.Text, by = artist.Text;
        double length = duration;
        ThreadPool.QueueUserWorkItem(delegate
        {
            List<LyricLine> lines = null;
            bool failed = false;
            try { lines = LyricsFinder.Find(name, by, length); }
            catch (WebException) { failed = true; }
            catch (IOException) { failed = true; }
            catch (ArgumentException) { failed = true; } // not JSON
            Dispatcher.BeginInvoke(new Action(delegate
            {
                if (!failed) knownLyrics[song] = lines;
                if (song != lyricsSong) return;
                if (failed) lyrics.Say("Could not load the lyrics");
                else ShowLyrics(lines);
            }));
        });
    }

    void ShowLyrics(List<LyricLine> lines)
    {
        if (lines == null) { lyrics.Say("No lyrics found for this song"); return; }
        lyrics.Show(lines);
        lyrics.Follow(Now());
    }

    void SlideIn()
    {
        Ui.Animate(title.RenderTransform, TranslateTransform.XProperty, 22 * direction, 0, 340);
        Ui.Animate(artist.RenderTransform, TranslateTransform.XProperty, 34 * direction, 0, 420);
        Ui.Animate(title, OpacityProperty, 0, 1, 340);
        if (Ui.IsShown(artist)) Ui.Animate(artist, OpacityProperty, 0, 1, 420);
        direction = 1;
    }

    static string Clock(double seconds)
    {
        int s = (int)Math.Max(0, seconds);
        return s / 60 + ":" + (s % 60).ToString("00");
    }

    double Now()
    {
        double now = position + (paused ? 0 : (DateTime.UtcNow - positionAt).TotalSeconds);
        return duration > 0 ? Math.Min(now, duration) : now;
    }

    void ShowTime()
    {
        if (seek.Dragging) return;
        double now = Now();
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
        // The old cover stays underneath while the new one fades in over it.
        oldCover.Background = cover.Background;
        cover.Background = image == null
            ? Ui.Freeze(new SolidColorBrush(Color.FromArgb(20, 255, 255, 255)))
            : new ImageBrush(image) { Stretch = Stretch.UniformToFill };
        var shown = cover.Background;
        Ui.Animate(cover, OpacityProperty, 0, 1, 420, null,
            delegate { if (cover.Background == shown) oldCover.Background = null; });
        if (image != null) Ui.Scale(coverScale, coverSize * 0.95, coverSize, 460, Ui.Spring);

        var old = glows[glowing];
        glowing = 1 - glowing;
        glows[glowing].Source = image == null ? null : Blur(image);
        Ui.Animate(glows[glowing], OpacityProperty, null, 1, 1100);
        Ui.Animate(old, OpacityProperty, null, 0, 1100, null,
            delegate { if (glows[glowing] != old) old.Source = null; });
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

    // ---- Window -------------------------------------------------------------

    [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr window, int index);
    [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr window, int index, int value);
    [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int w, int h, uint flags);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr window, out Edges edges);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr window, StringBuilder name, int size);
    [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr window, int otherwise);
    [DllImport("user32.dll")] static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
    [DllImport("shell32.dll")] static extern int SHQueryUserNotificationState(out int state);
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        var handle = new WindowInteropHelper(this).Handle;
        HwndSource.FromHwnd(handle).AddHook(OnMessage);
        // Clicking the player must not take the keyboard from a game
        // (WS_EX_NOACTIVATE), and it stays out of Alt+Tab (WS_EX_TOOLWINDOW).
        SetWindowLong(handle, -20, GetWindowLong(handle, -20) | 0x08000000 | 0x00000080);
        int round = 2; // rounded corners on Windows 11; ignored on Windows 10
        DwmSetWindowAttribute(handle, 33, ref round, 4);
    }

    /// <summary>Any size is fine, but not a long strip or a thin tower. Only ever
    /// shrinks: making one side much smaller takes the other along.</summary>
    static Size Limit(double w, double h)
    {
        h = Math.Min(h, w + 172 * Math.Max(0.85, w / 300) + 8);
        w = Math.Min(w, Math.Max(440, h * 2.3));
        return new Size(w, h);
    }

    [StructLayout(LayoutKind.Sequential)]
    struct Edges { public int Left, Top, Right, Bottom; }

    IntPtr OnMessage(IntPtr window, int message, IntPtr side, IntPtr data, ref bool handled)
    {
        const int Sizing = 0x214;
        if (message != Sizing) return IntPtr.Zero;
        var edges = (Edges)Marshal.PtrToStructure(data, typeof(Edges));
        double scale = PresentationSource.FromVisual(this).CompositionTarget.TransformToDevice.M11;
        Size size = Limit((edges.Right - edges.Left) / scale, (edges.Bottom - edges.Top) / scale);
        int w = (int)Math.Round(size.Width * scale), h = (int)Math.Round(size.Height * scale);
        int dragged = side.ToInt32(); // 1 left, 2 right, 3 top, 6 bottom; corners are sums
        if (dragged == 1 || dragged == 4 || dragged == 7) edges.Left = edges.Right - w;
        else edges.Right = edges.Left + w;
        if (dragged == 3 || dragged == 4 || dragged == 5) edges.Top = edges.Bottom - h;
        else edges.Bottom = edges.Top + h;
        Marshal.StructureToPtr(edges, data, false);
        handled = true;
        return new IntPtr(1);
    }

    [StructLayout(LayoutKind.Sequential)]
    struct MonitorInfo { public int Size; public Edges Screen, WorkArea; public int Flags; }

    /// <summary>Whether a game in exclusive fullscreen is in front. Windows also
    /// reports one that waits in the background, so its window counts too.</summary>
    static bool GameHasScreen()
    {
        const int Direct3DFullScreen = 3;
        int state;
        return SHQueryUserNotificationState(out state) == 0 && state == Direct3DFullScreen
            && FillsScreen(GetForegroundWindow());
    }

    static bool FillsScreen(IntPtr window)
    {
        Edges edges;
        if (window == IntPtr.Zero || !GetWindowRect(window, out edges)) return false;
        var name = new StringBuilder(64);
        GetClassName(window, name, name.Capacity);
        if (name.ToString() == "Progman" || name.ToString() == "WorkerW") return false; // the desktop
        var info = new MonitorInfo { Size = Marshal.SizeOf(typeof(MonitorInfo)) };
        return GetMonitorInfo(MonitorFromWindow(window, 2), ref info) && edges.Equals(info.Screen);
    }

    IntPtr game;          // that had the screen last
    DateTime gameHadScreen;

    /// <summary>Such a game gets thrown back to the desktop by a window on top of it,
    /// so the player goes away until the game has let go of the screen.</summary>
    void StepAside(bool gameHasScreen)
    {
        if (gameHasScreen)
        {
            game = GetForegroundWindow();
            gameHadScreen = DateTime.UtcNow;
            settings.IsOpen = false;
            if (IsVisible) Hide();
            return;
        }
        if (IsVisible) return;
        // A game that just came to the front loses the screen for a few seconds
        // before it has it for good. Longer means that it became a normal window.
        double wait = GetForegroundWindow() == game ? 6 : 0.6;
        if ((DateTime.UtcNow - gameHadScreen).TotalSeconds >= wait) Show();
    }

    void KeepOnTop()
    {
        StepAside(GameHasScreen());
        if (!IsVisible || settings.IsOpen) return; // or the player would cover its own menu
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
            Size size = Limit(w, h); // it may be from an earlier version
            Left = x; Top = y; Width = size.Width; Height = size.Height;
        }
        catch (IOException) { }      // first run
        catch (FormatException) { }
        catch (IndexOutOfRangeException) { }
    }

    const double SmallestWidth = 220, SmallestHeight = 64, LyricsWidth = 300, LyricsHeight = 250;
    Rect beforeLyrics = Rect.Empty, forLyrics;

    /// <summary>Lyrics need some room, so a small player grows for them and goes
    /// back when they are turned off, unless it was resized since.</summary>
    void FitLyrics()
    {
        if (settings.Lyrics == (MinWidth == LyricsWidth)) return;
        if (!settings.Lyrics)
        {
            MinWidth = SmallestWidth;
            MinHeight = SmallestHeight;
            if (!beforeLyrics.IsEmpty && Math.Abs(ActualWidth - forLyrics.Width) < 1.5 && Math.Abs(ActualHeight - forLyrics.Height) < 1.5)
            {
                Width = beforeLyrics.Width;
                Height = beforeLyrics.Height;
                if (Math.Abs(Left - forLyrics.X) < 1.5 && Math.Abs(Top - forLyrics.Y) < 1.5)
                {
                    Left = beforeLyrics.X;
                    Top = beforeLyrics.Y;
                }
            }
            return;
        }
        beforeLyrics = Rect.Empty;
        if (Width < LyricsWidth || Height < LyricsHeight)
        {
            beforeLyrics = new Rect(Left, Top, Width, Height);
            Size size = Limit(Math.Max(Width, LyricsWidth), Math.Max(Height, LyricsHeight));
            Rect screen = ScreenArea();
            forLyrics = new Rect(Math.Max(screen.Left, Math.Min(Left, screen.Right - size.Width)),
                Math.Max(screen.Top, Math.Min(Top, screen.Bottom - size.Height)), size.Width, size.Height);
            Left = forLyrics.X;
            Top = forLyrics.Y;
            Width = forLyrics.Width;
            Height = forLyrics.Height;
        }
        MinWidth = LyricsWidth;
        MinHeight = LyricsHeight;
    }

    /// <summary>The screen that the player is on, or all of them before it is shown.</summary>
    Rect ScreenArea()
    {
        var source = PresentationSource.FromVisual(this);
        var info = new MonitorInfo { Size = Marshal.SizeOf(typeof(MonitorInfo)) };
        if (source == null || !GetMonitorInfo(MonitorFromWindow(new WindowInteropHelper(this).Handle, 2), ref info))
            return new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop,
                SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
        double scale = source.CompositionTarget.TransformToDevice.M11;
        return new Rect(info.WorkArea.Left / scale, info.WorkArea.Top / scale,
            (info.WorkArea.Right - info.WorkArea.Left) / scale, (info.WorkArea.Bottom - info.WorkArea.Top) / scale);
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
