using System.Windows;
using OwOWinDeployer.App.Services.Ftp;
using OwOWinDeployer.App.ViewModels.Ftp;
using OwOWinDeployer.App.Views.Ftp;
using Xunit;

namespace OwOWinDeployer.App.Tests.Ftp;

public sealed class FtpConflictTests
{
    private static readonly DateTime Then = new(2025, 1, 1, 12, 0, 0);

    [Fact]
    public async Task EachFileGetsItsOwnAnswerAndOnlyOlderOnesAreReplaced()
    {
        var names = new[] { "replace", "skip", "both", "older", "newer", "unknown", "fresh" };
        var plan = names.Select(x => new FtpTransferRequest(FtpTransferDirection.Upload, x, "/in/" + x, 1, Guid.Empty) { SourceModified = Then }).ToList();
        var there = new FtpExistingName[]
        {
            new("replace", false, 2, Then), new("skip", false, 2, Then), new("both", false, 2, Then),
            new("older", false, 2, Then.AddMinutes(-1)), new("newer", false, 2, Then.AddMinutes(1)), new("unknown", false, 2),
        };
        var conflicts = new FtpConflicts("/in", false, _ => Task.FromResult<IReadOnlyList<FtpExistingName>>(there));
        var found = await conflicts.FindAsync(plan);
        Assert.Equal((2, (DateTime?)Then), (found[0].Size, found[0].Modified));

        var result = conflicts.Apply(plan, found,
        [
            FtpConflictChoice.Overwrite, FtpConflictChoice.Skip, FtpConflictChoice.KeepBoth,
            FtpConflictChoice.OverwriteOlder, FtpConflictChoice.OverwriteOlder, FtpConflictChoice.OverwriteOlder,
        ]);

        Assert.Equal("/in/replace:Overwrite /in/both (2):Fail /in/older:Overwrite /in/fresh:Fail",
            string.Join(" ", result.Select(x => $"{x.DestinationPath}:{x.Conflict}")));
    }

    [Fact]
    public void TheDialogStartsWithTheHarmlessAnswer()
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            try
            {
                var request = new FtpTransferRequest(FtpTransferDirection.Upload, "a", "/a", 1, Guid.Empty);
                var dialog = new FtpConflictDialog([new(request, 1, null), new(request, 1, Then)]);
                Assert.All(dialog.Answers, x => Assert.Equal(FtpConflictChoice.KeepBoth, x));
                dialog.ApplyToAll(FtpConflictChoice.OverwriteOlder);
                Assert.All(dialog.Answers, x => Assert.Equal(FtpConflictChoice.OverwriteOlder, x));
            }
            catch (Exception ex) { error = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        Assert.Null(error);
    }
}
