using OwOWinDeployer.App.Services.Pets;
using Xunit;

namespace OwOWinDeployer.App.Tests;

public class NightWatchTests
{
    private const int From = 23 * 60 + 30, To = 6 * 60;
    private static readonly DateTimeOffset Evening = new(2026, 3, 1, 23, 0, 0, TimeSpan.Zero);
    private static DateTimeOffset At(int hour, int minute = 0) => new(2026, 3, hour >= 12 ? 1 : 2, hour, minute, 0, TimeSpan.Zero);

    private sealed class User
    {
        public NightLog Log = new();
        public NightWatch Watch = new();
        public DateTimeOffset Now = Evening, LastInput = Evening;
        public void Look(int from = From, int to = To) => Watch.Step(Log, Now, Now - LastInput, from, to);
        /// <summary>At the computer until then.</summary>
        public User Works(DateTimeOffset until) { while (Now < until) { Now = Now.AddSeconds(20); LastInput = Now; Look(); } return this; }
        /// <summary>Gone until then while the program runs.</summary>
        public User Leaves(DateTimeOffset until) { while (Now < until) { Now = Now.AddSeconds(20); Look(); } return this; }
        /// <summary>Asleep or shut down: nothing runs.</summary>
        public User Off(DateTimeOffset until) { Now = until; return this; }
        public (int Late, int All) Counts => (Log.Late, Log.AllNighters);
    }

    private static User Morning(User user) => user.Off(At(7)).Works(At(7, 5));

    [Theory]
    [InlineData(29, 0)]
    [InlineData(31, 1)]
    public void ALateNight_TakesHalfAnHourOfUse(int minutes, int late)
    {
        var user = new User().Works(At(23, 30)).Works(At(23, 30).AddMinutes(minutes)).Off(At(5));
        Assert.Equal((late, 0), Morning(user).Counts);
        Assert.Equal(late == 1 ? new DateOnly(2026, 3, 1) : null, user.Log.LastOn);
    }

    [Fact]
    public void UseAddsUp_AcrossMidnight_AsOneNight()
    {
        var user = new User().Works(At(23, 50)).Leaves(At(0, 40)).Works(At(0, 55)).Leaves(At(4));
        Assert.Equal((1, 0), Morning(user).Counts);
        Assert.Equal((1, 0), Morning(user).Counts);   // once
    }

    [Fact]
    public void BeforeAndAfterBedtime_DoesNotCount()
    {
        var user = new User().Works(At(23, 30)).Leaves(At(6)).Works(At(7));
        Assert.Equal((0, 0), user.Counts);
    }

    [Theory]
    [InlineData(119, 0, 1)]
    [InlineData(120, 1, 0)]
    public void AnAllNighter_HasNoBreakOfTwoHours_AndIsNotAlsoLate(int away, int late, int all)
    {
        var user = new User().Works(At(1));
        user.Leaves(user.Now.AddMinutes(away)).Works(At(6, 10));
        Assert.Equal((late, all), user.Counts);
    }

    [Fact]
    public void SleepAndShutdown_AreAbsence_ButAShortOneIsNoBreak()
    {
        Assert.Equal((1, 0), new User().Works(At(1)).Off(At(3, 30)).Works(At(6, 10)).Counts);
        Assert.Equal((0, 1), new User().Works(At(1)).Off(At(2, 30)).Works(At(6, 10)).Counts);
        // In bed from early on, and back late at night: the first hours were not stayed up through.
        Assert.Equal((1, 0), new User().Off(At(2)).Works(At(6, 10)).Counts);
    }

    [Fact]
    public void TheLastHours_CountAsAbsence_EvenWhenTheProgramWasClosed()
    {
        Assert.Equal((1, 0), Morning(new User().Works(At(4))).Counts);
        Assert.Equal((0, 1), Morning(new User().Works(At(4, 30))).Counts);
    }

    [Fact]
    public void RestartingDuringTheNight_GoesOnWithIt()
    {
        var user = new User().Works(At(23, 50));
        user.Watch = new NightWatch();
        user.Off(At(23, 55)).Works(At(0, 10));
        Assert.Equal((1, 0), Morning(user).Counts);
    }

    [Fact]
    public void ANightThatIsNotOver_IsNotCountedYet()
    {
        var user = new User().Works(At(2));
        Assert.Equal((0, 0), user.Counts);
        Assert.Equal(new DateOnly(2026, 3, 1), user.Log.Open!.Date);
    }

    [Fact]
    public void AClockSetBack_CountsNothingTwice_AndAJumpAddsNoUse()
    {
        var user = Morning(new User().Works(At(1)));
        Assert.Equal((1, 0), user.Counts);
        user.Now = At(23, 40);
        user.Works(At(1));
        Assert.Null(user.Log.Open);
        Assert.Equal((1, 0), Morning(user).Counts);

        var jumped = new User().Works(At(23, 35));
        jumped.Off(At(5, 59)).Works(At(7));
        Assert.Equal((0, 0), jumped.Counts);
    }

    [Fact]
    public void ANewBedtime_DoesNotTouchTheNightThatRuns()
    {
        var user = new User().Works(At(0, 30));
        while (user.Now < At(1)) { user.Now = user.Now.AddSeconds(20); user.LastInput = user.Now; user.Look(from: 2 * 60, to: 8 * 60); }
        Assert.Equal(At(6).UtcDateTime, user.Log.Open!.EndUtc);
        Morning(user);
        Assert.Equal((1, 0), user.Counts);
    }

    [Fact]
    public void Reminders_ComeCloserTogether_DownToAFloor()
    {
        var user = new User().Works(At(23, 30));
        var due = new List<double>();
        while (user.Now < At(1, 45))
        {
            user.Works(user.Now.AddSeconds(20));
            if (!NightWatch.NagDue(user.Log, user.Now.UtcDateTime)) continue;
            due.Add((user.Now - At(23, 30)).TotalMinutes);
            NightWatch.Nagged(user.Log);
        }
        Assert.Equal(new double[] { 30, 50, 65, 75, 85, 95, 105, 115, 125, 135 }, due.Select(m => Math.Round(m)));
    }

    [Fact]
    public void ABreakStartsTheRemindersOver_AndNoMoreTonightEndsWithTheNight()
    {
        var user = new User().Works(At(0, 30));
        NightWatch.Nagged(user.Log);
        user.Leaves(At(2, 40)).Works(At(3));
        Assert.False(NightWatch.NagDue(user.Log, user.Now.UtcDateTime));
        user.Works(At(3, 11));
        Assert.True(NightWatch.NagDue(user.Log, user.Now.UtcDateTime));
        Assert.True(NightWatch.CanMute(user.Log, user.Now.UtcDateTime));
        NightWatch.Mute(user.Log);
        user.Works(At(4));
        Assert.False(NightWatch.NagDue(user.Log, user.Now.UtcDateTime));
        Assert.False(NightWatch.CanMute(user.Log, user.Now.UtcDateTime));
        Morning(user);
        user.Off(At(23, 30).AddDays(1)).Works(At(0, 5).AddDays(1));
        Assert.True(NightWatch.NagDue(user.Log, user.Now.UtcDateTime));
    }

    [Fact]
    public void TheNights_AreSaved_WithWhatALaterVersionWrote_AndOldSavesLoad()
    {
        var folder = Directory.CreateTempSubdirectory("owo-night").FullName;
        try
        {
            var file = Path.Combine(folder, "pet-care.json");
            File.WriteAllText(file, """{ "DaysTogether": 3 }""");
            var care = new PetCare(file);
            Assert.Equal((0, 0, 3), (care.Household.Nights.Late, care.Household.Nights.AllNighters, care.Household.DaysTogether));
            care.WatchNight(At(0, 30), TimeSpan.Zero, From, To);
            care.Save();
            Assert.Equal(new DateOnly(2026, 3, 1), new PetCare(file).Household.Nights.Open!.Date);
            File.WriteAllText(file, """{ "Nights": { "Late": 2, "Later": true } }""");
            care = new PetCare(file);
            care.Save();
            Assert.Equal(2, care.Household.Nights.Late);
            Assert.Contains("Later", File.ReadAllText(file));
            care.ResetNights(At(7).UtcDateTime);
            Assert.Equal(0, new PetCare(file).Household.Nights.Late);
        }
        finally { Directory.Delete(folder, true); }
    }

    [Fact]
    public void ShakenAwake_CostsALittle_ButNotInTheFirstDays_AndIsWrittenOnce()
    {
        var day = new DateOnly(2026, 3, 1);
        var noon = new DateTime(2026, 3, 1, 12, 0, 0, DateTimeKind.Utc);
        var care = new PetCare(null, new Random(1));
        care.Welcome(PetLibrary.Get("owl"), noon, day);
        var owl = care.Of("owl");
        owl.Bond = 40;
        care.Rouse(noon, day);
        Assert.Equal(40, owl.Bond);
        Assert.True(owl.Mood < 70);
        care.Rouse(noon.AddDays(5), day.AddDays(5));
        care.Rouse(noon.AddDays(5).AddMinutes(2), day.AddDays(5));
        Assert.Equal(36, owl.Bond);
        for (var i = 3; i < 20; i++) care.Rouse(noon.AddDays(5).AddMinutes(i * 2), day.AddDays(5));
        Assert.Equal(40 - PetCare.MostLossADay, owl.Bond);
        Assert.Equal(2, owl.Diary.Count(d => d.Kind == DiaryKind.Woken));
    }
}
