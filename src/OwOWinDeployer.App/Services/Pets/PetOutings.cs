namespace OwOWinDeployer.App.Services.Pets;

public enum OutingKind { Found, Ate, Drank, Fun, Friend, Rain, Long }

/// <summary>What happens to a pet that is out. The texts are <c>pets.outing.&lt;kind&gt;.&lt;variant&gt;</c>.</summary>
public static class PetOutings
{
    /// <summary>So many trips of a day bring something back, for all pets together; trips are no snack machine.</summary>
    public const int MostADay = 3;
    public const int Variants = 2;
    /// <summary>A trip that was cut shorter than this brings nothing.</summary>
    public static readonly TimeSpan Shortest = TimeSpan.FromSeconds(20);

    // Of a hundred trips; in the other forty nothing happens.
    private static readonly (OutingKind Kind, int Share)[] Shares =
    {
        (OutingKind.Found, 20), (OutingKind.Ate, 9), (OutingKind.Drank, 9), (OutingKind.Fun, 8),
        (OutingKind.Friend, 6), (OutingKind.Rain, 4), (OutingKind.Long, 4),
    };

    /// <summary>Null when nothing happens. What cannot be, such as a meal for a full pet, was just fun.</summary>
    public static OutingKind? Choose(double fed, double watered, bool pantryHasRoom, Random random)
    {
        var at = random.Next(100);
        foreach (var (kind, share) in Shares)
        {
            if ((at -= share) >= 0) continue;
            var impossible = kind == OutingKind.Found && !pantryHasRoom || kind == OutingKind.Ate && fed >= PetCare.Full || kind == OutingKind.Drank && watered >= PetCare.Full;
            return impossible ? OutingKind.Fun : kind;
        }
        return null;
    }
}
