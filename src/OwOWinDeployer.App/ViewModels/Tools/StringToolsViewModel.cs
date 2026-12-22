using System.Collections.ObjectModel;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Windows;
using OwOWinDeployer.App.Services.Infra;
using OwOWinDeployer.Core.I18n;

namespace OwOWinDeployer.App.ViewModels.Tools;

/// <summary>Host for the 字符串工具 page: a left sub-nav (Base64 / URL / JSON / UUID / Hash / Password) driving a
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
    public string Subtitle => Localizer.T("strtools.subtitle");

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
        OnPropertyChanged(nameof(Subtitle));
    }
}

/// <summary>Shared base for a string tool: input/output text buffers, clear, and copy-to-clipboard (with a toast).</summary>
public abstract class StrToolViewModel : LocalizedObject
{
    private string _input = "";
    public string InputText { get => _input; set => Set(ref _input, value); }

    private string _output = "";
    public string OutputText { get => _output; protected set => Set(ref _output, value); }

    public RelayCommand ClearCommand { get; }
    public RelayCommand CopyCommand { get; }

    protected StrToolViewModel()
    {
        ClearCommand = new RelayCommand(_ => Clear());
        CopyCommand = new RelayCommand(_ => CopyText(OutputText));
    }

    protected virtual void Clear() { InputText = ""; OutputText = ""; }

    protected static void CopyText(string? text)
    {
        if (string.IsNullOrEmpty(text)) return;
        try { Clipboard.SetText(text); } catch { return; }
        ToastService.TryShow(Localizer.T("strtools.title"), Localizer.T("strtools.copyOk"));
    }
}

// ── Base64 ───────────────────────────────────────────────────────────────────
public sealed class Base64ToolViewModel : StrToolViewModel
{
    public RelayCommand EncodeCommand { get; }
    public RelayCommand DecodeCommand { get; }
    public Base64ToolViewModel()
    {
        EncodeCommand = new RelayCommand(_ => Run(() => Convert.ToBase64String(Encoding.UTF8.GetBytes(InputText))));
        DecodeCommand = new RelayCommand(_ => Run(() => Encoding.UTF8.GetString(Convert.FromBase64String(InputText))));
    }
    private void Run(Func<string> op) { try { OutputText = op(); } catch (Exception ex) { OutputText = $"Error: {ex.Message}"; } }
}

// ── URL ──────────────────────────────────────────────────────────────────────
public sealed class UrlToolViewModel : StrToolViewModel
{
    public RelayCommand EncodeCommand { get; }
    public RelayCommand DecodeCommand { get; }
    public UrlToolViewModel()
    {
        EncodeCommand = new RelayCommand(_ => Run(() => Uri.EscapeDataString(InputText)));
        DecodeCommand = new RelayCommand(_ => Run(() => Uri.UnescapeDataString(InputText)));
    }
    private void Run(Func<string> op) { try { OutputText = op(); } catch (Exception ex) { OutputText = $"Error: {ex.Message}"; } }
}

// ── JSON ─────────────────────────────────────────────────────────────────────
public sealed class JsonToolViewModel : StrToolViewModel
{
    private static readonly JsonSerializerOptions Pretty = new() { WriteIndented = true };
    public RelayCommand FormatCommand { get; }
    public JsonToolViewModel() => FormatCommand = new RelayCommand(_ => Format());
    private void Format()
    {
        try
        {
            using var doc = JsonDocument.Parse(InputText);
            OutputText = JsonSerializer.Serialize(doc.RootElement, Pretty);
        }
        catch (Exception ex) { OutputText = $"Error: {ex.Message}"; }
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

    public UuidToolViewModel()
    {
        GenerateV4Command = new RelayCommand(_ => Add(Guid.NewGuid().ToString()));
        GenerateV1Command = new RelayCommand(_ => Add(NewUuidV1()));
        ClearCommand = new RelayCommand(_ => Uuids.Clear());
        CopyItemCommand = new RelayCommand(p => StrToolCopy(p as string));
    }

    private void Add(string uuid)
    {
        Uuids.Insert(0, uuid);
        while (Uuids.Count > 50) Uuids.RemoveAt(Uuids.Count - 1);
    }

    private static void StrToolCopy(string? s)
    {
        if (string.IsNullOrEmpty(s)) return;
        try { System.Windows.Clipboard.SetText(s); } catch { return; }
        ToastService.TryShow(Localizer.T("strtools.title"), Localizer.T("strtools.copyOk"));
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
        OutputText = Convert.ToHexString(hash).ToLowerInvariant();
    }

    protected override void Clear() { InputText = ""; OutputText = ""; }   // keep algorithm selection
}

// ── Password generator ───────────────────────────────────────────────────────
public sealed class PasswordToolViewModel : StrToolViewModel
{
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
        if (pool.Length == 0) { OutputText = ""; return; }

        var chars = pool.ToString();
        int n = (int)_length;
        var sb = new StringBuilder(n);
        for (int i = 0; i < n; i++) sb.Append(chars[RandomNumberGenerator.GetInt32(chars.Length)]);
        OutputText = sb.ToString();
    }

    protected override void Clear() { OutputText = ""; }   // no input box; keep options
}
