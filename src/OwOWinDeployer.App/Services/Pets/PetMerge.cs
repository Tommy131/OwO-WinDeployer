using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;

namespace OwOWinDeployer.App.Services.Pets;

internal static class PetMerge
{
    private static readonly JsonSerializerOptions Json = PetCare.BundleJson;

    internal static byte[] Combine(byte[]? common, byte[] left, byte[] right)
    {
        if (left.AsSpan().SequenceEqual(right)) return left;
        var a = PetChoiceSave.Read(left);
        var b = PetChoiceSave.Read(right);
        PetCare.ValidateSyncState(a.Household);
        PetCare.ValidateSyncState(b.Household);
        PetChoiceSave? basis = null;
        if (common != null)
            try
            {
                var candidate = PetChoiceSave.Read(common);
                PetCare.ValidateSyncState(candidate.Household);
                basis = candidate;
            }
            catch (Exception e) when (PetCare.KeptSaveError(e)) { }
        var use = (a.Household.MergeFacts?.Use ?? 0).CompareTo(b.Household.MergeFacts?.Use ?? 0);
        if (use == 0) use = SHA256.HashData(left).AsSpan().SequenceCompareTo(SHA256.HashData(right));
        if (use < 0) (a, b) = (b, a);
        return new Merger(basis, a, b).Run();
    }

    private sealed class Merger(PetChoiceSave? basis, PetChoiceSave a, PetChoiceSave b)
    {
        private readonly PetHousehold _a = a.Household, _b = b.Household, _base = basis?.Household ?? new();
        private readonly Dictionary<string, byte[]?> _files = new(StringComparer.OrdinalIgnoreCase);
        private PetMergeFacts _facts = null!;
        private bool HasBase => basis != null;

        internal byte[] Run()
        {
            var result = Clone(_a);
            result.MergeFacts = _facts = MergeFacts();
            result.DaysTogether = Count(_base.DaysTogether, _a.DaysTogether, _b.DaysTogether,
                _base.MergeFacts?.Days, _a.MergeFacts?.Days, _b.MergeFacts?.Days, result.MergeFacts.Days);
            if (HasBase && _a.LastDay == _b.LastDay && _a.LastDay != _base.LastDay && _a.LastDay is { } day
                && !result.MergeFacts.Days.Contains(day))
                result.DaysTogether = Math.Max(Math.Max(_a.DaysTogether, _b.DaysTogether), result.DaysTogether - 1);
            result.LastDay = LatestDay(_a.LastDay, _b.LastDay);
            result.KeysTowardsSnack = Delta(_base.KeysTowardsSnack, _a.KeysTowardsSnack, _b.KeysTowardsSnack, int.MaxValue);
            result.FastestTyping = Math.Max(_a.FastestTyping, _b.FastestTyping);
            result.Nights = MergeNights();
            result.Tasks = MergeTasks();
            result.UserName = Edit("user", _base.UserName, _a.UserName, _b.UserName);
            result.Names = new();
            foreach (var id in Sorted(_base.Names.Keys.Union(_a.Names.Keys).Union(_b.Names.Keys)))
                if (Edit("name:" + id, _base.Names.GetValueOrDefault(id), _a.Names.GetValueOrDefault(id),
                    _b.Names.GetValueOrDefault(id)) is { } name) result.Names[id] = name;

            var ids = MergeSet(_base.Pets.Keys, _a.Pets.Keys, _b.Pets.Keys);
            result.Pets = new();
            var diariesA = Diaries(a);
            var diariesB = Diaries(b);
            var stock = StockCorrection(result.MergeFacts);
            foreach (var id in Sorted(ids.Union(diariesA.Select(g => g.Key)).Union(diariesB.Select(g => g.Key))))
            {
                var left = _a.Pets.GetValueOrDefault(id);
                var right = _b.Pets.GetValueOrDefault(id);
                var pet = MergePet(_base.Pets.GetValueOrDefault(id), left, right, id, stock);
                var prefix = $"pet-diary\\{id}\\";
                var archived = a.Files.Keys.Concat(b.Files.Keys).Where(p => p.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                    .Select(p => System.IO.Path.GetFileNameWithoutExtension(p)).ToHashSet(StringComparer.Ordinal);
                pet.Diary = MergeDiary(id, diariesA[id], diariesB[id], archived);
                result.Pets[id] = pet;
            }

            var designs = MergeDesigns();
            var selected = Edit("selection", basis?.Selected, a.Selected, b.Selected);
            if (selected == null || !designs.Contains(selected)) selected = PetLibrary.DefaultId;
            result.Current = Choose(_base.Current, _a.Current, _b.Current);
            if (result.Current != null && !designs.Contains(result.Current)) result.Current = selected;

            var moodsA = Moods(a);
            var moodsB = Moods(b);
            var moods = new Dictionary<string, string>(StringComparer.Ordinal);
            var moodsBase = Moods(basis);
            foreach (var key in Sorted(moodsA.Keys.Union(moodsB.Keys)))
                if (Choose(moodsBase.GetValueOrDefault(key), moodsA.GetValueOrDefault(key), moodsB.GetValueOrDefault(key)) is { } mood)
                {
                    if (moods.Count == 2000) throw PetBundle.TooLarge();
                    moods[key] = mood;
                }
            if (moods.Count > 0) _files[PetBundle.Moods] = Bytes(moods);
            _files[PetBundle.Care] = Bytes(result);
            _ = new PetChoiceSave(_files, selected);
            return PetBundle.Encode(_files, selected);
        }

        private PetMergeFacts MergeFacts()
        {
            var prior = _base.MergeFacts ?? new();
            var first = _a.MergeFacts ?? new();
            var second = _b.MergeFacts ?? new();
            var result = new PetMergeFacts
            {
                Use = Math.Max(first.Use, second.Use),
                Days = MergeSet(prior.Days, first.Days, second.Days).Order().TakeLast(PetMergeFacts.MostFacts).ToHashSet(),
            };
            foreach (var key in Sorted(first.Edits.Keys.Union(second.Edits.Keys)).Take(PetMergeFacts.MostFacts))
                result.Edits[key] = Math.Max(first.Edits.GetValueOrDefault(key), second.Edits.GetValueOrDefault(key));
            foreach (var key in Sorted(first.Rewards.Keys.Union(second.Rewards.Keys)).TakeLast(PetMergeFacts.MostFacts))
            {
                var left = first.Rewards.GetValueOrDefault(key);
                var right = second.Rewards.GetValueOrDefault(key);
                // A period or task has one delivery, including a delivery when the pantry was full.
                result.Rewards[key] = left == null || right?.Count > left.Count ? right! : left;
            }
            return result;
        }

        private Dictionary<(string, Snack), int> StockCorrection(PetMergeFacts result)
        {
            var counts = new Dictionary<(string, Snack), int>();
            if (!HasBase) return counts;
            var first = _a.MergeFacts?.Rewards ?? new();
            var second = _b.MergeFacts?.Rewards ?? new();
            foreach (var key in first.Keys.Intersect(second.Keys))
            {
                if (_base.MergeFacts?.Rewards.ContainsKey(key) == true || !result.Rewards.TryGetValue(key, out var chosen)) continue;
                var duplicate = ReferenceEquals(chosen, first[key]) ? second[key] : first[key];
                foreach (var item in duplicate)
                    counts[(item.Pet, item.Snack)] = counts.GetValueOrDefault((item.Pet, item.Snack)) + 1;
            }
            return counts;
        }

        private PetRecord MergePet(PetRecord? old, PetRecord? left, PetRecord? right, string id,
            Dictionary<(string, Snack), int> stock)
        {
            var merged = Clone(left ?? right ?? new PetRecord());
            if (left == null || right == null) return merged;
            old ??= new();
            merged.MetOn = EarlierDay(left.MetOn, right.MetOn);
            merged.Pantry = new();
            foreach (var snack in old.Pantry.Keys.Union(left.Pantry.Keys).Union(right.Pantry.Keys).Order())
                merged.Pantry[snack] = Delta(Left(old, snack), Left(left, snack), Left(right, snack), PetCare.MostSnacks,
                    stock.GetValueOrDefault((id, snack)));
            merged.Tasted = MergeSet(old.Tasted, left.Tasted, right.Tasted).Order().ToList();
            merged.Firsts = MergeSet(old.Firsts, left.Firsts, right.Firsts).Order().ToList();
            var songs = left.Songs.Concat(right.Songs).Order(StringComparer.Ordinal).ToLookup(SongMoods.Fingerprint);
            merged.Songs = MergeSet(old.Songs.Select(SongMoods.Fingerprint), left.Songs.Select(SongMoods.Fingerprint),
                right.Songs.Select(SongMoods.Fingerprint)).Select(key => songs[key].First()).ToList();
            MergeCrossings(old, left, right, merged);
            MergeBond(old, left, right, merged);
            merged.Home = MergeHome(old.Home, left.Home, right.Home);
            return merged;
        }

        /// <summary>Nothing ever leaves a home, so everything that either computer has seen stays.</summary>
        private PetHomeState? MergeHome(PetHomeState? old, PetHomeState? left, PetHomeState? right)
        {
            if (left == null || right == null) return left ?? right;
            var merged = Clone(left);
            merged.Days = left.Days.Union(right.Days).Order().Take(PetHomes.MostDays).ToHashSet();
            merged.HabitDays = Both(left.HabitDays, right.HabitDays);
            merged.Friends = Both(left.Friends, right.Friends);
            merged.Found = Sorted(left.Found.Union(right.Found)).ToHashSet(StringComparer.Ordinal);
            merged.EmptyTrips = Math.Max(left.EmptyTrips, right.EmptyTrips);
            merged.Counts = Sorted(left.Counts.Keys.Union(right.Counts.Keys)).ToDictionary(k => k, k => k == PetHomes.Stock
                ? Math.Max(left.Counts.GetValueOrDefault(k), right.Counts.GetValueOrDefault(k))
                : Delta(old?.Counts.GetValueOrDefault(k) ?? 0, left.Counts.GetValueOrDefault(k), right.Counts.GetValueOrDefault(k), PetCare.MostHomeCount));
            merged.Had = Sorted(left.Had.Keys.Union(right.Had.Keys)).ToDictionary(k => k, k =>
                left.Had.TryGetValue(k, out var a) ? right.Had.TryGetValue(k, out var b) && b < a ? b : a : right.Had[k]);
            return merged;

            static Dictionary<string, HashSet<DateOnly>> Both(Dictionary<string, HashSet<DateOnly>> a, Dictionary<string, HashSet<DateOnly>> b)
                => Sorted(a.Keys.Union(b.Keys)).ToDictionary(k => k, k => (a.GetValueOrDefault(k) ?? new()).Union(b.GetValueOrDefault(k) ?? new()).Order().ToHashSet());
        }

        private void MergeCrossings(PetRecord old, PetRecord left, PetRecord right, PetRecord merged)
        {
            merged.LastCrossingUtc = Math.Max(left.LastCrossingUtc, right.LastCrossingUtc);
            merged.CrossingDay = left.CrossingDay >= right.CrossingDay ? left.CrossingDay : right.CrossingDay;
            merged.CrossingsToday = Delta(On(old), On(left), On(right), PetCrossingDiary.MostCounted);
            merged.RecentCarries = left.RecentCarries.Union(right.RecentCarries).Order().TakeLast(4).ToArray();

            int On(PetRecord pet) => pet.CrossingDay == merged.CrossingDay ? pet.CrossingsToday : 0;
        }

        private void MergeBond(PetRecord old, PetRecord left, PetRecord right, PetRecord merged)
        {
            var history = left.Bonds.Union(right.Bonds).OrderBy(p => p.At.Ticks).ThenBy(p => p.Cause)
                .ThenBy(p => p.By).ThenBy(p => p.Detail, StringComparer.Ordinal).ToList();
            var stage = PetCare.StageOf(Math.Max(left.Bond, right.Bond));
            var rawHistory = history.ToArray();
            var duplicates = left.Bonds.Intersect(right.Bonds).Except(old.Bonds).ToArray();
            var correction = HasBase ? LimitBond(old, left, right, history) : 0;
            merged.Bond = Math.Max(PetCare.Stages[(int)stage], HasBase ? Round(left.Bond + right.Bond - old.Bond + correction)
                : Math.Max(left.Bond, right.Bond));
            merged.BondDay = left.BondDay >= right.BondDay ? left.BondDay : right.BondDay;
            var ld = left.BondDay == merged.BondDay;
            var rd = right.BondDay == merged.BondDay;
            var bd = old.BondDay == merged.BondDay;
            var today = merged.BondDay;
            merged.BondToday = Math.Max(0, Sum(bd ? old.BondToday : 0, ld ? left.BondToday : 0, rd ? right.BondToday : 0)
                + Adjustment(e => e.By > 0 && e.Cause != BondCause.Friend));
            merged.LostToday = Math.Clamp(Sum(bd ? old.LostToday : 0, ld ? left.LostToday : 0, rd ? right.LostToday : 0)
                - Adjustment(e => e.By < 0),
                0, PetCare.MostLossADay);
            merged.Bonds = history.TakeLast(400).ToList();
            var rolled = history.Take(Math.Max(0, history.Count - 400)).ToLookup(DayKey);
            merged.BondDaySums = new();
            if (HasBase)
            {
                var totals = new Dictionary<string, double>();
                Add(left.BondDaySums, left.Bonds, 1);
                Add(right.BondDaySums, right.Bonds, 1);
                Add(old.BondDaySums, old.Bonds, -1);
                Add([], rawHistory, -1);
                Add([], duplicates, -1);
                Add([], history, 1);
                Add([], merged.Bonds, -1);
                foreach (var key in Sorted(totals.Keys))
                    if (Math.Abs(totals[key]) >= 0.005) merged.BondDaySums[key] = Round(totals[key]);

                void Add(Dictionary<string, double> sums, IEnumerable<BondChange> events, int sign)
                {
                    foreach (var (day, value) in sums) totals[day] = totals.GetValueOrDefault(day) + sign * value;
                    foreach (var entry in events)
                    {
                        var day = DayKey(entry);
                        totals[day] = totals.GetValueOrDefault(day) + sign * entry.By;
                    }
                }
            }
            else
                foreach (var day in Sorted(left.BondDaySums.Keys.Union(right.BondDaySums.Keys).Union(rolled.Select(g => g.Key))))
                {
                    var leftSum = left.BondDaySums.TryGetValue(day, out var l);
                    var rightSum = right.BondDaySums.TryGetValue(day, out var r);
                    merged.BondDaySums[day] = Round((leftSum && rightSum ? Math.Max(l, r) : l + r) + rolled[day].Sum(e => e.By));
                }

            static string DayKey(BondChange e) => e.At.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
            double Adjustment(Func<BondChange, bool> filter) => HasBase
                ? TotalForDay(history, filter) - TotalForDay(rawHistory, filter) - TotalForDay(duplicates, filter) : 0;
            double TotalForDay(IEnumerable<BondChange> events, Func<BondChange, bool> filter) =>
                events.Where(e => DateOnly.FromDateTime(e.At) == today && filter(e)).Sum(e => e.By);
        }

        private static double LimitBond(PetRecord old, PetRecord left, PetRecord right, List<BondChange> history)
        {
            var correction = 0d;
            var present = old.Bonds.ToHashSet();
            foreach (var shared in left.Bonds.Intersect(right.Bonds).Where(e => !present.Contains(e))) correction -= shared.By;
            var trim = new Dictionary<BondChange, BondChange?>();
            var last = new Dictionary<BondCause, DateTime>();
            foreach (var day in history.GroupBy(e => DateOnly.FromDateTime(e.At)))
            {
                var losses = 0d;
                var once = new HashSet<BondCause>();
                foreach (var entry in day)
                {
                    var by = entry.By;
                    if (entry.Cause is BondCause.Day or BondCause.Song && !once.Add(entry.Cause)) by = 0;
                    if (PetCare.Rules.TryGetValue(entry.Cause, out var rule) && rule.Pause > TimeSpan.Zero
                        && last.TryGetValue(entry.Cause, out var at) && entry.At - at < rule.Pause) by = 0;
                    if (by < 0)
                    {
                        by = -Math.Min(-by, Math.Max(0, PetCare.MostLossADay - losses));
                        losses -= by;
                    }
                    if (by != 0) last[entry.Cause] = entry.At;
                    if (by == entry.By || present.Contains(entry)) continue;
                    correction += by - entry.By;
                    trim[entry] = by == 0 ? null : entry with { By = Round(by) };
                }
            }
            for (var i = history.Count - 1; i >= 0; i--)
                if (trim.TryGetValue(history[i], out var change))
                {
                    if (change == null) history.RemoveAt(i);
                    else history[i] = change;
                }
            return correction;
        }

        private NightLog MergeNights()
        {
            var result = Clone(_a.Nights);
            var first = _a.Nights.Counted ?? new();
            var second = _b.Nights.Counted ?? new();
            var prior = _base.Nights.Counted ?? new();
            result.Counted = new();
            foreach (var day in MergeSet(prior.Keys, first.Keys, second.Keys).Order().TakeLast(PetMergeFacts.MostFacts))
                result.Counted[day] = first.GetValueOrDefault(day) || second.GetValueOrDefault(day);
            result.Late = Count(_base.Nights.Late, _a.Nights.Late, _b.Nights.Late, Nights(prior, false),
                Nights(first, false), Nights(second, false), Nights(result.Counted, false));
            result.AllNighters = Count(_base.Nights.AllNighters, _a.Nights.AllNighters, _b.Nights.AllNighters,
                Nights(prior, true), Nights(first, true), Nights(second, true), Nights(result.Counted, true));
            result.LastOn = LatestDay(_a.Nights.LastOn, _b.Nights.LastOn);
            result.Closed = LatestDay(_a.Nights.Closed, _b.Nights.Closed);
            if (result.Open?.Date <= result.Closed) result.Open = null;
            if (HasBase && result.LastOn is { } same && first.Count == 0 && second.Count == 0
                && _a.Nights.LastOn == _b.Nights.LastOn && same != _base.Nights.LastOn)
            {
                if (_a.Nights.AllNighters > _base.Nights.AllNighters && _b.Nights.AllNighters > _base.Nights.AllNighters)
                    result.AllNighters--;
                else if (_a.Nights.Late > _base.Nights.Late && _b.Nights.Late > _base.Nights.Late)
                    result.Late--;
            }
            return result;
            static IEnumerable<DateOnly> Nights(Dictionary<DateOnly, bool> days, bool all) =>
                days.Where(p => p.Value == all).Select(p => p.Key);
        }

        private DailyTaskState? MergeTasks()
        {
            var left = _a.Tasks;
            var right = _b.Tasks;
            if (left == null) return right;
            if (right == null) return left;
            if (left.Day != right.Day) return left.Day > right.Day ? left : right;
            var done = Sorted(left.Done.Union(right.Done)).ToList();
            return new()
            {
                Day = left.Day, Done = done,
                Offered = done.Concat(Sorted(left.Offered.Union(right.Offered).Except(done))
                    .Take(Math.Max(0, DailyTasks.ADay - done.Count))).ToList(), More = left.More,
            };
        }

        private HashSet<string> MergeDesigns()
        {
            var left = Designs(a);
            var right = Designs(b);
            var prior = Designs(basis);
            var active = PetLibrary.BuiltInIds.ToHashSet(StringComparer.Ordinal);
            foreach (var id in Sorted(left.Keys.Union(right.Keys)))
            {
                var before = prior.GetValueOrDefault(id);
                var first = left.GetValueOrDefault(id);
                var second = right.GetValueOrDefault(id);
                var winner = Edit("design:" + id, before, first, second, SameBytes);
                if (winner != null)
                {
                    _files[$"pets\\{id}{PetLibrary.Extension}"] = winner;
                    active.Add(id);
                }
                if (first != null && second != null && !SameBytes(first, second))
                {
                    var kept = ReferenceEquals(winner, first) ? second : first;
                    KeepDesign(kept);
                }
            }
            foreach (var file in a.Files.Concat(b.Files).Where(f => f.Key.StartsWith("pets\\replaced\\", StringComparison.OrdinalIgnoreCase)))
                KeepDesign(file.Value!);
            return active;

            void KeepDesign(byte[] kept) =>
                _files[$"pets\\replaced\\{Convert.ToHexString(SHA256.HashData(kept)).ToLowerInvariant()}{PetLibrary.Extension}"] = kept;
        }

        private List<DiaryEntry> MergeDiary(string id, IEnumerable<DiaryEntry> left, IEnumerable<DiaryEntry> right, HashSet<string> archived)
        {
            var combined = left.Concat(right).OrderBy(d => d.Day).ThenBy(d => d.At)
                .ThenBy(d => d.Kind).ThenBy(d => d.Detail, StringComparer.Ordinal).ThenBy(d => d.Variant)
                .DistinctBy(d => (d.Kind, Day: OnceEver(d.Kind) ? default : d.Day,
                    Detail: OnceEver(d.Kind) || OnceDaily(d.Kind) ? "" : d.Detail)).ToList();
            var months = combined.GroupBy(entry => entry.Day.ToString("yyyy-MM", CultureInfo.InvariantCulture)).ToArray();
            var remaining = combined.Count;
            var inline = new List<DiaryEntry>();
            foreach (var month in months)
            {
                if (archived.Contains(month.Key) || remaining > 400 && month != months[^1])
                    _files[$"pet-diary\\{id}\\{month.Key}.json"] = Bytes(month.ToList());
                else inline.AddRange(month);
                remaining -= month.Count();
            }
            return inline;
        }

        private string? Edit(string key, string? old, string? left, string? right) => Edit(key, old, left, right, (x, y) => x == y);

        private T? Edit<T>(string key, T? old, T? left, T? right, Func<T?, T?, bool> equal) where T : class
        {
            var first = _a.MergeFacts?.Edits.GetValueOrDefault(key) ?? 0;
            var second = _b.MergeFacts?.Edits.GetValueOrDefault(key) ?? 0;
            var same = equal(left, right);
            var useLeft = same || (HasBase && equal(right, old) || !HasBase && right == null)
                || !(HasBase && equal(left, old) || !HasBase && left == null) && first >= second;
            var stamp = same ? Math.Max(first, second) : useLeft ? first : second;
            if (stamp > 0) _facts.Edits[key] = stamp;
            else _facts.Edits.Remove(key);
            return useLeft ? left : right;
        }

        private string? Choose(string? old, string? left, string? right)
        {
            if (left == right || HasBase && right == old) return left;
            if (HasBase && left == old) return right;
            return left ?? right;
        }

        private IEnumerable<T> MergeSet<T>(IEnumerable<T> old, IEnumerable<T> left, IEnumerable<T> right)
        {
            var union = left.Union(right);
            return HasBase ? union.Except(old.Except(left.Intersect(right))) : union;
        }

        private int Count(int before, int left, int right, IEnumerable<DateOnly>? old, IEnumerable<DateOnly>? aDays,
            IEnumerable<DateOnly>? bDays, IEnumerable<DateOnly> merged)
        {
            if (!HasBase) return Math.Max(left, right);
            var historical = Delta(Math.Max(0, before - (old?.Count() ?? 0)), Math.Max(0, left - (aDays?.Count() ?? 0)),
                Math.Max(0, right - (bDays?.Count() ?? 0)), int.MaxValue);
            return (int)Math.Min(int.MaxValue, (long)historical + merged.Count());
        }

        private int Delta(int old, int left, int right, int cap, int correction = 0)
            => (int)Math.Clamp(HasBase ? (long)left + right - old - correction : Math.Max(left, right), 0, cap);
        private double Sum(double old, double left, double right) => HasBase ? Round(left + right - old) : Math.Max(left, right);
    }

    private static ILookup<string, DiaryEntry> Diaries(PetChoiceSave save) =>
        save.Household.Pets.SelectMany(p => p.Value.Diary.Select(entry => (p.Key, entry)))
            .Concat(save.Files.Where(f => f.Key.StartsWith("pet-diary\\", StringComparison.OrdinalIgnoreCase))
                .SelectMany(f => JsonSerializer.Deserialize<List<DiaryEntry>>(f.Value!, Json)!
                    .Select(entry => (f.Key.Split('\\')[1].ToLowerInvariant(), entry))))
            .ToLookup(p => p.Item1, p => p.entry);

    private static Dictionary<string, byte[]> Designs(PetChoiceSave? save) =>
        save?.Files.Where(f => f.Key.StartsWith("pets\\", StringComparison.OrdinalIgnoreCase) && f.Key.Count(c => c == '\\') == 1)
            .ToDictionary(f => PetBundle.ReadDesign(f.Value!).Id, f => f.Value!) ?? new();
    private static Dictionary<string, string> Moods(PetChoiceSave? save) =>
        save?.Files.GetValueOrDefault(PetBundle.Moods) is { } moods
            ? JsonSerializer.Deserialize<Dictionary<string, string>>(moods, Json)! : new();
    private static bool SameBytes(byte[]? a, byte[]? b) => a == null ? b == null : b != null && a.AsSpan().SequenceEqual(b);
    private static int Left(PetRecord pet, Snack snack) => pet.Pantry.GetValueOrDefault(snack, PetCare.FirstSnacks);
    private static double Round(double value) => Math.Round(Math.Clamp(value, -1e12, 1e12), 2);
    private static IOrderedEnumerable<string> Sorted(IEnumerable<string> values) => values.Order(StringComparer.Ordinal);
    private static byte[] Bytes<T>(T value) => JsonSerializer.SerializeToUtf8Bytes(value, Json);
    private static T Clone<T>(T value) => JsonSerializer.Deserialize<T>(Bytes(value), Json)!;
    private static DateOnly? EarlierDay(DateOnly? a, DateOnly? b) => a == null || b < a ? b : a;
    private static DateOnly? LatestDay(DateOnly? a, DateOnly? b) => a == null || b > a ? b : a;
    private static bool OnceEver(DiaryKind kind) => kind is DiaryKind.Met or DiaryKind.FirstDrink or DiaryKind.FirstLift or DiaryKind.FirstStroke
        or DiaryKind.CrossFirst;
    private static bool OnceDaily(DiaryKind kind) => kind is DiaryKind.FirstTry or DiaryKind.MealGood or DiaryKind.BoredOfFood
        or DiaryKind.MissedFav or DiaryKind.Hungry or DiaryKind.Thirsty or DiaryKind.Glum or DiaryKind.Stuffed or DiaryKind.Petted
        or DiaryKind.Greeted or DiaryKind.Carried or DiaryKind.Drank or DiaryKind.Annoyed or DiaryKind.Woken or DiaryKind.Ride
        or DiaryKind.Dizzy or DiaryKind.Typing or DiaryKind.Fainted or DiaryKind.Song
        or DiaryKind.CrossCarried or DiaryKind.CrossSent or DiaryKind.CrossCalled or DiaryKind.CrossMany;
}
