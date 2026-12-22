namespace OwOWinDeployer.App.Services.Sys;

/// <summary>Characters per minute while somebody types, from the times of the key presses alone.</summary>
public sealed class TypingMeter
{
    private static readonly TimeSpan Window = TimeSpan.FromSeconds(12), Pause = TimeSpan.FromSeconds(3), Settling = TimeSpan.FromSeconds(2);
    private readonly Queue<DateTime> _taps = new();
    private DateTime _last;

    public void Tap(DateTime now)
    {
        if (now - _last > Pause) _taps.Clear();   // a new stretch of typing; the break does not count
        _last = now;
        _taps.Enqueue(now);
        while (now - _taps.Peek() > Window) _taps.Dequeue();
    }

    /// <summary>Null when nobody types, or not long enough for a meaningful number.</summary>
    public double? PerMinute(DateTime now)
    {
        if (_taps.Count < 5 || now - _last > Pause) return null;
        var span = _last - _taps.Peek();
        return span < Settling ? null : (_taps.Count - 1) / span.TotalMinutes;
    }
}

/// <summary>The languages of the typing test. English and German count words of five characters, Chinese counts
/// characters.</summary>
public static class TypingUnits
{
    public static bool CountsCharacters(string language) => language == "zh";
    public static double Speed(string language, double charactersPerMinute) => CountsCharacters(language) ? charactersPerMinute : charactersPerMinute / 5;
}

/// <summary>One run of the typing test: compares what was typed with the text and keeps the score. Mistakes stay
/// counted after they are corrected. The clock starts with the first character.</summary>
public sealed class TypingTest(string text, string language, TimeSpan limit)
{
    private DateTime? _started, _ended;
    private int _typed, _wrong;

    public string Text { get; } = text;
    public string Language { get; } = language;
    public string Input { get; private set; } = "";
    public bool IsRunning => _started != null && _ended == null;
    public bool IsOver => _ended != null;

    public void Type(string input, DateTime now)
    {
        if (IsOver || input == Input) return;
        if (Expire(now)) return;
        _started ??= now;
        if (input.Length > Text.Length) input = input[..Text.Length];
        var same = 0;
        while (same < input.Length && same < Input.Length && input[same] == Input[same]) same++;
        for (var i = same; i < input.Length; i++) { _typed++; if (!Matches(i, input[i])) _wrong++; }
        Input = input;
        if (input.Length == Text.Length) _ended = now;
    }

    /// <summary>Ends the run when its time is up.</summary>
    public bool Expire(DateTime now)
    {
        if (_ended != null || _started is not { } start || now - start < limit) return IsOver;
        _ended = start + limit;
        return true;
    }

    public bool IsRight(int index) => index < Input.Length && Matches(index, Input[index]);
    public int Correct => Enumerable.Range(0, Input.Length).Count(IsRight);
    public double Accuracy => _typed == 0 ? 1 : (double)(_typed - _wrong) / _typed;
    public TimeSpan Elapsed(DateTime now) => _started is { } start ? (_ended ?? now) - start : TimeSpan.Zero;
    public TimeSpan Left(DateTime now) => limit - Elapsed(now) is var left && left > TimeSpan.Zero ? left : TimeSpan.Zero;

    /// <summary>Correct characters per minute, in the unit of the language.</summary>
    public double Speed(DateTime now)
        => Elapsed(now) is { TotalSeconds: >= 1 } time ? TypingUnits.Speed(Language, Correct / time.TotalMinutes) : 0;

    // Typographic variants of the same key are not mistakes.
    private bool Matches(int index, char typed) => Text[index] == typed || Plain(Text[index]) == Plain(typed);
    private static char Plain(char c) => c switch { '’' or '‘' => '\'', '“' or '”' or '„' => '"', '–' => '-', '\u00A0' => ' ', _ => c };
}

/// <summary>Texts for the typing test, written for this app. They do not depend on the language of the interface.</summary>
public static class TypingTexts
{
    private static readonly Dictionary<string, string[]> Sentences = new()
    {
        ["zh"] = new[]
        {
            "清晨的阳光透过窗帘，慢慢铺满整张书桌。", "猫头鹰打了个哈欠，决定今天也要认真工作。", "他把昨天写到一半的代码重新读了一遍。", "一杯热茶，一段音乐，就是最好的开始。",
            "重要的文件记得多备份几份，以免后悔。", "窗外下着小雨，键盘的声音显得格外清脆。", "学习新东西的时候，慢一点反而走得更远。", "周末我们约好去山里看星星。", "如果遇到问题，不妨先停下来喝口水。",
            "这家小店的面条又香又便宜，每天都有人排队。", "她把旅行中拍的照片整理成了一本相册。", "好的工具能让复杂的事情变得简单。", "晚风吹过河面，灯光在水里轻轻摇晃。", "火车穿过隧道，眼前忽然出现一片大海。",
        },
        ["en"] = new[]
        {
            "The morning light slowly spread across the desk.", "An owl yawned and decided to work hard today.", "He read the code he had left half finished last night.", "A cup of tea and some music make a good start.",
            "Keep more than one copy of the files you care about.", "Rain tapped on the window while the keys clicked softly.", "When you learn something new, going slowly takes you further.", "We are going to watch the stars in the mountains this weekend.",
            "If you get stuck, take a short break and drink some water.", "The small shop on the corner sells the best noodles in town.", "She turned the photos from her trip into a little book.", "Good tools make difficult things feel simple.",
            "The evening wind moved the lights on the river.", "The train left the tunnel and suddenly there was the sea.",
        },
        ["de"] = new[]
        {
            "Das Morgenlicht breitete sich langsam über den Schreibtisch aus.", "Eine Eule gähnte und beschloss, heute fleißig zu sein.", "Er las noch einmal den Code, den er gestern halb fertig gelassen hatte.", "Eine Tasse Tee und etwas Musik sind ein guter Anfang.",
            "Bewahre wichtige Dateien immer an mehr als einem Ort auf.", "Der Regen klopfte ans Fenster, während die Tasten leise klickten.", "Wer Neues lernt, kommt langsam oft weiter.", "Am Wochenende schauen wir uns in den Bergen die Sterne an.",
            "Wenn du nicht weiterkommst, mach eine kurze Pause und trink etwas Wasser.", "Der kleine Laden an der Ecke hat die besten Nudeln der Stadt.", "Aus den Fotos ihrer Reise machte sie ein schönes Buch.", "Gutes Werkzeug macht schwierige Dinge einfach.",
            "Der Abendwind bewegte die Lichter auf dem Fluss.", "Der Zug verließ den Tunnel, und plötzlich lag das Meer vor uns.",
        },
    };

    public static IReadOnlyCollection<string> Languages => Sentences.Keys;

    /// <summary>Random sentences, enough that even a fast typist does not run out within the time.</summary>
    public static string Compose(string language, TimeSpan limit, Random random)
    {
        var needed = (int)(limit.TotalMinutes * (TypingUnits.CountsCharacters(language) ? 200 : 700));
        var separator = TypingUnits.CountsCharacters(language) ? "" : " ";
        var text = "";
        while (text.Length < needed)
            foreach (var sentence in Sentences[language].OrderBy(_ => random.Next()))
            {
                if (text.Length >= needed) break;
                text += (text.Length == 0 ? "" : separator) + sentence;
            }
        return text;
    }
}
