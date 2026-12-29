using OwOWinDeployer.App.Services.Link;
using OwOWinDeployer.App.Services.Link.Typing;
using OwOWinDeployer.App.Services.Sys;
using Xunit;

namespace OwOWinDeployer.App.Tests;

public sealed class TypingTests
{
    private static void Read(TypingRun run, string text, long now, int presses = 1, int? caret = null,
        string field = "edit", bool paste = false, bool enter = false, bool delete = false)
    {
        if (paste) run.Shortcut(now);
        run.Observe(new(field, text, caret ?? text.Length, true), new(presses, enter, delete), default, now);
    }

    [Theory]
    [InlineData("", "pl", "plain", 2, 3, "plain")]
    [InlineData("old ", "old p", "old plain", 1, 4, "plain")]
    // The first reading came before the first letter.
    [InlineData("old ", "old ", "old plain", 1, 4, "plain")]
    // An input method: five keys and a space make two characters.
    [InlineData("old", "old", "old\u4F60\u597D", 1, 5, "\u4F60\u597D")]
    [InlineData("old", "old", "old\u4F60", 1, 1, "\u4F60")]
    // More keys than letters, and more letters than keys.
    [InlineData("old", "old", "oldab", 1, 5, "ab")]
    [InlineData("old", "olda", "oldabcdef", 1, 2, "bcdef")]
    public void TheLettersBeforeTheFirstReadingAreFoundAndOlderTextIsNot(string there, string first, string next, int early, int later, string sent)
    {
        var run = new TypingRun();
        run.Observe(new("edit", first, first.Length, false), new(early), default, 100);
        Assert.StartsWith(there, first);
        run.Observe(new("edit", next, next.Length, false), new(later), default, 400, quiet: true);
        Assert.Equal(sent, run.Next(400)?.Text);
    }

    [Fact]
    public void EarlyLettersFollowInTheFirstPauseAndNeverAfterADeletion()
    {
        var run = new TypingRun();
        run.Observe(new("edit", "old pl", 6, false), new(2), default, 100);
        run.Observe(new("edit", "old plain", 9, false), new(3), default, 250);
        Assert.Equal("ain", run.Next(250)?.Text);
        run.Observe(new("edit", "old plain", 9, false), default, default, 400, quiet: true);
        Assert.Equal("plain", run.Next(400)?.Text);

        run = new();
        run.Observe(new("edit", "old pl", 6, false), new(2), default, 100);
        run.Observe(new("edit", "old pla", 7, false), new TypingInput(2).Add(TypingKey.Delete), default, 400, quiet: true);
        Assert.Equal("a", run.Next(400)?.Text);
    }

    [Fact]
    public void ComposedTextReplacesPhoneticsAndDeletionUpdatesWholeRun()
    {
        var run = new TypingRun();
        Read(run, "existing", 0, 0);
        Read(run, "existingni", 125, 2);
        var first = run.Next(125)!.Value;
        Assert.Equal("ni", first.Text);
        Read(run, "existing\u4f60", 250);
        Assert.Equal(first with { Sequence = 2, Text = "\u4f60" }, run.Next(250));
        Read(run, "existing", 375, 0, delete: true);
        Assert.Equal(first with { Sequence = 3, Text = "" }, run.Next(375));
    }

    [Fact]
    public void EnterCanCommitAnImeReplacementBeforeEndingTheRun()
    {
        var run = new TypingRun();
        Read(run, "", 0, 0);
        Read(run, "nihon", 125);
        var first = run.Next(125)!.Value;
        Read(run, "\u65e5\u672c", 250, enter: true);
        Assert.Equal(first with { Text = "\u65e5\u672c", Sequence = 2 }, run.Next(250));
        // The line stays readable on the other screen and fades there.
        Assert.Null(run.Next(375));
        Read(run, "\u65e5\u672c!", 500);
        var second = run.Next(500)!.Value;
        Assert.Equal("!", second.Text);
        Assert.NotEqual(first.Run, second.Run);
    }

    [Fact]
    public void ASentChatLineIsNotTakenAwayFromTheOtherScreen()
    {
        var run = new TypingRun();
        Read(run, "", 0, 0);
        Read(run, "hello", 125, 5);
        var first = run.Next(125)!.Value;
        Assert.Equal("hello", first.Text);
        Read(run, "", 250, enter: true);
        Assert.Null(run.Next(250));
        Read(run, "n", 375);
        var second = run.Next(375)!.Value;
        Assert.Equal("n", second.Text);
        Assert.NotEqual(first.Run, second.Run);
    }

    [Fact]
    public void EnterThatClosesTheFieldStillSendsTheLastLetters()
    {
        var run = new TypingRun();
        Read(run, "", 0, 0);
        Read(run, "fin", 125, 3);
        var first = run.Next(125)!.Value;
        Read(run, "find", 150);
        run.Observe(null, new(1, true), default, 175);
        Assert.Equal(first with { Text = "find", Sequence = 2 }, run.Next(250));
        Assert.Null(run.Next(375));
    }

    [Fact]
    public void CaretJumpFieldChangeSingleLineEnterAndIdleEndRuns()
    {
        var run = new TypingRun();
        Read(run, "old", 0, 0);
        Read(run, "oldx", 125);
        Assert.Equal("x", run.Next(125)!.Value.Text);
        Read(run, "oldx", 250, caret: 0);
        Assert.True(run.Next(250)!.Value.Ended);
        Read(run, "yoldx", 375, caret: 1);
        Assert.Equal("y", run.Next(375)!.Value.Text);
        Read(run, "other", 500, field: "another");
        Assert.True(run.Next(500)!.Value.Ended);
        Read(run, "otherz", 625, field: "another");
        Assert.Equal("z", run.Next(625)!.Value.Text);
        Read(run, "otherz", 750, field: "another", enter: true);
        Assert.Null(run.Next(750));
        Read(run, "otherzw", 875, field: "another");
        Assert.Equal("w", run.Next(875)!.Value.Text);
        Assert.True(run.Next(8875)!.Value.Ended);
        Assert.Null(run.Next(9000));
    }

    [Fact]
    public void ExistingSuffixAndSetValueAreNeverPartOfAnInsertion()
    {
        var run = new TypingRun();
        Read(run, "aaa", 0, 0, caret: 0);
        Read(run, "aaaa", 125, caret: 1);
        Assert.Equal("a", run.Next(125)!.Value.Text);
        run.Reset();
        run.Observe(new("value", "prefix-suffix", null, false), default, default, 250);
        run.Observe(new("value", "prefixNEW-suffix", null, false), new(3), default, 375);
        Assert.Null(run.Next(375));
        run.Observe(new("value", "prefixNEW-suffix!", null, false), new(1), default, 500);
        Assert.Equal("!", run.Next(500)!.Value.Text);
    }

    [Fact]
    public void PasteShortcutAndChangesWithoutPressesMoveTheStart()
    {
        var run = new TypingRun();
        Read(run, "", 0, 0);
        Read(run, "x", 125);
        Assert.Equal("x", run.Next(125)!.Value.Text);
        Read(run, "xPASTE", 250, paste: true);
        Assert.True(run.Next(250)!.Value.Ended);
        Read(run, "xPASTE!", 375);
        Assert.Equal("!", run.Next(375)!.Value.Text);
        Read(run, "xPASTE!mouse", 500, 0);
        Assert.True(run.Next(500)!.Value.Ended);
        Read(run, "xPASTE!mouse?", 625);
        Assert.Equal("?", run.Next(625)!.Value.Text);
    }

    [Fact]
    public void OnlyTextKeysCanGrowAndDeleteCanOnlyShrink()
    {
        var run = new TypingRun();
        Read(run, "", 0, 0);
        run.Observe(new("edit", "fake", 4, true), default(TypingInput).Add(TypingKey.Navigation), default, 125);
        Assert.Null(run.Next(125));
        Read(run, "fakeplus", 250, 0, delete: true);
        Assert.Null(run.Next(250));
        Read(run, "fakeplus!", 375);
        Assert.Equal("!", run.Next(375)!.Value.Text);
        Read(run, "fakeplus", 500, 0, delete: true);
        Assert.Equal("", run.Next(500)!.Value.Text);
    }

    [Fact]
    public void GrowthUsesRunesAndPressesSinceLastChange()
    {
        var run = new TypingRun();
        Read(run, "", 0, 0);
        Read(run, "", 125, 6);
        Read(run, "", 250, 2);
        Read(run, string.Concat(Enumerable.Repeat("\U0001f680", 12)), 375, 0);
        Assert.Equal(24, run.Next(375)!.Value.Text.Length);
        var text = string.Concat(Enumerable.Repeat("\U0001f680", 12)) + "123456789";
        Read(run, text, 500, 1);
        Assert.True(run.Next(500)!.Value.Ended);
        Read(run, text + "!", 625);
        Assert.Equal("!", run.Next(625)!.Value.Text);
    }

    [Fact]
    public void ShortcutDuringReadDiscardsThatReadAndQuarantinesSlowPaste()
    {
        var run = new TypingRun();
        Read(run, "pre", 0, 0);
        Read(run, "prex", 125);
        var shown = run.Next(125)!.Value;
        var revision = run.Revision;
        run.Shortcut(250);
        run.Observe(new("edit", "prexstale", 9, true), new(1), default, 250, revision: revision);
        Assert.Equal(shown.Run, run.Next(250)!.Value.Run);
        Read(run, "prex", 375, 0);
        Read(run, "prexslowpaste!", 500, 1);
        Assert.Null(run.Next(500));
        Read(run, "prexslowpaste!y", 625);
        Assert.Equal("y", run.Next(625)!.Value.Text);
        run.Shortcut(750);
        Assert.True(run.Next(750)!.Value.Ended);
        Read(run, "prexslowpaste!y", 800, 0);
        Read(run, "prexslowpaste!yz", 3750);
        Assert.Equal("z", run.Next(3750)!.Value.Text);
    }

    [Fact]
    public void PressesDuringReadApplyNowAndRemainForTheNextRead()
    {
        var run = new TypingRun();
        Read(run, "", 0, 0);
        run.Observe(new("edit", "123456789", 9, true), new(1), new(4), 125);
        var shown = run.Next(125)!.Value;
        Assert.Equal("123456789", shown.Text);
        run.Observe(new("edit", "123456789abcdefghi", 18, true), new(5), default, 250);
        Assert.Equal(shown with { Sequence = 2, Text = "123456789abcdefghi" }, run.Next(250));
    }

    [Fact]
    public void SelectionDefersPublicationAndRetainsBaselineAndBudgetUntilIdle()
    {
        var run = new TypingRun();
        Read(run, "", 0, 0);
        Read(run, "x", 125);
        var first = run.Next(125)!.Value;
        run.Observe(null, new(8), default, 250, deferred: true);
        Assert.Null(run.Next(250));
        Read(run, "x123456789", 375, 0);
        Assert.Equal(first with { Sequence = 2, Text = "x123456789" }, run.Next(375));
        run.Observe(null, default, default, 500, deferred: true);
        Assert.True(run.Next(8250)!.Value.Ended);
    }

    [Theory]
    [InlineData(0x56, true, false, false, false, false, "Shortcut")]
    [InlineData(0x56, true, false, true, false, false, "Shortcut")]
    [InlineData(0x56, false, false, false, true, false, "Shortcut")]
    [InlineData(0x2d, false, false, true, false, false, "Shortcut")]
    [InlineData(0x58, false, true, false, false, false, "Shortcut")]
    [InlineData(0x51, true, true, false, false, true, "Text")]
    [InlineData(0xba, false, false, true, false, false, "Text")]
    [InlineData(0x60, false, false, false, false, false, "Text")]
    [InlineData(0x20, false, false, false, false, false, "Text")]
    [InlineData(0x20, true, false, false, false, false, null)]
    [InlineData(0x20, false, false, false, true, false, null)]
    [InlineData(0x20, false, true, false, false, false, "Shortcut")]
    [InlineData(0x0d, false, false, false, false, false, "Enter")]
    [InlineData(0x08, false, false, false, false, false, "Delete")]
    [InlineData(0x2e, false, false, false, false, false, "Delete")]
    [InlineData(0x25, false, false, false, false, false, "Navigation")]
    [InlineData(0x24, false, false, false, false, false, "Navigation")]
    [InlineData(0x23, false, false, false, false, false, "Navigation")]
    [InlineData(0x21, false, false, false, false, false, "Navigation")]
    [InlineData(0x09, false, false, false, false, false, "Navigation")]
    [InlineData(0x1b, false, false, false, false, false, "Navigation")]
    [InlineData(0x70, false, false, false, false, false, "Navigation")]
    public void KeyboardReportsOnlyInputClasses(int key, bool ctrl, bool alt, bool shift, bool win, bool rightAlt, string? expected)
        => Assert.Equal(expected, KeyboardMonitor.ClassifyTypingKey(key, ctrl, alt, shift, win, rightAlt)?.ToString());

    [Fact]
    public void UpdatesAreSpacedAndTheStartMovesAtTheUnicodeLimit()
    {
        var run = new TypingRun();
        var body = string.Concat(Enumerable.Repeat("\U0001f680", 300));
        Read(run, "", 0, 0);
        Read(run, body, 125, 300);
        var first = run.Next(125)!.Value;
        Assert.Equal(body, first.Text);
        Read(run, body + "a", 145);
        Assert.Null(run.Next(249));
        Assert.True(run.Next(250)!.Value.Ended);
        Assert.Null(run.Next(374));
        var second = run.Next(375)!.Value;
        Assert.NotEqual(first.Run, second.Run);
        Assert.Equal("a", second.Text);
        run.Reset();
        Assert.Null(run.Next(500));
    }

    [Theory]
    [InlineData("1Password", "Anything", 0)]
    [InlineData("Bitwarden", "Anything", 0)]
    [InlineData("KeePassXC", "Anything", 0)]
    [InlineData("mstsc", "Anything", 0)]
    [InlineData("cmd", "Anything", 0)]
    [InlineData("Windowsexplorer", "ConsoleWindowClass", 0)]
    [InlineData("Windowsexplorer", "RAIL_WINDOW", 0)]
    [InlineData("logonui", "Anything", 0)]
    [InlineData("consent", "Anything", 0)]
    [InlineData("Editor", "Anything", 1)]
    [InlineData("Editor", "Anything", 17)]
    [InlineData("Editor", "Anything", null)]
    public void PrivateWindowsAreExcluded(string program, string kind, int? affinity)
        => Assert.False(TypingPrivacy.WindowAllowed(false, program, kind, (uint?)affinity));

    [Fact]
    public void OnlyKnownNonPasswordFieldsOutsideTheAppAreRead()
    {
        Assert.False(TypingPrivacy.WindowAllowed(true, "OwO", "Window", 0));
        Assert.True(TypingPrivacy.WindowAllowed(false, "Editor", "Window", 0));
        Assert.False(TypingPrivacy.FieldAllowed(true, false));
        Assert.False(TypingPrivacy.FieldAllowed(false, true));
        Assert.False(TypingPrivacy.FieldAllowed(null, false));
        Assert.False(TypingPrivacy.FieldAllowed(false, null));
        Assert.True(TypingPrivacy.FieldAllowed(false, false));
    }

    [Fact]
    public void NativePasswordAndReadOnlyRulesFailClosed()
    {
        Assert.True(TypingPrivacy.PasswordStyle("UnknownEditor", 0x20));
        Assert.False(TypingPrivacy.PasswordStyle("Button", 0x20));
        Assert.Null(TypingPrivacy.PasswordStyle("Edit", null));
        Assert.False(TypingPrivacy.Readable(false, true, false, false));
        Assert.False(TypingPrivacy.Readable(false, false, true, null));
        Assert.False(TypingPrivacy.Readable(false, false, null, true));
        Assert.False(TypingPrivacy.Readable(true, false, null, null));
        Assert.True(TypingPrivacy.Readable(false, false, null, null));
    }

    [Fact]
    public void RevealedPasswordFieldRemainsExcludedUntilItsWindowIsGone()
    {
        var memory = new PasswordFields();
        var window = new TypingTarget(10, 1);
        Assert.True(memory.Exclude(window, "id", true, _ => true));
        Assert.True(memory.Exclude(window, "id", false, _ => true));
        Assert.False(memory.Exclude(new(20, 1), "id", false, _ => true));
        Assert.False(memory.Exclude(window, "id", false, _ => false));
    }

    private sealed record Node(string Kind, string Id, Node? Parent = null);

    [Fact]
    public void TerminalAncestorsAreCheckedThroughSixLevelsAndFailuresExclude()
    {
        var ancestor = new Node("Panel", "workbench.XTERM.view");
        var node = ancestor;
        for (var level = 0; level < 6; level++) node = new("Edit", "", node);
        Assert.True(TypingPrivacy.TerminalPath(node, n => (n.Kind, n.Id), n => n.Parent));
        Assert.False(TypingPrivacy.TerminalPath(new Node("Text", "", node), n => (n.Kind, n.Id), n => n.Parent));
        Assert.True(TypingPrivacy.TerminalPath(new Node("integratedTerminal", ""), n => (n.Kind, n.Id), n => n.Parent));
        Assert.True(TypingPrivacy.TerminalPath(node, n => (n.Kind, n.Id), _ => throw new InvalidOperationException()));
    }

    [Theory]
    [InlineData("wfica32")]
    [InlineData("moonlight")]
    [InlineData("sunloginclient")]
    [InlineData("todesk")]
    [InlineData("todesk_client")]
    [InlineData("termius")]
    [InlineData("mremoteng")]
    [InlineData("securecrt")]
    [InlineData("xshell")]
    [InlineData("royalts")]
    [InlineData("ultraviewer_desktop")]
    [InlineData("nxplayer.bin")]
    [InlineData("nomachine")]
    [InlineData("hyper")]
    [InlineData("warp")]
    [InlineData("ghostty")]
    [InlineData("conemu")]
    [InlineData("conemu64")]
    [InlineData("windowsterminalpreview")]
    [InlineData("keepass2")]
    [InlineData("strongbox")]
    [InlineData("passwordsafe")]
    [InlineData("pwsafe")]
    public void AddedRemoteDesktopTerminalAndPasswordManagerProcessesAreExcluded(string program)
        => Assert.False(TypingPrivacy.WindowAllowed(false, program, "Window", 0));

    [Fact]
    public void SaveFailureUsesResumeEvenWhenPersistedSettingIsOff()
    {
        var state = new TypingPauseState { Failed = true };
        Assert.True(state.Paused(false));
        Assert.False(state.Next(false));
        state.Failed = false;
        Assert.True(state.Next(false));
        Assert.False(state.Next(true));
    }

    [Fact]
    public void MaximizedCaptionedWindowDoesNotCountAsFullScreen()
    {
        var screen = new System.Windows.Rect(0, 0, 1920, 1080);
        Assert.False(AutomationTypingSource.CoversScreen(screen, screen, true, true));
        Assert.True(AutomationTypingSource.CoversScreen(screen, screen, true, false));
        Assert.False(AutomationTypingSource.CoversScreen(new(0, 0, 1900, 1080), screen, false, false));
    }

    [Fact]
    public void OnlyRecentActivityOrReceiverWorkUsesTheFastTimer()
    {
        Assert.Equal(TimeSpan.FromSeconds(1), TypingCadence.Interval(false, 0, false, false));
        Assert.Equal(TimeSpan.FromSeconds(1), TypingCadence.Interval(true, 8000, false, false));
        Assert.Equal(TimeSpan.FromMilliseconds(65), TypingCadence.Interval(true, 7999, false, false));
        Assert.Equal(TypingCadence.Busy, TypingCadence.Interval(false, 9000, true, false));
        Assert.Equal(TypingCadence.Busy, TypingCadence.Interval(false, 9000, false, true));
    }

    [Fact]
    public void FinalEndIsTakenOnceAndNormalEndClearsOnlyItsOwnRun()
    {
        var state = new TypingEndState();
        var shown = new TypingMessage(Guid.NewGuid(), 1, "typed");
        Assert.Equal(Guid.Empty, state.Take());
        state.Remember(shown);
        state.Remember(new(Guid.NewGuid(), uint.MaxValue, "", true));
        Assert.Equal(shown.Run, state.Take());
        Assert.Equal(Guid.Empty, state.Take());
        state.Remember(shown);
        state.Remember(shown with { Sequence = uint.MaxValue, Text = "", Ended = true });
        Assert.Equal(Guid.Empty, state.Take());
    }

    [Fact]
    public void ReceiverCoalescesBurstsWithoutSkippingTheNewestOrTheEnd()
    {
        var pending = new TypingPending();
        var peer = Guid.NewGuid();
        var run = Guid.NewGuid();
        Assert.True(pending.Offer(peer, new(run, 1, "a")));
        Assert.Equal("a", pending.Take(0)?.Message.Text);
        Assert.True(pending.Offer(peer, new(run, 2, "ab")));
        Assert.False(pending.Offer(peer, new(run, 3, "abc")));
        Assert.Null(pending.Take(64));
        Assert.Equal("abc", pending.Take(65)?.Message.Text);
        Assert.True(pending.Offer(peer, new(run, 4, "abcd")));
        Assert.False(pending.Offer(peer, new(run, uint.MaxValue, "", true)));
        Assert.False(pending.Offer(peer, new(run, 5, "old")));
        Assert.True(pending.Take(130)?.Message.Ended);
        Assert.False(pending.HasUpdate);
    }

    [Fact]
    public void ReceiverRemovesBidiControlsButKeepsJoinersAndLineBreaks()
    {
        var message = new TypingMessage(Guid.NewGuid(), 1,
            "a\u061c\u200e\u200f\u202a\u202b\u202c\u202d\u202e\u2066\u2067\u2068\u2069\u200d\u200c\u0085\u2028\u2029b");
        Assert.True(TypingMessage.TryRead(message.Encode(), out var clean));
        Assert.Equal("a\u200d\u200c\n\n\nb", clean.Text);
    }

    [Fact]
    public void ThreeTimeoutsBackOffOnlyTheAffectedProgram()
    {
        var backoff = new TypingBackoff();
        backoff.Timeout(1, 200);
        backoff.Timeout(1, 400);
        Assert.False(backoff.Blocked(1, 450));
        backoff.Timeout(1, 600);
        Assert.True(backoff.Blocked(1, 60599));
        Assert.False(backoff.Blocked(2, 60599));
        Assert.False(backoff.Blocked(1, 60600));
        backoff.Timeout(1, 60601);
        Assert.False(backoff.Blocked(1, 60602));
    }

    private sealed class SlowSource : ITypingSource
    {
        internal readonly TaskCompletionSource Release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal int Calls;
        public TypingTarget Target() => new(1, 1);
        public bool IsInteractive() => true;
        public TypingRead Read(TypingTarget target)
        {
            if (target.Process == 1)
            {
                Interlocked.Increment(ref Calls);
                Release.Task.GetAwaiter().GetResult();
            }
            return new(new("edit", "fake", 4, true));
        }
    }

    [Fact]
    public async Task SlowProviderStopsAtTheDeadlineAndAnotherProgramCanStillBeRead()
    {
        var source = new SlowSource();
        var probe = new TypingProbe(source);
        try
        {
            Assert.Equal(TimeSpan.FromMilliseconds(200), TypingProbe.Deadline);
            for (var i = 0; i < 3; i++)
                Assert.Null((await probe.ReadAsync(source.Target())).Snapshot);
            Assert.Null((await probe.ReadAsync(source.Target())).Snapshot);
            Assert.Equal(3, source.Calls);
            Assert.Equal("fake", (await probe.ReadAsync(new(2, 2))).Snapshot?.Text);
        }
        finally { source.Release.TrySetResult(); }
    }

    [Fact]
    public void BadMessagesAreDroppedAndControlCharactersAreStripped()
    {
        var encoded = new TypingMessage(Guid.NewGuid(), 7, "<b>\0\t\n\u3042\u001b</b>").Encode();
        Assert.True(TypingMessage.TryRead(encoded, out var message));
        Assert.Equal("<b>\n\u3042</b>", message.Text);
        Assert.False(TypingMessage.TryRead(encoded.AsSpan(0, 10), out _));
        Assert.False(TypingMessage.TryRead(new byte[TypingMessage.MaxBytes + 1], out _));
        Assert.False(TypingMessage.TryRead((message with { Text = new string('a', 301) }).Encode(), out _));
        Assert.False(TypingMessage.TryRead((message with { Ended = true }).Encode(), out _));
        Assert.False(TypingMessage.TryRead((message with { Run = Guid.Empty }).Encode(), out _));
        Assert.False(TypingMessage.TryRead((message with { Sequence = 0 }).Encode(), out _));
        encoded[^1] = 0xff;
        Assert.False(TypingMessage.TryRead(encoded, out _));
        encoded[0] = 42;
        Assert.False(TypingMessage.TryRead(encoded, out _));
    }

    [Fact]
    public void TextIsRemovedOnEndOrSixSecondsWithoutChange()
    {
        var inbox = new TypingInbox();
        var message = new TypingMessage(Guid.NewGuid(), 1, "private");
        Assert.True(inbox.Receive(message, 0));
        Assert.False(inbox.Receive(message with { Sequence = 2 }, 5000));
        Assert.False(inbox.Expire(5999));
        Assert.True(inbox.Expire(6000));
        Assert.Null(inbox.Text);
        Assert.True(inbox.Receive(message with { Sequence = 3 }, 6001));
        Assert.True(inbox.Receive(message with { Sequence = 4, Text = "", Ended = true }, 6002));
        Assert.False(inbox.Receive(message with { Sequence = 5 }, 6003));
        Assert.Null(inbox.Text);
        inbox.Clear();
        Assert.Null(inbox.Text);
    }

    [Fact]
    public void SwitchesUnknownTo210StayOutOfTheTrustFile()
    {
        var directory = Directory.CreateTempSubdirectory("owo-trust-");
        try
        {
            var path = Path.Combine(directory.FullName, "devices.json");
            var owner = new string('A', 64);
            var peer = new string('B', 64);
            LinkState.Save(path, owner, [new(peer, "one", LinkFeatures.All) { TypingConsent = true }]);
            using (var saved = System.Text.Json.JsonDocument.Parse(File.ReadAllBytes(path)))
                Assert.Equal(0x3f, saved.RootElement.GetProperty("Peers")[0].GetProperty("Allowed").GetInt32());
            Assert.Equal(LinkFeatures.All, LinkState.Load(path, owner)[peer].Allowed);
            File.Delete(Path.ChangeExtension(path, ".profile.json"));
            Assert.Equal(0x3f, LinkState.Load(path, owner)[peer].Allowed);
        }
        finally { directory.Delete(recursive: true); }
    }

    [Fact]
    public void ConsentAndPauseAreStoredByPeerAndRemovedWithTrust()
    {
        var directory = Directory.CreateTempSubdirectory("owo-typing-");
        try
        {
            var path = Path.Combine(directory.FullName, "devices.json");
            var owner = new string('A', 64);
            var first = new string('B', 64);
            var second = new string('C', 64);
            var bit = LinkFeatures.Bit(TypingMessage.Feature);
            Assert.NotEqual(0, bit);
            Assert.Equal(0x3f | LinkFeatures.Bit(ProfileSync.Feature), LinkFeatures.All); // Runtime capabilities stay out of the saved trust mask.
            LinkState.Save(path, owner, [new(first, "one", bit) { TypingConsent = true, TypingPaused = true }]);
            var row = LinkState.Load(path, owner)[first];
            Assert.True(row.TypingConsent);
            Assert.True(row.TypingPaused);
            Assert.False(LinkState.Load(path, owner).ContainsKey(second));
            LinkState.Save(path, owner, []);
            LinkState.Save(path, owner, [new(first, "one", 0)]);
            row = LinkState.Load(path, owner)[first];
            Assert.False(row.TypingConsent);
            Assert.False(row.TypingPaused);
        }
        finally { directory.Delete(recursive: true); }
    }
}
