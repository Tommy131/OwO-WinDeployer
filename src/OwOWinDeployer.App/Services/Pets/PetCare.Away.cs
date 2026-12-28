namespace OwOWinDeployer.App.Services.Pets;

/// <summary>What happens while nobody does anything with the pet: its dreams and what it finds on a trip.</summary>
public sealed partial class PetCare
{
    /// <summary>A dream that is waiting for the morning.</summary>
    public bool HasDreamt => Household.Pets.Values.Any(p => p.Dreams?.Had?.Count > 0);

    /// <summary>Call while the pet on the desktop sleeps in bedtime. Returns the dream that comes now, for the bubble.</summary>
    public string? Dream(DateTime utc, DateOnly morning)
    {
        if (!CanCare) return null;
        if (_pet is not { } design) return null;
        var pet = Of(design.Id);
        if (pet.Dreams is not { } night || morning > night.Morning)
        {
            Dawn(utc, morning);
            pet.Dreams = new() { Morning = morning, DueUtc = utc + PetDreams.FirstAfter(_random), Left = _random.Next(1, PetDreams.Most + 1) };
            Done(utc);
            return null;
        }
        // An earlier night than the last one: the clock was set back.
        if (morning != night.Morning || night.Left <= 0) return null;
        if (night.DueUtc - utc > PetDreams.LongestWait) night.DueUtc = utc + PetDreams.FirstAfter(_random);
        if (utc < night.DueUtc) return null;
        night.Had ??= new();
        var dream = PetDreams.Choose(pet, morning, night.Had, _random);
        night.Had.Add(dream);
        night.Left--;
        night.DueUtc = utc + PetDreams.NextAfter(_random);
        Done(utc);
        return dream;
    }

    /// <summary>Writes down the dreams of every night that is over. <paramref name="night"/> is the one that still goes on.</summary>
    public void Dawn(DateTime utc, DateOnly? night)
    {
        if (!CanCare) return;
        var written = false;
        foreach (var pet in Household.Pets.Values)
        {
            if (pet.Dreams is not { Had.Count: > 0 } past || past.Morning == night) continue;
            foreach (var dream in past.Had) Write(pet, utc, past.Morning, DiaryKind.Dream, dream);
            past.Had.Clear();
            past.Left = 0;
            written = true;
        }
        if (written) Done(utc);
    }

    /// <summary>The pet is back after this long. Returns what it has to tell, as <c>kind.variant[:snack]</c>.</summary>
    public string? Outing(TimeSpan away, DateTime utc, DateOnly today)
    {
        if (!CanCare) return null;
        if (_pet is not { } design || away < PetOutings.Shortest) return null;
        // Days after today count too, so that setting the clock back pays nothing again.
        if (Household.Pets.Values.Sum(p => p.Diary.Count(d => d.Kind == DiaryKind.Outing && d.Day >= today)) >= PetOutings.MostADay) return null;
        var pet = Of(design.Id);
        var room = design.Menu.Any(s => Left(design.Id, s) < MostSnacks);
        if (PetOutings.Choose(pet.Fed, pet.Watered, room, _random) is not { } kind) return null;

        Snack? snack = null;
        switch (kind)
        {
            case OutingKind.Found: snack = Stock(design); break;
            case OutingKind.Ate:
                var liked = design.Menu.Where(s => design.TasteOf(s) != Taste.Disliked).ToList();
                snack = liked.Count > 0 ? liked[_random.Next(liked.Count)] : design.Menu[_random.Next(design.Menu.Count)];
                pet.Fed = Math.Min(100, pet.Fed + 12);
                break;
            case OutingKind.Drank: pet.Watered = Math.Min(100, pet.Watered + 15); break;
            case OutingKind.Fun: Cheer(design, pet, 6); break;
            case OutingKind.Friend:
                Cheer(design, pet, 9);
                // Somebody from home, if there is anybody.
                var others = Household.Pets.Where(p => p.Key != design.Id && p.Value.MetOn != null).Select(p => p.Key).ToList();
                if (others.Count > 0) Meet(design.Id, others[_random.Next(others.Count)], today);
                break;
            case OutingKind.Rain: pet.Mood = Fall(pet.Mood, 6); break;
            case OutingKind.Long: (pet.Fed, pet.Watered) = (Fall(pet.Fed, 6), Fall(pet.Watered, 8)); break;
        }
        var told = $"{kind.ToString().ToLowerInvariant()}.{1 + _random.Next(PetOutings.Variants)}" + (snack is { } s2 ? ":" + s2 : "");
        SearchTrip(design, pet);
        Write(pet, utc, today, DiaryKind.Outing, told);
        Done(utc);
        return told;
    }
}
