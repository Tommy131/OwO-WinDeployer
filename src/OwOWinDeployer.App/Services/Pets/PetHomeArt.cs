using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;

namespace OwOWinDeployer.App.Services.Pets;

/// <summary>Something in a home that moves around a point: it sways, or turns once in so many seconds.</summary>
public sealed record PetHomeMotion(RotateTransform Turn, double Seconds, bool Spins);

/// <summary>How a home and its decorations look. The pictures are in <c>Homes/*.home.json</c>, on a field of 620 by 426 whose
/// upper left corner is at (-10, -46). <c>$name</c> is a brush of <c>shared.json</c>, <c>@tone</c> the colour of the pet.</summary>
public sealed class PetHomeArt
{
    public static readonly Rect Field = new(-10, -46, 620, 426);
    /// <summary>The middle of the room, where the pet sits or its sign stands.</summary>
    public const double Middle = 300;

    private sealed record Node(Geometry? Shape, string? Fill, string? Stroke, double Width, double Opacity, Matrix? At, Node[] Parts,
        double Sway, double Spin, Point Pivot, string? When, double Glow, string? Text, double Size);
    private sealed record Paint(Brush Light, Brush Dark);
    private sealed record SharedArt(Dictionary<string, Paint> Brushes, Dictionary<string, Node[]> Gifts);

    private static readonly Lazy<SharedArt> Common = new(ReadShared);
    private static readonly Dictionary<string, PetHomeArt> Read = new();
    private readonly Node[] _base;
    private readonly Dictionary<string, Node[]> _pieces;
    private readonly Dictionary<string, (Point At, double Size)> _gifts;
    private readonly HashSet<string> _behind;

    /// <summary>Where the feet of the pet are, and how large it is.</summary>
    public double Feet { get; }
    public double PetSize { get; }

    private PetHomeArt(string home)
    {
        using var file = Open(home + ".home.json");
        var root = file.RootElement;
        (Feet, PetSize) = (root.GetProperty("feet").GetDouble(), root.GetProperty("size").GetDouble());
        _base = Nodes(root.GetProperty("base"));
        _pieces = root.GetProperty("pieces").EnumerateObject().ToDictionary(p => p.Name, p => Nodes(p.Value));
        _behind = root.GetProperty("behind").EnumerateArray().Select(k => k.GetString()!).ToHashSet();
        _gifts = root.GetProperty("gifts").EnumerateObject().ToDictionary(p => PetHomes.GiftKey(p.Name), p => (new Point(p.Value[0].GetDouble(), p.Value[1].GetDouble()), p.Value[2].GetDouble()));
    }

    public static PetHomeArt Of(string pet)
    {
        var home = PetHomes.HomeOf(pet);
        lock (Read) return Read.TryGetValue(home, out var art) ? art : Read[home] = new(home);
    }

    /// <summary>Whether there is a picture for this decoration.</summary>
    public bool Has(string key) => _pieces.ContainsKey(key) || _gifts.ContainsKey(key) && Common.Value.Gifts.ContainsKey(key["gift-".Length..]);

    /// <param name="motions">Receives what can be set in motion.</param>
    public DrawingGroup Draw(PetDesign pet, IEnumerable<string> pieces, bool dark, ICollection<PetHomeMotion>? motions = null)
    {
        var pen = new Artist(pet.Tone, dark, motions);
        var all = new DrawingGroup();
        all.Children.Add(new GeometryDrawing(Frozen(Color.FromArgb(26, 0, 0, 0)), null, new EllipseGeometry(new Point(Middle, 365), 262, 11)));
        pen.Add(all, _base);
        foreach (var key in pieces.Where(Has).OrderBy(k => !_behind.Contains(k))) pen.Add(all, Part(key));
        return all;
    }

    /// <summary>One decoration alone.</summary>
    public DrawingGroup DrawPiece(PetDesign pet, string key, bool dark)
    {
        var alone = new DrawingGroup();
        if (Has(key)) new Artist(pet.Tone, dark, null) { Glows = false }.Add(alone, Part(key));
        return alone;
    }

    private Node[] Part(string key)
    {
        if (_pieces.TryGetValue(key, out var own)) return own;
        var (at, size) = _gifts[key];
        return [new Node(null, null, null, 0, 1, new Matrix(size, 0, 0, size, at.X, at.Y), Common.Value.Gifts[key["gift-".Length..]], 0, 0, default, null, 0, null, 0)];
    }

    // ── drawing ──
    private sealed class Artist(Color tone, bool dark, ICollection<PetHomeMotion>? motions)
    {
        public bool Glows { get; init; } = true;

        public void Add(DrawingGroup to, Node[] nodes)
        {
            foreach (var node in nodes)
            {
                if (node.When != null && node.When == "night" != dark) continue;
                if (node.Glow > 0) { if (Glows) to.Children.Add(Glow(node)); continue; }
                if (node.Text != null) { to.Children.Add(Label(node)); continue; }
                var drawn = node.Shape is { } shape
                    ? new GeometryDrawing(node.Fill is { } fill ? Brush(fill) : null, node.Stroke is { } stroke
                        ? new Pen(Brush(stroke), node.Width) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round } : null, shape)
                    : (Drawing)Group(node);
                if (node.Shape == null || node.At == null && node.Opacity >= 1) { to.Children.Add(drawn); continue; }
                to.Children.Add(new DrawingGroup { Children = { drawn }, Opacity = node.Opacity, Transform = node.At is { } at ? new MatrixTransform(at) : null });
            }
        }

        private DrawingGroup Group(Node node)
        {
            var group = new DrawingGroup();
            Add(group, node.Parts);
            var moves = new TransformGroup();
            if (motions != null && (node.Sway > 0 || node.Spin > 0))
            {
                var turn = new RotateTransform(0, node.Pivot.X, node.Pivot.Y);
                moves.Children.Add(turn);
                motions.Add(new(turn, node.Spin > 0 ? node.Spin : node.Sway, node.Spin > 0));
            }
            if (node.At is { } at) moves.Children.Add(new MatrixTransform(at));
            if (moves.Children.Count > 0) group.Transform = moves;
            return group;
        }

        private GeometryDrawing Glow(Node node)
        {
            var color = Parse(node.Fill!);
            Color Faded(double share) => Color.FromArgb((byte)(255 * (dark ? 0.55 : 0.28) * share), color.R, color.G, color.B);
            var light = new RadialGradientBrush(new GradientStopCollection { new(Faded(1), 0), new(Faded(0.9), 0.5), new(Faded(0), 1) });
            light.Freeze();
            return new GeometryDrawing(light, null, new EllipseGeometry(node.Pivot, node.Glow + 9, node.Glow + 9));
        }

        /// <summary>The only words in a home are on the sign of the cat.</summary>
        private GeometryDrawing Label(Node node)
        {
            const double room = 62;
            var text = new FormattedText(OwOWinDeployer.Core.I18n.Localizer.T("pets.home." + node.Text), CultureInfo.CurrentUICulture, FlowDirection.LeftToRight,
                new Typeface(SystemFonts.MessageFontFamily, FontStyles.Normal, FontWeights.Bold, FontStretches.Normal), node.Size, Brushes.Black, 1);
            if (text.Width > room) text.SetFontSize(node.Size * room / text.Width);
            // The baseline is given for the full size; smaller words stay in the middle of the sign.
            var middle = node.Pivot.Y - node.Size * 0.36;
            return new GeometryDrawing(Brush(node.Fill!), null, text.BuildGeometry(new Point(node.Pivot.X - text.Width / 2, middle - text.Height / 2)));
        }

        private Brush Brush(string name) => name[0] switch
        {
            '$' => Common.Value.Brushes[name[1..]] is var paint && dark ? paint.Dark : Common.Value.Brushes[name[1..]].Light,
            '@' => Frozen(name switch { "@light" => Mix(tone, Colors.White, 0.5), "@dark" => Mix(tone, Color.FromRgb(38, 26, 20), 0.34), _ => tone }),
            _ => Frozen(Parse(name)),
        };
    }

    private static Color Mix(Color a, Color b, double share) => Color.FromRgb((byte)(a.R + (b.R - a.R) * share), (byte)(a.G + (b.G - a.G) * share), (byte)(a.B + (b.B - a.B) * share));
    private static Color Parse(string color) => (Color)ColorConverter.ConvertFromString(color);
    private static Brush Frozen(Color color) { var brush = new SolidColorBrush(color); brush.Freeze(); return brush; }

    // ── reading ──
    private static JsonDocument Open(string name)
    {
        using var stream = typeof(PetHomeArt).Assembly.GetManifestResourceStream("Homes." + name) ?? throw new FileNotFoundException(name);
        return JsonDocument.Parse(stream);
    }

    private static SharedArt ReadShared()
    {
        using var file = Open("shared.json");
        var brushes = file.RootElement.GetProperty("brushes").EnumerateObject().ToDictionary(b => b.Name, b =>
        {
            var light = Gradient(b.Value, b.Value.GetProperty("stops"));
            return new Paint(light, b.Value.TryGetProperty("dark", out var dark) ? Gradient(b.Value, dark) : light);
        });
        return new(brushes, file.RootElement.GetProperty("gifts").EnumerateObject().ToDictionary(g => g.Name, g => Nodes(g.Value)));
    }

    private static Brush Gradient(JsonElement at, JsonElement stops)
    {
        var colours = new GradientStopCollection(stops.EnumerateArray().Select(s => new GradientStop(Parse(s[1].GetString()!), s[0].GetDouble())));
        Brush brush;
        if (at.TryGetProperty("round", out var round))
        {
            var centre = new Point(round[0].GetDouble(), round[1].GetDouble());
            brush = new RadialGradientBrush(colours) { Center = centre, GradientOrigin = centre, RadiusX = round[2].GetDouble(), RadiusY = round[2].GetDouble() };
        }
        else
        {
            var line = at.GetProperty("line");
            brush = new LinearGradientBrush(colours, new Point(line[0].GetDouble(), line[1].GetDouble()), new Point(line[2].GetDouble(), line[3].GetDouble()));
        }
        brush.Freeze();
        return brush;
    }

    private static Node[] Nodes(JsonElement list) => list.EnumerateArray().Select(n =>
    {
        double Number(string name, double other = 0) => n.TryGetProperty(name, out var v) ? v.GetDouble() : other;
        string? Text(string name) => n.TryGetProperty(name, out var v) ? v.GetString() : null;
        Geometry? shape = null;
        if (Text("d") is { } d) { shape = Geometry.Parse(d); shape.Freeze(); }
        var glow = n.TryGetProperty("glow", out var g) ? g : default;
        var pivot = glow.ValueKind == JsonValueKind.Array ? new Point(glow[0].GetDouble(), glow[1].GetDouble())
            : n.TryGetProperty("at", out var at) ? new Point(at[0].GetDouble(), at[1].GetDouble()) : default;
        Matrix? moved = n.TryGetProperty("m", out var m) ? new Matrix(m[0].GetDouble(), m[1].GetDouble(), m[2].GetDouble(), m[3].GetDouble(), m[4].GetDouble(), m[5].GetDouble()) : null;
        return new Node(shape, Text("f"), Text("s"), Number("w"), Number("o", 1), moved, n.TryGetProperty("c", out var parts) ? Nodes(parts) : [],
            Number("sway"), Number("spin"), pivot, Text("when"), glow.ValueKind == JsonValueKind.Array ? glow[2].GetDouble() : 0, Text("text"), Number("size"));
    }).ToArray();
}
