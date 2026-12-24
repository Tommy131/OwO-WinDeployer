using System.Globalization;
using System.Net;
using System.Text;
using OwOWinDeployer.Core.I18n;

namespace OwOWinDeployer.App.Services.Fleet;

/// <summary>One computer of the report.</summary>
public sealed record FleetReportDevice(string Name, string About, string? Where, TimeSpan Took, bool Running, string? Error, IReadOnlyList<FleetItem> Items)
{
    public int Missing => Items.Count(i => i.Status is not (FleetItemStatus.Ok or FleetItemStatus.Installed));
    public bool Complete => !Running && Error == null && Missing == 0;
}

/// <summary>The result of one round of deployments as a single HTML file. It wears the look the user has chosen, takes
/// its colours from <see cref="Skin"/>, needs no network and runs no script. On paper it is always light.</summary>
public static class FleetReport
{
    public sealed record Data(string Controller, DateTime? Started, DateTime When, bool Finished, IReadOnlyList<FleetReportDevice> Devices);

    /// <summary>The one sentence that matters.</summary>
    public static string Headline(IReadOnlyList<FleetReportDevice> devices)
    {
        var running = devices.Count(d => d.Running);
        var incomplete = devices.Count(d => !d.Complete);
        return running > 0 ? Localizer.Format("fleet.report.open", devices.Count, running)
            : incomplete > 0 ? Localizer.Format("fleet.report.some", devices.Count, incomplete)
            : Localizer.Format("fleet.report.all", devices.Count);
    }

    // status → css class, sign. In the order of the ring and the legend.
    private static readonly (FleetItemStatus Status, string Class, string Sign)[] Kinds =
    [
        (FleetItemStatus.Ok, "ok", "✓"), (FleetItemStatus.Installed, "had", "✓"), (FleetItemStatus.Failed, "bad", "✕"),
        (FleetItemStatus.Blocked, "warn", "!"), (FleetItemStatus.Skipped, "off", "–"), (FleetItemStatus.Installing, "off", "…"),
        (FleetItemStatus.ToInstall, "off", "…"), (FleetItemStatus.Pending, "off", "…"),
    ];

    public static string ToHtml(Data data, UiStyle style, bool dark)
    {
        var all = data.Devices.SelectMany(d => d.Items).ToList();
        var title = Localizer.T("fleet.report.title");
        var b = new StringBuilder();
        b.Append($"<!doctype html><html lang=\"{H(Localizer.Current)}\"><head><meta charset=\"utf-8\">")
         .Append("<meta name=\"viewport\" content=\"width=device-width,initial-scale=1\">")
         .Append("<meta http-equiv=\"Content-Security-Policy\" content=\"default-src 'none'; style-src 'unsafe-inline'\">")
         .Append($"<title>{H(title)} · {data.When:yyyy-MM-dd HH:mm}</title><style>").Append(Css(style, dark)).Append("</style></head><body><main>");

        b.Append($"<header><p class=\"eyebrow\">{H(title)}</p><h1>{H(Headline(data.Devices))}</h1><p class=\"meta\">")
         .Append(string.Join("<i></i>", new[]
         {
             H(data.Started is { } s ? $"{s:yyyy-MM-dd HH:mm} – {(s.Date == data.When.Date ? $"{data.When:HH:mm}" : $"{data.When:yyyy-MM-dd HH:mm}")}" : $"{data.When:yyyy-MM-dd HH:mm}"),
             data.Started is { } from && data.Finished ? H(Localizer.Format("fleet.report.took", Span(data.When - from))) : "",
             H(Localizer.Format("fleet.report.controller", data.Controller)),
         }.Where(t => t.Length > 0))).Append("</p></header>");

        Overview(b, data, all);
        Missing(b, data);

        b.Append($"<h2>{H(Localizer.T("fleet.report.detail"))}</h2>");
        foreach (var d in data.Devices.OrderBy(d => d.Complete).ThenBy(d => d.Name, StringComparer.OrdinalIgnoreCase)) Device(b, d, data.Devices.Count);
        b.Append($"<footer>{H(Localizer.Format("fleet.report.footer", $"{AppInfo.Name} v{AppInfo.Version}"))}</footer></main></body></html>");
        return b.ToString();
    }

    private static void Overview(StringBuilder b, Data data, List<FleetItem> all)
    {
        var good = all.Count(i => i.Status is FleetItemStatus.Ok or FleetItemStatus.Installed);
        // rounded down: 100 % only when nothing is missing
        var share = all.Count == 0 ? 0 : (int)Math.Floor(good * 100.0 / all.Count);
        const double Around = 2 * Math.PI * 52;
        b.Append("<section class=\"card overview\"><div class=\"ring\"><svg viewBox=\"0 0 120 120\" aria-hidden=\"true\"><circle class=\"track\" cx=\"60\" cy=\"60\" r=\"52\"/>");
        double at = 0;
        foreach (var part in Kinds.GroupBy(k => k.Class))
        {
            var length = all.Count == 0 ? 0 : Around * all.Count(i => part.Any(k => k.Status == i.Status)) / all.Count;
            if (length > 0) b.Append($"<circle class=\"{part.Key}\" cx=\"60\" cy=\"60\" r=\"52\" stroke-dasharray=\"{N(length)} {N(Around - length)}\" stroke-dashoffset=\"{N(-at)}\"/>");
            at += length;
        }
        b.Append($"</svg><p><b>{share}%</b><span>{H(Localizer.T("fleet.report.good"))}</span></p></div><div class=\"facts\"><dl>")
         .Append(Fact(data.Devices.Count, "fleet.report.computers"))
         .Append(Fact(all.Select(i => i.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count(), "fleet.report.programs"))
         .Append("</dl><ul class=\"legend\">");
        foreach (var kind in Kinds)
            if (all.Count(i => i.Status == kind.Status) is > 0 and var count)
                b.Append($"<li>{Sign(kind.Class, kind.Sign)}{H(Localizer.T("fleet.item." + kind.Status))}<b>{count}</b></li>");
        b.Append("</ul></div></section>");
    }

    private static string Fact(int count, string key) => $"<div><dt>{H(Localizer.T(key))}</dt><dd>{count}</dd></div>";

    /// <summary>The same program with the same reason is one line, whatever number of computers it concerns.</summary>
    private static void Missing(StringBuilder b, Data data)
    {
        var groups = data.Devices.SelectMany(d => d.Items.Select(i => (Device: d.Name, Item: i)))
            .Where(x => x.Item.Status is FleetItemStatus.Failed or FleetItemStatus.Blocked or FleetItemStatus.Skipped)
            .GroupBy(x => (x.Item.Name, x.Item.Status, Why: FleetItemRow.Why(x.Item)))
            .OrderBy(g => g.Key.Status == FleetItemStatus.Failed ? 0 : g.Key.Status == FleetItemStatus.Blocked ? 1 : 2).ThenByDescending(g => g.Count()).ToList();
        if (groups.Count == 0) return;
        b.Append($"<h2>{H(Localizer.T("fleet.report.missing"))}</h2><section class=\"card\"><ul class=\"missing\">");
        foreach (var g in groups)
        {
            var kind = Kinds.First(k => k.Status == g.Key.Status);
            b.Append($"<li>{Sign(kind.Class, kind.Sign)}<div><b>{H(g.Key.Name)}</b> <span class=\"{kind.Class}\">{H(Localizer.T("fleet.item." + g.Key.Status))}</span>")
             .Append(g.Key.Why.Length > 0 ? $"<p>{H(g.Key.Why)}</p>" : "")
             .Append($"<p class=\"where\">{H(string.Join(", ", g.Select(x => x.Device).Order(StringComparer.OrdinalIgnoreCase)))}</p></div></li>");
        }
        b.Append("</ul></section>");
    }

    private static void Device(StringBuilder b, FleetReportDevice d, int devices)
    {
        var (tone, state) = d.Running ? ("run", "fleet.state.running") : d.Complete ? ("ok", "fleet.state.done")
            : d.Error != null || d.Items.Any(i => i.Status == FleetItemStatus.Failed) ? ("bad", "fleet.state.failed") : ("warn", "fleet.report.partly");
        // with many computers, those without trouble start folded
        b.Append($"<details class=\"card device\"{(devices <= 6 || !d.Complete ? " open" : "")}><summary><div class=\"who\"><h3>{H(d.Name)}</h3>")
         .Append($"<span class=\"chip {tone}\">{H(Localizer.T(state))}</span><span class=\"tally\">{H(Localizer.Format("fleet.progress", d.Items.Count - d.Missing, d.Items.Count))}</span></div><p>")
         .Append(string.Join("<i></i>", new[]
         {
             H(d.About), H(d.Where), d.Took > TimeSpan.Zero ? H(Localizer.Format("fleet.report.took", Span(d.Took))) : "",
         }.Where(t => t.Length > 0))).Append("</p><div class=\"bar\">");
        foreach (var part in Kinds.GroupBy(k => k.Class))
            if (d.Items.Count(i => part.Any(k => k.Status == i.Status)) is > 0 and var count) b.Append($"<span class=\"{part.Key}\" style=\"flex:{count}\"></span>");
        b.Append("</div></summary>");
        if (d.Error is { } error) b.Append($"<p class=\"error\">{H(error.StartsWith("fleet.") ? Localizer.T(error) : error)}</p>");
        b.Append($"<table><thead><tr><th>{H(Localizer.T("fleet.report.programs"))}</th><th>{H(Localizer.T("fleet.report.version"))}</th><th>{H(Localizer.T("fleet.report.result"))}</th></tr></thead><tbody>");
        foreach (var item in d.Items.OrderBy(i => new FleetItemRow(i).Order).ThenBy(i => i.Name, StringComparer.OrdinalIgnoreCase))
        {
            var kind = Kinds.First(k => k.Status == item.Status);
            var version = item.Status is FleetItemStatus.Blocked or FleetItemStatus.Installed ? "" : item.Version ?? Localizer.T("fleet.list.latest");
            b.Append($"<tr><td>{H(item.Name)}");
            if (FleetItemRow.Why(item) is { Length: > 0 } why) b.Append($"<p>{H(why)}</p>");
            if (item.Location is { } place && item.Status == FleetItemStatus.Ok) b.Append($"<p>{H(Localizer.Format("fleet.location", place))}</p>");
            b.Append($"</td><td class=\"version\">{H(version)}</td><td class=\"result\">{Sign(kind.Class, kind.Sign)}{H(Localizer.T("fleet.item." + item.Status))}</td></tr>");
        }
        b.Append("</tbody></table></details>");
    }

    private static string Sign(string kind, string sign) => $"<span class=\"sign {kind}\" aria-hidden=\"true\">{sign}</span>";

    /// <summary>12 s, 3 min 5 s, 1 h 20 min.</summary>
    public static string Span(TimeSpan t) => t.TotalHours >= 1 ? Localizer.Format("fleet.time.hours", (int)t.TotalHours, t.Minutes)
        : t.TotalMinutes >= 1 ? Localizer.Format("fleet.time.minutes", (int)t.TotalMinutes, t.Seconds)
        : Localizer.Format("fleet.time.seconds", Math.Max(1, (int)t.TotalSeconds));

    // ── look ──

    private static string Css(UiStyle style, bool dark)
    {
        var clear = style == UiStyle.Clear;
        return ":root{" + Colours(style, dark) + "color-scheme:" + (dark ? "dark" : "light") + ";"
            + (clear
                ? "--font:'Segoe UI Variable Text','Segoe UI','Noto Sans SC',system-ui,sans-serif;--title:'Segoe UI Variable Display','Segoe UI','Noto Sans SC',system-ui,sans-serif;"
                  + "--r:18px;--chip:999px;--gap:18px;--h1:32px;"
                  + $"--ground:{Glow(dark)};--card:linear-gradient(168deg,{Css(Of(dark, Skin.GlassTop))},{Css(Of(dark, Skin.GlassEnd))});--edge:{(dark ? "rgba(255,255,255,.2)" : "rgba(255,255,255,.9)")};"
                  + $"--shade:0 1px 2px {(dark ? "rgba(0,0,0,.25)" : "rgba(60,90,150,.16)")};"
                : "--font:'Segoe UI','Microsoft YaHei UI',system-ui,sans-serif;--title:var(--font);--r:10px;--chip:4px;--gap:14px;--h1:26px;"
                  + "--ground:var(--WindowBg);--card:var(--CardBg);--edge:var(--BorderSoft);--shade:none;")
            + "}" + Rules
            + "@media print{:root{" + Colours(style, dark: false) + "color-scheme:light;--ground:#fff;--card:#fff;--edge:var(--BorderSoft);--shade:none}"
            + "body{padding:0;print-color-adjust:exact;-webkit-print-color-adjust:exact}tr,.missing li,.overview{break-inside:avoid}h2,summary{break-after:avoid}}";
    }

    private static readonly string[] Used =
        ["WindowBg", "PageBg", "CardBg", "BorderSoft", "BorderStrong", "TextPrimary", "TextSecondary", "Accent", "AccentBg", "OkFg", "OkBg",
         "FailFg", "FailBg", "FailFill", "WarnFg", "WarnBg", "CautionFill"];

    private static string Colours(UiStyle style, bool dark)
        => string.Concat((style == UiStyle.Clear ? Skin.Clear : Skin.Classic).Where(c => Used.Contains(c.Key)).Select(c => $"--{c.Key}:{Css(dark ? c.Dark : c.Light)};"));

    /// <summary>The window's ambient light (<see cref="Skin.Ambient"/>) as gradients, with the same soft fall-off.</summary>
    private static string Glow(bool dark)
    {
        var glows = Skin.Glows.Reverse().Select(g =>
        {
            var (_, red, green, blue) = Split(dark ? g.Dark : g.Light);
            var stops = string.Join(",", Enumerable.Range(0, 9).Select(i =>
            {
                var share = 1 - i / 8.0;
                return $"rgba({red},{green},{blue},{N(share * share * (3 - 2 * share))}) {N(i * 12.5)}%";
            }));
            return $"radial-gradient({N(g.Rx * 100)}% {N(g.Ry * 100)}% at {N(g.X * 100)}% {N(g.Y * 100)}%,{stops})";
        });
        return string.Join(",", glows) + "," + Css(Of(dark, Skin.Ground));
    }

    private static string Of(bool dark, (string Light, string Dark) pair) => dark ? pair.Dark : pair.Light;

    /// <summary>#RRGGBB or WPF's #AARRGGBB.</summary>
    private static (int A, int R, int G, int B) Split(string hex)
    {
        var v = uint.Parse(hex[1..], NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        return (hex.Length == 9 ? (int)(v >> 24) : 255, (int)(v >> 16 & 255), (int)(v >> 8 & 255), (int)(v & 255));
    }

    private static string Css(string hex)
    {
        var (a, r, g, b) = Split(hex);
        return a == 255 ? hex : $"rgba({r},{g},{b},{N(a / 255.0)})";
    }

    private static string N(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);
    private static string H(string? s) => WebUtility.HtmlEncode(s ?? "");

    private const string Rules = """
        *{box-sizing:border-box;margin:0}
        html{background:var(--ground);background-attachment:fixed;min-height:100%}
        body{font:14px/1.55 var(--font);color:var(--TextPrimary);padding:48px 24px 40px}
        main{max-width:920px;margin:0 auto}
        header{padding:0 4px 24px}
        .eyebrow{font-size:13px;font-weight:600;color:var(--Accent)}
        h1{font:600 var(--h1)/1.25 var(--title);margin:6px 0 10px;text-wrap:balance}
        h2{font:600 17px/1.3 var(--title);margin:32px 4px 12px}
        h3{font:600 16px/1.3 var(--title);overflow-wrap:anywhere}
        .meta,summary p,footer{color:var(--TextSecondary);font-size:13px}
        i{display:inline-block;width:3px;height:3px;border-radius:50%;background:currentColor;margin:0 9px;vertical-align:middle;opacity:.6}
        .card{background:var(--card);border:1px solid var(--edge);border-radius:var(--r);box-shadow:var(--shade)}
        .overview{display:flex;flex-wrap:wrap;gap:24px 40px;align-items:center;padding:26px 30px}
        .ring{position:relative;width:148px;height:148px;flex:none}
        .ring svg{width:100%;height:100%;transform:rotate(-90deg)}
        .ring circle{fill:none;stroke-width:11}
        .ring .track{stroke:var(--BorderSoft)}
        .ring .ok{stroke:var(--Accent)}.ring .had{stroke:var(--Accent);opacity:.45}.ring .bad{stroke:var(--FailFill)}.ring .warn{stroke:var(--CautionFill)}.ring .off{stroke:var(--BorderStrong)}
        .ring p{position:absolute;inset:0;display:flex;flex-direction:column;align-items:center;justify-content:center;line-height:1.2}
        .ring b{font:600 30px/1.1 var(--title);font-variant-numeric:tabular-nums}
        .ring span{font-size:12px;color:var(--TextSecondary)}
        .facts{flex:1;min-width:240px}
        dl{display:flex;gap:40px;padding-bottom:16px;border-bottom:1px solid var(--BorderSoft)}
        dt{font-size:12.5px;color:var(--TextSecondary)}
        dd{font:600 26px/1.2 var(--title);font-variant-numeric:tabular-nums}
        ul{list-style:none;padding:0}
        .legend{display:flex;flex-wrap:wrap;gap:8px 24px;padding-top:16px;font-size:13px}
        .legend li{display:flex;align-items:center}
        .legend b{margin-left:7px;font-variant-numeric:tabular-nums}
        .sign{display:inline-flex;flex:none;align-items:center;justify-content:center;width:18px;height:18px;border-radius:50%;margin-right:8px;font:700 11px/1 var(--font)}
        .sign.ok,.chip.ok{background:var(--AccentBg);color:var(--Accent)}
        .sign.had,.sign.off{background:var(--BorderSoft);color:var(--TextSecondary)}
        .sign.bad,.chip.bad{background:var(--FailBg);color:var(--FailFg)}
        .sign.warn,.chip.warn{background:var(--WarnBg);color:var(--WarnFg)}
        .chip.run{background:var(--OkBg);color:var(--OkFg)}
        .chip{font-size:12px;font-weight:600;padding:2px 9px;border-radius:var(--chip);white-space:nowrap}
        .missing li{display:flex;padding:14px 22px}
        .missing li+li{border-top:1px solid var(--BorderSoft)}
        .missing .sign{margin:2px 12px 0 0}
        .missing div{min-width:0;overflow-wrap:anywhere}
        .missing div>span{font-size:12.5px;margin-left:6px}
        span.bad{color:var(--FailFg)}span.warn{color:var(--WarnFg)}span.off{color:var(--TextSecondary)}
        .missing p{font-size:13px;color:var(--TextSecondary)}
        .missing .where{color:var(--TextPrimary)}
        .device{margin-bottom:var(--gap);overflow:hidden}
        summary{padding:18px 22px 16px;cursor:pointer;list-style:none}
        summary::-webkit-details-marker{display:none}
        summary:focus-visible{outline:3px solid var(--Accent);outline-offset:-3px;border-radius:var(--r)}
        .who{display:flex;flex-wrap:wrap;align-items:center;gap:6px 10px}
        .tally{margin-left:auto;font-size:13px;color:var(--TextSecondary);font-variant-numeric:tabular-nums}
        .tally::after{content:"";display:inline-block;width:6px;height:6px;margin:0 2px 3px 12px;border:solid currentColor;border-width:0 1.5px 1.5px 0;transform:rotate(45deg)}
        details:not([open]) .tally::after{transform:rotate(-45deg);margin-bottom:1px}
        summary p{margin-top:4px;overflow-wrap:anywhere}
        .bar{display:flex;gap:2px;height:6px;margin-top:14px}
        .bar span{border-radius:3px;min-width:4px}
        .bar .ok{background:var(--Accent)}.bar .had{background:var(--Accent);opacity:.45}.bar .bad{background:var(--FailFill)}.bar .warn{background:var(--CautionFill)}.bar .off{background:var(--BorderStrong)}
        .error{margin:0 22px 14px;padding:10px 14px;border-radius:8px;background:var(--FailBg);color:var(--FailFg);font-size:13px;overflow-wrap:anywhere}
        table{width:100%;border-collapse:collapse;font-size:13.5px}
        th{font-size:12px;font-weight:600;color:var(--TextSecondary);text-align:left}
        th,td{padding:9px 22px;border-top:1px solid var(--BorderSoft);vertical-align:top}
        td{overflow-wrap:anywhere}
        td p{font-size:12.5px;color:var(--TextSecondary)}
        .version{color:var(--TextSecondary);font-variant-numeric:tabular-nums;padding-left:0;padding-right:0}
        th:nth-child(2){padding-left:0;padding-right:0;width:24%}
        th:nth-child(3){width:22%}
        .result{white-space:nowrap}
        footer{padding:20px 4px 0;font-size:12px}
        @media(max-width:560px){body{padding:28px 14px}h1{font-size:24px}.overview{padding:22px}th,td{padding-left:14px;padding-right:14px}summary{padding-left:14px;padding-right:14px}}
        """;
}
