using System.Collections.ObjectModel;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Windows;
using OwOWinDeployer.App.Services.Infra;
using OwOWinDeployer.Core.I18n;

namespace OwOWinDeployer.App.ViewModels.Tools;

/// <summary>Host for the 字符串工具 page: tabs (Base64 / URL / JSON / UUID / Hash / Password) driving a
/// swapped content area. Ported from the Flutter dev_tools module (6 tools; no Hex).</summary>
public sealed class StringToolsViewModel : LocalizedObject
{
    public Base64ToolViewModel Base64 { get; } = new();
    public UrlToolViewModel Url { get; } = new();
    public JsonToolViewModel Json { get; } = new();
    public UuidToolViewModel Uuid { get; } = new();
    public HashToolViewModel Hash { get; } = new();
    public PasswordToolViewModel Password { get; } = new();

    public string Title => Localizer.T("strtools.title");

    public StringToolsViewModel()
    {
        _current = Base64;
        ShowBase64Command = new RelayCommand(_ => Select(0));
        ShowUrlCommand = new RelayCommand(_ => Select(1));
        ShowJsonCommand = new RelayCommand(_ => Select(2));
        ShowUuidCommand = new RelayCommand(_ => Select(3));
        ShowHashCommand = new RelayCommand(_ => Select(4));
        ShowPasswordCommand = new RelayCommand(_ => Select(5));
    }

    private int _tab;
    private object _current;
    public object Current { get => _current; private set => Set(ref _current, value); }

    public bool IsBase64Tab => _tab == 0;
    public bool IsUrlTab => _tab == 1;
    public bool IsJsonTab => _tab == 2;
    public bool IsUuidTab => _tab == 3;
    public bool IsHashTab => _tab == 4;
    public bool IsPasswordTab => _tab == 5;

    public RelayCommand ShowBase64Command { get; }
    public RelayCommand ShowUrlCommand { get; }
    public RelayCommand ShowJsonCommand { get; }
    public RelayCommand ShowUuidCommand { get; }
    public RelayCommand ShowHashCommand { get; }
    public RelayCommand ShowPasswordCommand { get; }

    private void Select(int t)
    {
        _tab = t;
        Current = t switch { 1 => Url, 2 => Json, 3 => Uuid, 4 => Hash, 5 => Password, _ => (object)Base64 };
        foreach (var p in new[] { nameof(IsBase64Tab), nameof(IsUrlTab), nameof(IsJsonTab), nameof(IsUuidTab), nameof(IsHashTab), nameof(IsPasswordTab) })
            OnPropertyChanged(p);
    }

    protected override void OnCultureChanged()
    {
        base.OnCultureChanged();
        OnPropertyChanged(nameof(Title));
    }
}

/// <summary>Shared base for a string tool: input/output buffers, the status line over the result, clear and copy.
/// A failed run leaves the result empty and reports the reason in the status line, so it can't be copied as output.</summary>
public abstract class StrToolViewModel : LocalizedObject
{
    private string _input = "";
    public string InputText
    {
        get => _input;
        set { if (Set(ref _input, value)) OnPropertyChanged(nameof(InputInfo)); }
    }

    private string _output = "";
    private string? _error;
    public string OutputText => _output;
    public bool IsError => _error != null;
    public bool HasOutput => _output.Length > 0;

    /// <summary>Shown in the empty result box: what to do to get something there.</summary>
    protected abstract string HintKey { get; }
    public string EmptyTitle => Localizer.T(IsError ? "strtools.empty.failed" : "strtools.empty.title");
    public string EmptyHint => Localizer.T(IsError ? "strtools.empty.retry" : HintKey);

    public string InputInfo => Localizer.Format("strtools.status.input", InputText.Length, Encoding.UTF8.GetByteCount(InputText));

    public string Status =>
        _error != null ? _error
        : _output.Length > 0 ? Localizer.Format("strtools.status.result", _output.Length)
        : Localizer.T("strtools.status.idle");

    public RelayCommand ClearCommand { get; }
    public RelayCommand CopyCommand { get; }

    protected StrToolViewModel()
    {
        ClearCommand = new RelayCommand(_ => Clear(), _ => InputText.Length > 0 || HasOutput || IsError);
        CopyCommand = new RelayCommand(_ => CopyText(OutputText), _ => HasOutput);
    }

    protected virtual void Clear() { InputText = ""; Show(""); }

    protected void Show(string output, string? error = null)
    {
        _output = output;
        _error = error;
        OnPropertyChanged(nameof(OutputText));
        OnPropertyChanged(nameof(IsError));
        OnPropertyChanged(nameof(Status));
        OnPropertyChanged(nameof(HasOutput));
        OnPropertyChanged(nameof(EmptyTitle));
        OnPropertyChanged(nameof(EmptyHint));
        System.Windows.Input.CommandManager.InvalidateRequerySuggested();
    }

    protected void Run(Func<string> op)
    {
        try { Show(op()); }
        catch (Exception ex) { Show("", Localizer.Format("strtools.status.error", ex.Message)); }
    }

    protected override void OnCultureChanged()
    {
        base.OnCultureChanged();
        OnPropertyChanged(nameof(InputInfo));
        OnPropertyChanged(nameof(Status));
        OnPropertyChanged(nameof(EmptyTitle));
        OnPropertyChanged(nameof(EmptyHint));
    }

    internal static void CopyText(string? text)
    {
        if (string.IsNullOrEmpty(text)) return;
        try { Clipboard.SetText(text); }
        catch
        {
            Bubble.Failed(Localizer.T("common.copyFailed"), "strtools.copy");
            return;
        }
        Bubble.Done(Localizer.T("strtools.copyOk"), "strtools.copy");
    }
}

// ── Base64 ───────────────────────────────────────────────────────────────────
public sealed class Base64ToolViewModel : StrToolViewModel
{
    protected override string HintKey => "strtools.empty.base64";
    public RelayCommand EncodeCommand { get; }
    public RelayCommand DecodeCommand { get; }
    public Base64ToolViewModel()
    {
        EncodeCommand = new RelayCommand(_ => Run(() => Convert.ToBase64String(Encoding.UTF8.GetBytes(InputText))));
        DecodeCommand = new RelayCommand(_ => Run(() =>
        {
            try { return Encoding.UTF8.GetString(Convert.FromBase64String(InputText)); }
            catch (FormatException) { throw new FormatException(Localizer.T("strtools.base64.invalid")); }
        }));
    }
}

// ── URL ──────────────────────────────────────────────────────────────────────
public sealed class UrlToolViewModel : StrToolViewModel
{
    protected override string HintKey => "strtools.empty.url";
    public RelayCommand EncodeCommand { get; }
    public RelayCommand DecodeCommand { get; }
    public UrlToolViewModel()
    {
        EncodeCommand = new RelayCommand(_ => Run(() => Uri.EscapeDataString(InputText)));
        DecodeCommand = new RelayCommand(_ => Run(() => Decode(InputText)));
    }

    /// <summary>Uri.UnescapeDataString leaves what it cannot decode as it stands, which would look like success.</summary>
    private static string Decode(string text)
    {
        var strict = new UTF8Encoding(false, throwOnInvalidBytes: true);
        return Regex.Replace(text, "(%[0-9A-Fa-f]{2})+|%", m =>
        {
            if (m.Length == 1) throw new FormatException(Localizer.T("strtools.url.badPercent"));
            try { return strict.GetString(Convert.FromHexString(m.Value.Replace("%", ""))); }
            catch (DecoderFallbackException) { throw new FormatException(Localizer.T("strtools.url.badBytes")); }
        });
    }
}

// ── JSON ─────────────────────────────────────────────────────────────────────
public sealed class JsonToolViewModel : StrToolViewModel
{
    protected override string HintKey => "strtools.empty.json";
    // Relaxed escaping keeps 中文, <, & and + as typed instead of \uXXXX: the result is read and copied, not put into HTML.
    private static readonly JsonSerializerOptions Pretty = new() { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    public RelayCommand FormatCommand { get; }
    public JsonToolViewModel() => FormatCommand = new RelayCommand(_ => Run(() =>
    {
        try
        {
            using var doc = JsonDocument.Parse(InputText);
            return JsonSerializer.Serialize(doc.RootElement, Pretty);
        }
        catch (JsonException ex) { throw new FormatException(JsonProblem.Describe(InputText, ex)); }
    }));
}

/// <summary>Says where a JSON text is wrong and what to look at, in the language of the app: the messages of
/// System.Text.Json are English and count from zero, in bytes.</summary>
internal static class JsonProblem
{
    public static string Describe(string text, JsonException error)
    {
        var lines = text.Split('\n');
        var line = (int)Math.Min(error.LineNumber ?? 0, lines.Length - 1);
        var bytes = Encoding.UTF8.GetBytes(lines[line]);
        var column = Encoding.UTF8.GetCharCount(bytes, 0, (int)Math.Min(error.BytePositionInLine ?? 0, bytes.Length));
        var at = lines.Take(line).Sum(l => l.Length + 1) + column;
        return Localizer.Format("strtools.json.at", line + 1, column + 1, Localizer.T("strtools.json." + Cause(text, at)));
    }

    private static string Cause(string text, int at)
    {
        if (at >= text.TrimEnd().Length) return "unfinished";
        var before = text[..at].TrimEnd();
        var last = before.Length > 0 ? before[^1] : ' ';
        return text[at] switch
        {
            '\'' => "singleQuote",
            '/' => "comment",
            '}' or ']' when last == ',' => "trailingComma",
            '"' or '{' or '[' when last is '"' or '}' or ']' || char.IsLetterOrDigit(last) => "missingComma",
            _ when last is '{' or ',' && char.IsLetter(text[at]) => "bareName",
            _ => "other",
        };
    }
}

// ── UUID ─────────────────────────────────────────────────────────────────────
public sealed class UuidToolViewModel : LocalizedObject
{
    public ObservableCollection<string> Uuids { get; } = new();
    public RelayCommand GenerateV4Command { get; }
    public RelayCommand GenerateV1Command { get; }
    public RelayCommand ClearCommand { get; }
    public RelayCommand CopyItemCommand { get; }
    public RelayCommand CopyAllCommand { get; }

    public string Status => Uuids.Count > 0
        ? Localizer.Format("strtools.uuid.count", Uuids.Count)
        : Localizer.T("strtools.status.idle");
    public bool IsError => false;
    public bool HasOutput => Uuids.Count > 0;
    public string EmptyTitle => Localizer.T("strtools.empty.title");
    public string EmptyHint => Localizer.T("strtools.empty.uuid");

    public UuidToolViewModel()
    {
        GenerateV4Command = new RelayCommand(_ => Add(Guid.NewGuid().ToString()));
        GenerateV1Command = new RelayCommand(_ => Add(NewUuidV1()));
        ClearCommand = new RelayCommand(_ => Uuids.Clear(), _ => HasOutput);
        CopyItemCommand = new RelayCommand(p => StrToolViewModel.CopyText(p as string));
        CopyAllCommand = new RelayCommand(_ => StrToolViewModel.CopyText(string.Join(Environment.NewLine, Uuids)), _ => HasOutput);
        Uuids.CollectionChanged += (_, _) => { OnPropertyChanged(nameof(Status)); OnPropertyChanged(nameof(HasOutput)); };
    }

    protected override void OnCultureChanged()
    {
        base.OnCultureChanged();
        OnPropertyChanged(nameof(Status));
        OnPropertyChanged(nameof(EmptyTitle));
        OnPropertyChanged(nameof(EmptyHint));
    }

    private void Add(string uuid)
    {
        Uuids.Insert(0, uuid);
        while (Uuids.Count > 50) Uuids.RemoveAt(Uuids.Count - 1);
    }

    /// <summary>RFC 4122 time-based (v1) UUID: 60-bit Gregorian timestamp + 14-bit clock seq + 48-bit random node.</summary>
    private static string NewUuidV1()
    {
        var gregorian = new DateTime(1582, 10, 15, 0, 0, 0, DateTimeKind.Utc);
        long ticks = (DateTime.UtcNow - gregorian).Ticks;   // 100-ns intervals
        Span<byte> rnd = stackalloc byte[8];
        RandomNumberGenerator.Fill(rnd);
        int clockSeq = ((rnd[0] << 8) | rnd[1]) & 0x3FFF;
        var node = new byte[6];
        RandomNumberGenerator.Fill(node);
        node[0] |= 0x01;   // multicast bit → not a real MAC

        uint timeLow = (uint)(ticks & 0xFFFFFFFF);
        ushort timeMid = (ushort)((ticks >> 32) & 0xFFFF);
        ushort timeHiVer = (ushort)(((ticks >> 48) & 0x0FFF) | (1 << 12));   // version 1
        byte clockHi = (byte)(((clockSeq >> 8) & 0x3F) | 0x80);              // variant 10
        byte clockLo = (byte)(clockSeq & 0xFF);
        return $"{timeLow:x8}-{timeMid:x4}-{timeHiVer:x4}-{clockHi:x2}{clockLo:x2}-{Convert.ToHexString(node).ToLowerInvariant()}";
    }
}

// ── Hash ─────────────────────────────────────────────────────────────────────
public sealed class HashToolViewModel : StrToolViewModel
{
    protected override string HintKey => "strtools.empty.hash";
    public string[] Algorithms { get; } = { "MD5", "SHA1", "SHA256" };
    private int _algoIndex;
    public int AlgoIndex { get => _algoIndex; set => Set(ref _algoIndex, value); }

    public RelayCommand GenerateCommand { get; }
    public HashToolViewModel() => GenerateCommand = new RelayCommand(_ => Generate());

    private void Generate()
    {
        var bytes = Encoding.UTF8.GetBytes(InputText);
        byte[] hash = _algoIndex switch
        {
            1 => SHA1.HashData(bytes),
            2 => SHA256.HashData(bytes),
            _ => MD5.HashData(bytes),
        };
        Show(Convert.ToHexString(hash).ToLowerInvariant());
    }
}

// ── Password generator ───────────────────────────────────────────────────────
public sealed class PasswordToolViewModel : StrToolViewModel
{
    protected override string HintKey => "strtools.empty.password";
    private const string Upper = "ABCDEFGHIJKLMNOPQRSTUVWXYZ";
    private const string Lower = "abcdefghijklmnopqrstuvwxyz";
    private const string Digits = "0123456789";
    private const string Symbols = "!@#$%^&*()_+-=[]{}|;:,.<>?";

    private double _length = 16;
    public double Length { get => _length; set { if (Set(ref _length, value)) OnPropertyChanged(nameof(LengthText)); } }
    public string LengthText => ((int)_length).ToString();

    private bool _upper = true, _lower = true, _numbers = true, _symbols = true;
    public bool IncludeUpper { get => _upper; set => Set(ref _upper, value); }
    public bool IncludeLower { get => _lower; set => Set(ref _lower, value); }
    public bool IncludeNumbers { get => _numbers; set => Set(ref _numbers, value); }
    public bool IncludeSymbols { get => _symbols; set => Set(ref _symbols, value); }

    public RelayCommand GenerateCommand { get; }
    public PasswordToolViewModel() => GenerateCommand = new RelayCommand(_ => Generate());

    private void Generate()
    {
        var pool = new StringBuilder();
        if (_upper) pool.Append(Upper);
        if (_lower) pool.Append(Lower);
        if (_numbers) pool.Append(Digits);
        if (_symbols) pool.Append(Symbols);
        if (pool.Length == 0) { Show("", Localizer.T("strtools.password.noSet")); return; }

        var chars = pool.ToString();
        int n = (int)_length;
        var sb = new StringBuilder(n);
        for (int i = 0; i < n; i++) sb.Append(chars[RandomNumberGenerator.GetInt32(chars.Length)]);
        Show(sb.ToString());
    }

    protected override void Clear() => Show("");   // no input box; keep options
}
