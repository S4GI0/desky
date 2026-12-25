using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace Desky.App.Theme;

/// <summary>
/// Desky's material: a tinted pane with a lit rim that brightens where the pointer is. With <see cref="Behind"/> set, it also blurs and
/// bends what lies behind it, using real pixels of that element. Every pane in the app, from buttons to dialogs, is one of these.
/// </summary>
public sealed class Glass : Decorator
{
    private static DependencyProperty Register(string name, Type type, object? value) =>
        DependencyProperty.Register(name, type, typeof(Glass), new FrameworkPropertyMetadata(value, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((Glass)d)._face.InvalidateVisual()));

    /// <summary>Stands for "as in the palette". A resource reference as a local value would win over what a template asks for.</summary>
    private static readonly Brush Standard = new SolidColorBrush();
    public static readonly DependencyProperty FillProperty = Register(nameof(Fill), typeof(Brush), Standard);
    public static readonly DependencyProperty EdgeProperty = Register(nameof(Edge), typeof(Brush), Standard);
    public static readonly DependencyProperty RimProperty = Register(nameof(Rim), typeof(Brush), Standard);
    private static readonly DependencyProperty StandardFillProperty = Register("StandardFill", typeof(Brush), null), StandardEdgeProperty = Register("StandardEdge", typeof(Brush), null), StandardRimProperty = Register("StandardRim", typeof(Brush), null);
    public static readonly DependencyProperty LightProperty = Register(nameof(Light), typeof(Color), Colors.Transparent);
    public static readonly DependencyProperty ShadowProperty = Register(nameof(Shadow), typeof(Color), Colors.Transparent);
    public static readonly DependencyProperty RadiusProperty = Register(nameof(Radius), typeof(double), 16.0);
    /// <summary>How far the pane floats above what is below it. 0 has no shadow.</summary>
    public static readonly DependencyProperty HeightAboveProperty = Register(nameof(HeightAbove), typeof(double), 0.0);
    public static readonly DependencyProperty GlowProperty = Register(nameof(Glow), typeof(double), 0.0);
    /// <summary>The pointer lights the pane up. Off for panes that only group text.</summary>
    public static readonly DependencyProperty IsLitProperty = DependencyProperty.Register(nameof(IsLit), typeof(bool), typeof(Glass), new PropertyMetadata(true));
    public static readonly DependencyProperty BehindProperty = DependencyProperty.Register(nameof(Behind), typeof(FrameworkElement), typeof(Glass),
        new PropertyMetadata(null, (d, _) => ((Glass)d).UpdateBackdrop()));

    private readonly Face _face;
    private readonly RadialGradientBrush _spot = new() { MappingMode = BrushMappingMode.Absolute }, _spark = new() { MappingMode = BrushMappingMode.Absolute };
    private Backdrop? _backdrop;

    public Glass()
    {
        _face = new Face(this);
        AddVisualChild(_face);
        SetResourceReference(StandardFillProperty, "Desky.Glass");
        SetResourceReference(StandardEdgeProperty, "Desky.Glass.Edge");
        SetResourceReference(StandardRimProperty, "Desky.Glass.Rim");
        SetResourceReference(LightProperty, "Desky.Glass.Light");
        SetResourceReference(ShadowProperty, "Desky.Glass.Shadow");
        Loaded += (_, _) => { Materials.Changed += UpdateBackdrop; UpdateBackdrop(); };
        Unloaded += (_, _) => { Materials.Changed -= UpdateBackdrop; _backdrop?.Stop(); };
    }

    public Brush? Fill { get => (Brush?)GetValue(FillProperty); set => SetValue(FillProperty, value); }
    public Brush? Edge { get => (Brush?)GetValue(EdgeProperty); set => SetValue(EdgeProperty, value); }
    public Brush? Rim { get => (Brush?)GetValue(RimProperty); set => SetValue(RimProperty, value); }
    public Color Light { get => (Color)GetValue(LightProperty); set => SetValue(LightProperty, value); }
    public Color Shadow { get => (Color)GetValue(ShadowProperty); set => SetValue(ShadowProperty, value); }
    public double Radius { get => (double)GetValue(RadiusProperty); set => SetValue(RadiusProperty, value); }
    public double HeightAbove { get => (double)GetValue(HeightAboveProperty); set => SetValue(HeightAboveProperty, value); }
    public double Glow { get => (double)GetValue(GlowProperty); set => SetValue(GlowProperty, value); }
    public bool IsLit { get => (bool)GetValue(IsLitProperty); set => SetValue(IsLitProperty, value); }
    public FrameworkElement? Behind { get => (FrameworkElement?)GetValue(BehindProperty); set => SetValue(BehindProperty, value); }

    private double Corner => Math.Max(0, Math.Min(Radius, Math.Min(ActualWidth, ActualHeight) / 2));

    /// <summary>Call after the pane was moved by an animation: it may now lie over something else.</summary>
    public void Resample() => _backdrop?.Follow();

    private void UpdateBackdrop()
    {
        var wanted = Behind is not null && IsLoaded && Materials.UseBlur;
        if (_backdrop is not null)
        {
            _backdrop.Stop();
            RemoveVisualChild(_backdrop);
            _backdrop = null;
        }
        if (wanted) AddVisualChild(_backdrop = new Backdrop(this, Behind!));
        InvalidateMeasure();
        InvalidateVisual();
        _face.InvalidateVisual();
    }

    protected override int VisualChildrenCount => (_backdrop is null ? 1 : 2) + base.VisualChildrenCount;
    protected override Visual GetVisualChild(int index)
    {
        if (_backdrop is not null && index-- == 0) return _backdrop;
        return index == 0 ? _face : base.GetVisualChild(index - 1);
    }

    protected override Size MeasureOverride(Size available)
    {
        _backdrop?.Measure(available);
        _face.Measure(available);
        return base.MeasureOverride(available);
    }

    protected override Size ArrangeOverride(Size size)
    {
        _backdrop?.Arrange(new Rect(size));
        _face.Arrange(new Rect(size));
        return base.ArrangeOverride(size);
    }

    // The shadow is a few faint layers around the pane. An effect would cost a texture per pane and shine through the glass.
    protected override void OnRender(DrawingContext dc)
    {
        if (HeightAbove <= 0 || Shadow.A == 0) return;
        var layers = (int)Math.Clamp(HeightAbove, 3, 12);
        var spread = HeightAbove * 1.3;
        var drop = HeightAbove * 0.4;
        var outline = new RectangleGeometry(new Rect(0, 0, ActualWidth, ActualHeight), Corner, Corner);
        var everything = new RectangleGeometry(new Rect(-60, -60, ActualWidth + 120, ActualHeight + 120));
        dc.PushClip(new CombinedGeometry(GeometryCombineMode.Exclude, everything, outline));
        var brush = new SolidColorBrush(Shadow);
        brush.Freeze();
        for (var i = 1; i <= layers; i++)
        {
            var by = spread * i / layers - drop * 0.5;
            var layer = new Rect(0, drop, ActualWidth, ActualHeight);
            layer.Inflate(by, by);
            if (!layer.IsEmpty) dc.DrawRoundedRectangle(brush, null, layer, Math.Max(0, Corner + by), Math.Max(0, Corner + by));
        }
        dc.Pop();
    }

    protected override void OnMouseEnter(MouseEventArgs e) { base.OnMouseEnter(e); if (IsLit && Light.A > 0) { Point(e); Animate(1, 160); } }
    protected override void OnMouseLeave(MouseEventArgs e) { base.OnMouseLeave(e); if (IsLit) Animate(0, 360); }
    protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); if (IsLit && Light.A > 0) Point(e); }

    private void Animate(double to, double milliseconds) =>
        BeginAnimation(GlowProperty, new System.Windows.Media.Animation.DoubleAnimation(to, TimeSpan.FromMilliseconds(Motion.Allowed ? milliseconds : 80)), System.Windows.Media.Animation.HandoffBehavior.SnapshotAndReplace);

    // Only two brushes change while the pointer moves; there is no layout and nothing runs when it stands still.
    private void Point(MouseEventArgs e)
    {
        var at = e.GetPosition(this);
        _spot.Center = _spot.GradientOrigin = _spark.Center = _spark.GradientOrigin = at;
    }

    private Brush? Chosen(Brush? own, DependencyProperty standard) => ReferenceEquals(own, Standard) ? (Brush?)GetValue(standard) : own;

    private void PaintFace(DrawingContext dc)
    {
        // The face is drawn while the pane is still being arranged, so the pane's own size may be the one from before.
        var (width, height) = (_face.RenderSize.Width, _face.RenderSize.Height);
        if (width < 2 || height < 2) return;
        var all = new Rect(0, 0, width, height);
        var corner = Math.Max(0, Math.Min(Radius, Math.Min(width, height) / 2));
        dc.DrawRoundedRectangle(Chosen(Fill, StandardFillProperty), null, all, corner, corner);
        if (Glow > 0)
        {
            Tune(_spot, Math.Clamp(Math.Max(width, height) * 0.7, 40, 220), 0.55);
            dc.PushOpacity(Glow);
            dc.DrawRoundedRectangle(_spot, null, all, corner, corner);
            dc.Pop();
        }
        Stroke(Chosen(Edge, StandardEdgeProperty), 0.5);
        Stroke(Chosen(Rim, StandardRimProperty), 1.5);
        if (Glow <= 0) return;
        Tune(_spark, Math.Clamp(Math.Max(width, height) * 0.5, 30, 130), 2);
        dc.PushOpacity(Glow);
        Stroke(_spark, 1.5);
        dc.Pop();

        void Stroke(Brush? brush, double inset)
        {
            if (brush is null) return;
            var line = all;
            line.Inflate(-inset, -inset);
            if (line.IsEmpty) return;
            dc.DrawRoundedRectangle(null, new Pen(brush, 1), line, Math.Max(0, corner - inset), Math.Max(0, corner - inset));
        }
    }

    private void Tune(RadialGradientBrush brush, double radius, double strength)
    {
        var color = Color.FromArgb((byte)Math.Min(255, Light.A * strength), Light.R, Light.G, Light.B);
        if (brush.RadiusX == radius && brush.GradientStops.Count > 0 && brush.GradientStops[0].Color == color) return;
        brush.RadiusX = brush.RadiusY = radius;
        brush.GradientStops = [new(color, 0), new(Color.FromArgb(0, color.R, color.G, color.B), 1)];
    }

    private sealed class Face(Glass owner) : FrameworkElement
    {
        protected override void OnRender(DrawingContext dc) => owner.PaintFace(dc);
    }

    /// <summary>A live, blurred picture of the part of an element that lies behind the pane. WPF redraws it only when that element changes.</summary>
    private sealed class Backdrop : FrameworkElement
    {
        private const double Blur = 14, Spill = 28;
        private readonly Glass _owner;
        private readonly FrameworkElement _source;
        private readonly Grid _root;
        private readonly VisualBrush _picture;
        private readonly LensEffect _lens = new();

        public Backdrop(Glass owner, FrameworkElement source)
        {
            _owner = owner;
            _source = source;
            _picture = new VisualBrush(source) { ViewboxUnits = BrushMappingMode.Absolute, Stretch = Stretch.Fill, AutoLayoutContent = false };
            var ground = new System.Windows.Shapes.Rectangle();
            ground.SetResourceReference(System.Windows.Shapes.Shape.FillProperty, "Desky.Window");
            var picture = new System.Windows.Shapes.Rectangle { Fill = _picture, Margin = new Thickness(-Spill), Effect = new BlurEffect { Radius = Blur, RenderingBias = RenderingBias.Performance } };
            // The lens bends finished pixels, so its input must have the size of the pane: an inner clip first, the round outline last.
            _root = new Grid { Effect = _lens, IsHitTestVisible = false, Children = { new Grid { ClipToBounds = true, Children = { ground, picture } } } };
            AddVisualChild(_root);
            LayoutUpdated += OnLayout;
        }

        public void Stop() { LayoutUpdated -= OnLayout; _picture.Visual = null; }
        private void OnLayout(object? sender, EventArgs e) => Follow();

        public void Follow()
        {
            if (ActualWidth <= 0 || !_source.IsVisible || !IsVisible || PresentationSource.FromVisual(_source) is null) return;
            var box = _owner.TransformToVisual(_source).TransformBounds(new Rect(0, 0, ActualWidth, ActualHeight));
            box.Inflate(Spill, Spill);
            if (_picture.Viewbox != box) _picture.Viewbox = box;
        }

        protected override int VisualChildrenCount => 1;
        protected override Visual GetVisualChild(int index) => _root;
        protected override Size MeasureOverride(Size available) { _root.Measure(available); return default; }
        protected override Size ArrangeOverride(Size size)
        {
            _root.Arrange(new Rect(size));
            var corner = Math.Min(_owner.Radius, Math.Min(size.Width, size.Height) / 2);
            _root.Clip = new RectangleGeometry(new Rect(size), corner, corner);
            _lens.Shape = new System.Windows.Media.Media3D.Point4D(size.Width, size.Height, corner, Math.Min(18, Math.Max(4, size.Height / 2)));
            return size;
        }
    }
}

/// <summary>Bends the picture along the rim of a pane. Source: Shaders/Lens.hlsl.</summary>
internal sealed class LensEffect : ShaderEffect
{
    private static readonly PixelShader Shader = new() { UriSource = new Uri("pack://application:,,,/Theme/Shaders/Lens.ps") };
    public static readonly DependencyProperty InputProperty = RegisterPixelShaderSamplerProperty(nameof(Input), typeof(LensEffect), 0);
    public static readonly DependencyProperty ShapeProperty = DependencyProperty.Register(nameof(Shape), typeof(System.Windows.Media.Media3D.Point4D), typeof(LensEffect), new UIPropertyMetadata(default(System.Windows.Media.Media3D.Point4D), PixelShaderConstantCallback(0)));
    public static readonly DependencyProperty LookProperty = DependencyProperty.Register(nameof(Look), typeof(Point), typeof(LensEffect), new UIPropertyMetadata(new Point(14, 1.35), PixelShaderConstantCallback(1)));

    public LensEffect()
    {
        PixelShader = Shader;
        UpdateShaderValue(InputProperty);
        UpdateShaderValue(ShapeProperty);
        UpdateShaderValue(LookProperty);
    }

    public Brush Input { get => (Brush)GetValue(InputProperty); set => SetValue(InputProperty, value); }
    public System.Windows.Media.Media3D.Point4D Shape { get => (System.Windows.Media.Media3D.Point4D)GetValue(ShapeProperty); set => SetValue(ShapeProperty, value); }
    public Point Look { get => (Point)GetValue(LookProperty); set => SetValue(LookProperty, value); }
}
