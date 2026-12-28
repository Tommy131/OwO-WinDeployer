using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
using OwOWinDeployer.Core.I18n;

namespace OwOWinDeployer.App.Services.Pets;

/// <summary>A pet file that cannot be used, with a message for the person who made or picked it.</summary>
public sealed class PetDesignException(string reason, params object[] details) : Exception
{
    public string Reason { get; } = reason;
    public override string Message => Localizer.Format("pets.err." + Reason, details);
}

/// <summary>How a pet leaves when the program closes. The names in a file are the same in camel case; <c>Asleep</c> is for the night.</summary>
public enum Farewell { Wave, Nightcap, Loop, Drift, Hoard, Aloof, Asleep }

/// <summary>One stroke or area of the drawing.</summary>
public sealed record PetShape(Geometry Outline, Brush? Fill, Brush? Stroke, double Width);

/// <summary>How a pet behaves, compared with an average one: 1 is average, 0.5 half as much, 2 twice as much.</summary>
/// <param name="Chatty">How often it says something by itself.</param>
/// <param name="Playful">How often it finds something to do, and how wildly it dances.</param>
/// <param name="Sleepy">How readily and how long it naps.</param>
/// <param name="Patience">How many clicks it takes before it gets angry.</param>
/// <param name="Appetite">How soon it is hungry again.</param>
public sealed record PetTemper(double Chatty = 1, double Playful = 1, double Sleepy = 1, double Patience = 1, double Appetite = 1);

/// <summary>What the app moves on its own. The names in a file are the same in camel case.</summary>
public enum PetPart { Tail, Foot, Ear, Body, Eyes, Pupils, EyesClosed, EyesHappy, Brows, Cheeks, MouthOpen, Mouth, MouthSad, Front }

/// <summary>A pet as data: vector shapes, colours and lines, read from a <c>.pet.json</c> file. A file holds nothing
/// that can run, and everything in it is limited in size, because it may come from a stranger. The format is described
/// for authors in <c>docs/wiki/Desktop-Pet.md</c>.</summary>
public sealed class PetDesign
{
    public const int Format = 1, MaxFileBytes = 128 * 1024;
    private const int MaxShapes = 160, MaxPathLength = 6000, MaxLinesPerGroup = 20, MaxLineLength = 80, MaxNameLength = 40, MaxAboutLength = 60;
    /// <summary>The drawing itself is 220 × 176; a crest or a tail may stick out this far.</summary>
    private static readonly Rect Allowed = new(-30, -40, 280, 240);
    public static readonly Regex IdPattern = new("^[a-z0-9][a-z0-9-]{1,30}[a-z0-9]$");
    private static readonly string[] Languages = { "zh", "en", "de" };

    /// <summary>The occasions a pet can speak on; the common lines are in the language files as <c>pet.say.*</c>.</summary>
    public static readonly string[] Occasions =
    {
        "hello", "giggle", "annoyed", "dizzy", "wake", "busy", "forgive", "night", "bedtime", "caps", "spin", "bored", "dream", "leave", "trip", "found", "back", "music", "musichappy", "musicwild", "musiccalm", "musictender", "musicsad", "musicover",
        "lifted", "landed", "meal", "treat", "yuck", "full", "drink", "stroked", "hungry", "thirsty", "glum", "whee", "fast", "bye", "quotalow", "quotagone", "quotaback", "gotobed", "woken", "faint", "song",
        "carryLift", "carryEdge", "carryThrough", "carryDrop", "sendGo", "sendArrive", "callHurry", "callHome", "carryAgain", "wayClosed",
    };

    /// <summary>What it can do when bored; a pet may like some of them more.</summary>
    public static readonly string[] Antics = { "lookAround", "yawn", "stretch", "hum", "dance" };

    /// <summary>What it can write about in its diary; the common texts are in the language files as <c>pets.diary.*</c>.
    /// A <c>{0}</c> becomes the snack, the number of days, the typing speed or the song.</summary>
    public static readonly string[] DiaryTopics =
    {
        "met", "firstLift", "firstStroke", "firstDrink", "loves", "dislikes", "firstTry", "mealGood", "boredOfFood", "missedFav", "bondKnown", "bondClose", "bondTrusting", "bondInseparable", "days", "levelUp", "woken",
        "thoughtHungry", "thoughtThirsty", "thoughtGlum", "thoughtHappy", "thoughtFine", "thoughtResting",
        "hungry", "thirsty", "glum", "annoyed", "stuffed", "dizzy", "ride", "typing", "dream", "outing",
        "petted", "greeted", "carried", "drank", "fainted", "musing", "incident", "song", "homePiece",
        "crossCarried", "crossSent", "crossCalled", "crossFirst", "crossMany",
        "thoughtCarried", "thoughtLeaving", "thoughtNewDesk", "thoughtMissing",
    };
    private const int MaxDiaryLength = 200, MaxHabitLength = 160, MaxDiaryVariants = 12;
    private readonly Dictionary<(string Topic, string Language), IReadOnlyList<string>> _diary = new();

    private readonly Dictionary<string, string> _name = new(), _about = new();
    private readonly Dictionary<PetPart, IReadOnlyList<PetShape>> _parts = new();
    private readonly Dictionary<(string Occasion, string Language), IReadOnlyList<string>> _lines = new();
    internal PetSouvenir[]? CallHomeItems { get; private set; }
    private int _shapes;

    public string Id { get; private set; } = "";
    public string Author { get; private set; } = "";
    public string Version { get; private set; } = "";
    public string License { get; private set; } = "";
    public string Name => InLanguage(_name);
    /// <summary>Its character in a few words; may be empty.</summary>
    public string About => _about.Count == 0 ? "" : InLanguage(_about);
    public PetTemper Temper { get; private set; } = new();
    /// <summary>Some of <see cref="Antics"/>.</summary>
    public IReadOnlyList<string> Likes { get; private set; } = Array.Empty<string>();
    /// <summary>What it eats, as an animal of its kind would. The first one stands for food in general.</summary>
    public IReadOnlyList<Snack> Menu { get; private set; } = Snacks.Common;
    private readonly Dictionary<string, string> _habit = new();
    /// <summary>What to know about feeding it; may be empty.</summary>
    public string Habit => _habit.Count == 0 ? "" : InLanguage(_habit);
    private readonly HashSet<Snack> _loves = new(), _dislikes = new();
    private bool _hasTastes;
    /// <summary>What it thinks of a snack on its menu. A pet whose file does not say has a favourite all the same, always the same one.</summary>
    public Taste TasteOf(Snack snack)
    {
        if (_hasTastes) return _loves.Contains(snack) ? Taste.Loved : _dislikes.Contains(snack) ? Taste.Disliked : Taste.Fine;
        var number = Id.Aggregate(0, (sum, c) => (sum * 31 + c) & 0xFFFFFF);
        var loved = number % Menu.Count;
        var disliked = (loved + 1 + number / 7 % (Menu.Count - 1)) % Menu.Count;
        return snack == Menu[loved] ? Taste.Loved : snack == Menu[disliked] ? Taste.Disliked : Taste.Fine;
    }
    /// <summary>Has wings that carry it; otherwise it jumps and runs when it goes out.</summary>
    public bool Flies { get; private set; }
    /// <summary>How it says goodbye.</summary>
    public Farewell Farewell { get; private set; }
    internal PetCrosses Crosses { get; private set; }
    /// <summary>What a file can choose from.</summary>
    public static readonly Farewell[] Farewells = { Farewell.Wave, Farewell.Nightcap, Farewell.Loop, Farewell.Drift, Farewell.Hoard, Farewell.Aloof };
    /// <summary>The text it was read from, for saving a copy.</summary>
    public string Source { get; private init; } = "";

    // ── what the app draws itself ──
    public Point LeftEye { get; private set; }
    public Point RightEye => Mirror(LeftEye);
    /// <summary>Diameter.</summary>
    public double EyeSize { get; private set; }
    /// <summary>How far the pupils move.</summary>
    public double Look { get; private set; }
    public Brush LidFill { get; private set; } = Brushes.Transparent;
    /// <summary>Closed and laughing eyes.</summary>
    public Brush EyeLine { get; private set; } = Brushes.Transparent;
    /// <summary>Dizzy eyes and frowning brows.</summary>
    public Brush EyeDark { get; private set; } = Brushes.Transparent;
    public Brush ArmFill { get; private set; } = Brushes.Transparent;
    public Brush ArmStroke { get; private set; } = Brushes.Transparent;
    public Brush? HandFill { get; private set; }
    /// <summary>Bars across the arm, like on the wings of a budgie.</summary>
    public Brush? ArmMarks { get; private set; }
    /// <summary>The middle of the left shoulder; the arms of a small pet are closer together.</summary>
    public Point Shoulder { get; private set; }
    /// <summary>The ends of a shoulder: the outer one, and the one next to the chest.</summary>
    public (Point Outer, Point Inner) LeftShoulder => (Shoulder - new Vector(ArmWidth * 0.63, 0), Shoulder + new Vector(ArmWidth * 0.63, 0));
    public (Point Outer, Point Inner) RightShoulder => (Mirror(LeftShoulder.Outer), Mirror(LeftShoulder.Inner));
    /// <summary>Where the left hand is while the pet stands around.</summary>
    public Point HandRest { get; private set; }
    public double ArmWidth { get; private set; }
    public double ArmBulge { get; private set; }
    /// <summary>Where headphones sit: the top of the head, and the ear on the left.</summary>
    public double HeadTop { get; private set; }
    public Point HeadSide { get; private set; }
    public Point TailPivot { get; private set; }
    public double TailSwing { get; private set; }
    public Point EarPivot { get; private set; }
    public double EarSwing { get; private set; }

    public IReadOnlyList<PetShape> this[PetPart part] => _parts.GetValueOrDefault(part) ?? Array.Empty<PetShape>();
    public bool Has(PetPart part) => _parts.ContainsKey(part);
    /// <summary>Where food goes in.</summary>
    public Point MouthAt => this[PetPart.Mouth].Concat(this[PetPart.MouthOpen]).Select(s => s.Outline.Bounds).Where(b => !b.IsEmpty).Select(b => (double?)(b.Top + b.Height / 2)).FirstOrDefault() is { } y ? new Point(110, y) : new Point(110, 90);

    /// <summary>The pet's own lines for an occasion, in the current language or else in English.</summary>
    public IReadOnlyList<string> Lines(string occasion)
        => _lines.GetValueOrDefault((occasion, Localizer.Current)) ?? _lines.GetValueOrDefault((occasion, "en")) ?? Array.Empty<string>();

    /// <summary>What it writes about this, in its own words if its file has any.</summary>
    public string Diary(string topic, string detail = "", int variant = 0)
    {
        var pool = DiaryPool(topic);
        if (pool.Count == 0) return "";
        var picked = pool[(variant % pool.Count + pool.Count) % pool.Count];
        // Not a format string: the text may come from a stranger.
        var text = picked.Replace("{0}", detail);
        return text.Length == 0 ? "" : char.ToUpper(text[0]) + text[1..];   // a snack may begin the sentence
    }

    public int DiaryVariantCount(string topic) => DiaryPool(topic).Count;

    private IReadOnlyList<string> DiaryPool(string topic)
    {
        var own = _diary.GetValueOrDefault((topic, Localizer.Current)) ?? _diary.GetValueOrDefault((topic, "en"));
        var pool = new List<string>();
        if (own is { Count: > 0 })
        {
            if (topic.StartsWith("cross", StringComparison.Ordinal) || PetCrossingWords.Thoughts.Contains(topic)) return own;
            pool.AddRange(own);
        }
        else if (Localizer.Has("pets.diary." + topic)) pool.Add(Localizer.T("pets.diary." + topic));

        if (pool.Count < 5)
            for (var i = 2; i <= 30; i++)
                if (Localizer.Has($"pets.diary.{topic}.{i}"))
                    pool.Add(Localizer.T($"pets.diary.{topic}.{i}"));
        return pool;
    }

    /// <summary>The colour it is known by: that of its body.</summary>
    public Color Tone => this[PetPart.Body].Select(s => s.Fill).OfType<SolidColorBrush>().FirstOrDefault()?.Color ?? (ArmFill as SolidColorBrush)?.Color ?? Colors.Gray;

    /// <summary>Whether nothing falls back to another language; the built-in pets speak all three.</summary>
    public bool Speaks(string language) => _name.ContainsKey(language) && (_about.Count == 0 || _about.ContainsKey(language)) && _lines.Keys.GroupBy(k => k.Occasion).All(g => g.Any(k => k.Language == language));

    public static Point Mirror(Point p) => new(220 - p.X, p.Y);

    // ── reading ──────────────────────────────────────────────────────────────
    public static PetDesign Load(string file)
    {
        if (new FileInfo(file).Length > MaxFileBytes) throw new PetDesignException("tooBig", MaxFileBytes / 1024);
        return Parse(File.ReadAllText(file, Encoding.UTF8));
    }

    public static PetDesign Parse(string json)
    {
        if (Encoding.UTF8.GetByteCount(json) > MaxFileBytes) throw new PetDesignException("tooBig", MaxFileBytes / 1024);
        JsonDocument document;
        try { document = JsonDocument.Parse(json, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true, MaxDepth = 16 }); }
        catch (JsonException e) { throw new PetDesignException("json", (e.LineNumber ?? 0) + 1); }
        using (document)
        {
            var design = new PetDesign { Source = json };
            design.Read(document.RootElement);
            return design;
        }
    }

    private void Read(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object) throw new PetDesignException("json", 1);
        if (Number(root, "format", "format", 1, 1000) > Format) throw new PetDesignException("format");
        Id = Words(root, "id", "id", 32) ?? throw Missing("id");
        if (!IdPattern.IsMatch(Id)) throw new PetDesignException("id");
        Author = Words(root, "author", "author", MaxNameLength) ?? "";
        Version = Words(root, "version", "version", 20) ?? "";
        License = Words(root, "license", "license", MaxNameLength) ?? "";
        if (root.TryGetProperty("flies", out var flies)) Flies = flies.ValueKind is JsonValueKind.True or JsonValueKind.False ? flies.GetBoolean() : throw Wrong("flies");
        Crosses = (root.TryGetProperty("crosses", out var crossing) && crossing.ValueKind == JsonValueKind.String
            ? crossing.GetString() : null) switch
        {
            "fly" => PetCrosses.Fly, "dig" => PetCrosses.Dig, "climb" => PetCrosses.Climb, "run" => PetCrosses.Run,
            _ => Flies ? PetCrosses.Fly : PetCrosses.Run,
        };
        if (Words(root, "farewell", "farewell", MaxNameLength) is { } leaves)
            Farewell = Farewells.Where(w => JsonNamingPolicy.CamelCase.ConvertName(w.ToString()) == leaves).Select(w => (Farewell?)w).FirstOrDefault() ?? throw Wrong("farewell");
        ReadNames(root);
        ReadTemper(root);
        ReadMenu(root);
        ReadTastes(root);

        var eyes = Object(root, "eyes") ?? throw Missing("eyes");
        LeftEye = Place(eyes, "left", "eyes.left") ?? throw Missing("eyes.left");
        EyeSize = Number(eyes, "size", "eyes.size", 6, 90);
        Look = Number(eyes, "look", "eyes.look", 0, 20, 5);
        LidFill = Colour(eyes, "lid", "eyes.lid") ?? throw Missing("eyes.lid");
        EyeDark = Colour(eyes, "dark", "eyes.dark") ?? throw Missing("eyes.dark");
        EyeLine = Colour(eyes, "line", "eyes.line") ?? EyeDark;

        var arm = Object(root, "arm") ?? throw Missing("arm");
        ArmFill = Colour(arm, "fill", "arm.fill") ?? throw Missing("arm.fill");
        ArmStroke = Colour(arm, "stroke", "arm.stroke") ?? Brushes.White;
        HandFill = Colour(arm, "hand", "arm.hand");
        ArmMarks = Colour(arm, "marks", "arm.marks");
        Shoulder = Place(arm, "shoulder", "arm.shoulder") ?? new Point(56, 106);
        HandRest = Place(arm, "rest", "arm.rest") ?? new Point(44, 142);
        ArmWidth = Number(arm, "width", "arm.width", 8, 30, 19);
        ArmBulge = Number(arm, "bulge", "arm.bulge", 0, 1.5, 1);

        var head = Object(root, "head");
        HeadTop = head is { } h ? Number(h, "top", "head.top", -20, 100, 18) : 18;
        HeadSide = (head is { } s ? Place(s, "side", "head.side") : null) ?? new Point(50, 68);

        ReadParts(Object(root, "parts") ?? throw Missing("parts"));
        ReadLines(root);
        if (root.TryGetProperty("callHomeItems", out var items))
        {
            if (items.ValueKind != JsonValueKind.Array || items.GetArrayLength() > MaxLinesPerGroup
                || _lines.Where(p => p.Key.Occasion == "callHome").Any(p => p.Value.Count != items.GetArrayLength())
                || !_lines.Keys.Any(k => k.Occasion == "callHome")) throw Wrong("callHomeItems");
            CallHomeItems = items.EnumerateArray().Select(item => item.ValueKind == JsonValueKind.Null ? PetSouvenir.None :
                item.ValueKind == JsonValueKind.String ? item.GetString() switch
                {
                    "button" => PetSouvenir.Button, "leaf" => PetSouvenir.Leaf, "crumb" => PetSouvenir.Crumb, _ => throw Wrong("callHomeItems"),
                } : throw Wrong("callHomeItems")).ToArray();
        }
        ReadDiary(root);
    }

    private void ReadNames(JsonElement root)
    {
        if (Object(root, "name") is { } names)
            foreach (var language in Languages)
                if (Words(names, language, "name." + language, MaxNameLength) is { } name) _name[language] = name;
        if (_name.Count == 0) throw Missing("name");
    }

    private void ReadTemper(JsonElement root)
    {
        if (Object(root, "about") is { } about)
            foreach (var language in Languages)
                if (Words(about, language, "about." + language, MaxAboutLength) is { } words) _about[language] = words;
        if (Object(root, "temper") is not { } temper) return;
        double Much(string name) => Number(temper, name, "temper." + name, 0.5, 2, 1);
        Temper = new PetTemper(Much("chatty"), Much("playful"), Much("sleepy"), Much("patience"), Much("appetite"));
        if (!temper.TryGetProperty("likes", out var likes)) return;
        if (likes.ValueKind != JsonValueKind.Array || likes.GetArrayLength() > Antics.Length) throw Wrong("temper.likes");
        Likes = likes.EnumerateArray().Select(l => Text(l, "temper.likes", MaxNameLength)).Select(l => Antics.Contains(l) ? l : throw Wrong("temper.likes")).ToList();
    }

    private void ReadTastes(JsonElement root)
    {
        if (Object(root, "tastes") is not { } tastes) return;
        _hasTastes = true;
        Read("loves", _loves);
        Read("dislikes", _dislikes);
        if (_loves.Overlaps(_dislikes)) throw Wrong("tastes");

        void Read(string name, HashSet<Snack> into)
        {
            if (tastes.TryGetProperty(name, out var list)) into.UnionWith(Food(list, "tastes." + name));
            if (!into.IsSubsetOf(Menu)) throw Wrong("tastes." + name);
        }
    }

    private void ReadMenu(JsonElement root)
    {
        if (Object(root, "habit") is { } habit)
            foreach (var language in Languages)
                if (Words(habit, language, "habit." + language, MaxHabitLength) is { } words) _habit[language] = words;
        if (!root.TryGetProperty("menu", out var list)) return;
        Menu = Food(list, "menu");
        if (Menu.Count is < Snacks.FewestOnMenu or > Snacks.MostOnMenu || Menu.Distinct().Count() < Menu.Count) throw Wrong("menu");
    }

    private static readonly Dictionary<string, Snack> FoodNames = Snacks.Food.ToDictionary(s => JsonNamingPolicy.CamelCase.ConvertName(s.ToString()));

    private static List<Snack> Food(JsonElement list, string where)
    {
        if (list.ValueKind != JsonValueKind.Array || list.GetArrayLength() > FoodNames.Count) throw Wrong(where);
        return list.EnumerateArray().Select(item => FoodNames.TryGetValue(Text(item, where, MaxNameLength), out var snack) ? snack : throw Wrong(where)).ToList();
    }

    private void ReadParts(JsonElement parts)
    {
        foreach (var property in parts.EnumerateObject())
        {
            var where = "parts." + property.Name;
            // Numbers and different spellings also pass TryParse, so compare with the name an author has to write.
            if (!Enum.TryParse<PetPart>(property.Name, true, out var part) || JsonNamingPolicy.CamelCase.ConvertName(part.ToString()) != property.Name) throw new PetDesignException("unknownPart", property.Name);
            var shapes = property.Value;
            if (part is PetPart.Tail or PetPart.Ear)
            {
                // These two turn around a point, so they are objects instead of plain lists.
                if (shapes.ValueKind != JsonValueKind.Object) throw Wrong(where);
                var pivot = Place(shapes, "pivot", where + ".pivot") ?? throw Missing(where + ".pivot");
                var swing = Number(shapes, "swing", where + ".swing", 0, 45, 8);
                if (part == PetPart.Tail) (TailPivot, TailSwing) = (pivot, swing); else (EarPivot, EarSwing) = (pivot, swing);
                shapes = shapes.TryGetProperty("shapes", out var inner) ? inner : throw Missing(where + ".shapes");
            }
            if (shapes.ValueKind != JsonValueKind.Array) throw Wrong(where);
            var list = new List<PetShape>();
            foreach (var shape in shapes.EnumerateArray()) ReadShape(shape, $"{where}[{list.Count}]", list);
            _parts[part] = list;
        }
        foreach (var needed in new[] { PetPart.Body, PetPart.Pupils })
            if (this[needed].Count == 0) throw Missing("parts." + JsonNamingPolicy.CamelCase.ConvertName(needed.ToString()));
    }

    private void ReadShape(JsonElement shape, string where, List<PetShape> list)
    {
        if (shape.ValueKind != JsonValueKind.Object) throw Wrong(where);
        if (++_shapes > MaxShapes) throw new PetDesignException("tooMany", MaxShapes);
        var fill = Colour(shape, "fill", where + ".fill");
        var stroke = Colour(shape, "stroke", where + ".stroke");
        var width = Number(shape, "width", where + ".width", 0, 30, stroke == null ? 0 : 3);
        var outline = Outline(shape, where);
        var bounds = outline.Bounds;
        bounds.Inflate(width / 2, width / 2);
        if (bounds.IsEmpty || !Allowed.Contains(bounds)) throw new PetDesignException("outside", where);
        list.Add(new PetShape(outline, fill, stroke, width));
        if (!shape.TryGetProperty("mirror", out var mirror) || mirror.ValueKind != JsonValueKind.True) return;
        var other = outline.Clone();
        other.Transform = new MatrixTransform(-1, 0, 0, 1, 220, 0);
        other.Freeze();
        list.Add(new PetShape(other, fill, stroke, width));
    }

    private static Geometry Outline(JsonElement shape, string where)
    {
        Geometry outline;
        if (shape.TryGetProperty("oval", out var oval))
        {
            // centre x, centre y, width, height
            var n = Numbers(oval, 4, where + ".oval");
            outline = new EllipseGeometry(new Point(n[0], n[1]), Math.Abs(n[2]) / 2, Math.Abs(n[3]) / 2);
        }
        else
        {
            if (!shape.TryGetProperty("path", out var path) || path.ValueKind != JsonValueKind.String) throw Missing(where + ".path");
            var data = path.GetString()!;
            if (data.Length > MaxPathLength) throw new PetDesignException("path", where);
            try { outline = Geometry.Parse(data); }
            catch (Exception e) when (e is FormatException or InvalidOperationException or OverflowException or ArgumentException) { throw new PetDesignException("path", where); }
        }
        outline.Freeze();
        return outline;
    }

    private void ReadLines(JsonElement root)
    {
        if (Object(root, "lines") is not { } lines) return;
        foreach (var occasion in lines.EnumerateObject())
        {
            var where = "lines." + occasion.Name;
            if (!Occasions.Contains(occasion.Name)) throw new PetDesignException("unknownLines", occasion.Name);
            if (occasion.Value.ValueKind != JsonValueKind.Object) throw Wrong(where);
            foreach (var language in Languages)
            {
                if (!occasion.Value.TryGetProperty(language, out var said)) continue;
                if (said.ValueKind != JsonValueKind.Array || said.GetArrayLength() > MaxLinesPerGroup) throw Wrong($"{where}.{language}");
                var list = said.EnumerateArray().Select(l => Text(l, $"{where}.{language}", MaxLineLength)).ToList();
                if (list.Count > 0) _lines[(occasion.Name, language)] = list;
            }
        }
    }

    private void ReadDiary(JsonElement root)
    {
        if (Object(root, "diary") is not { } diary) return;
        foreach (var topic in diary.EnumerateObject())
        {
            var where = "diary." + topic.Name;
            if (!DiaryTopics.Contains(topic.Name) || topic.Value.ValueKind != JsonValueKind.Object) throw Wrong(where);
            foreach (var language in Languages)
            {
                if (!topic.Value.TryGetProperty(language, out var val)) continue;
                var path = $"{where}.{language}";
                if (val.ValueKind == JsonValueKind.String)
                {
                    _diary[(topic.Name, language)] = new[] { Text(val, path, MaxDiaryLength) };
                }
                else if (val.ValueKind == JsonValueKind.Array && val.GetArrayLength() <= MaxDiaryVariants)
                {
                    var list = val.EnumerateArray().Select(e => Text(e, path, MaxDiaryLength)).ToList();
                    if (list.Count > 0) _diary[(topic.Name, language)] = list;
                }
                else throw Wrong(path);
            }
        }
    }

    // ── values ───────────────────────────────────────────────────────────────
    private static PetDesignException Missing(string where) => new("missing", where);
    private static PetDesignException Wrong(string where) => new("value", where);

    private static JsonElement? Object(JsonElement from, string name)
        => !from.TryGetProperty(name, out var value) ? null : value.ValueKind == JsonValueKind.Object ? value : throw Wrong(name);

    private static string? Words(JsonElement from, string name, string where, int longest) => from.TryGetProperty(name, out var value) ? Text(value, where, longest) : null;

    private static string Text(JsonElement value, string where, int longest)
    {
        if (value.ValueKind != JsonValueKind.String) throw Wrong(where);
        var text = value.GetString()!.Trim();
        if (text.Length == 0 || text.Length > longest || text.Any(char.IsControl)) throw Wrong(where);
        return text;
    }

    private static double Number(JsonElement from, string name, string where, double least, double most, double? otherwise = null)
    {
        if (!from.TryGetProperty(name, out var value)) return otherwise ?? throw Missing(where);
        if (value.ValueKind != JsonValueKind.Number || !value.TryGetDouble(out var number) || number < least || number > most) throw Wrong(where);
        return number;
    }

    private static double[] Numbers(JsonElement value, int count, string where)
    {
        if (value.ValueKind != JsonValueKind.Array || value.GetArrayLength() != count) throw Wrong(where);
        return value.EnumerateArray().Select(n => n.ValueKind == JsonValueKind.Number && n.TryGetDouble(out var d) && Math.Abs(d) < 1000 ? d : throw Wrong(where)).ToArray();
    }

    private static Point? Place(JsonElement from, string name, string where)
        => from.TryGetProperty(name, out var value) && Numbers(value, 2, where) is var n ? new Point(n[0], n[1]) : null;

    private static Brush? Colour(JsonElement from, string name, string where)
    {
        if (!from.TryGetProperty(name, out var value)) return null;
        var hex = value.ValueKind == JsonValueKind.String ? value.GetString()! : "";
        // #RRGGBB, or #AARRGGBB for something see-through.
        if (!Regex.IsMatch(hex, "^#([0-9a-fA-F]{6}|[0-9a-fA-F]{8})$")) throw new PetDesignException("color", where);
        var argb = uint.Parse(hex.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture) | (hex.Length == 7 ? 0xFF000000u : 0);
        var brush = new SolidColorBrush(Color.FromArgb((byte)(argb >> 24), (byte)(argb >> 16), (byte)(argb >> 8), (byte)argb));
        brush.Freeze();
        return brush;
    }

    private static string InLanguage(Dictionary<string, string> texts)
        => texts.GetValueOrDefault(Localizer.Current) ?? texts.GetValueOrDefault("en") ?? texts.Values.First();
}
