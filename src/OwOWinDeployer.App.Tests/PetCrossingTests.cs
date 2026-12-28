using System.Text.Json.Nodes;
using System.Windows;
using OwOWinDeployer.App.Services.Pets;
using OwOWinDeployer.App.Views.Pet;
using Xunit;

namespace OwOWinDeployer.App.Tests;

public sealed class PetCrossingTests
{
    [Theory]
    [InlineData("owl", "Fly")]
    [InlineData("budgie", "Fly")]
    [InlineData("budgie-blue", "Fly")]
    [InlineData("hamster", "Dig")]
    [InlineData("cat", "Climb")]
    public void BuiltInsDeclareTheirCrossing(string id, string expected)
    {
        Assert.Equal(expected, PetLibrary.FindBuiltIn(id)!.Crosses.ToString());
    }

    [Theory]
    [InlineData("owl", null, "Fly")]
    [InlineData("cat", null, "Run")]
    [InlineData("owl", "\"unknown\"", "Fly")]
    [InlineData("cat", "7", "Run")]
    [InlineData("cat", "[]", "Run")]
    [InlineData("owl", "\"run\"", "Run")]
    [InlineData("cat", "\"fly\"", "Fly")]
    public void CommunityCrossingValuesFallBackToFlies(string id, string? json, string expected)
    {
        var design = JsonNode.Parse(PetLibrary.FindBuiltIn(id)!.Source)!.AsObject();
        if (json == null) design.Remove("crosses");
        else design["crosses"] = JsonNode.Parse(json);
        Assert.Equal(expected, PetDesign.Parse(design.ToJsonString()).Crosses.ToString());
    }

    [Theory]
    [InlineData(0.5)]
    [InlineData(1.25)]
    [InlineData(3)]
    public void ScenesStayFiniteAndMeetTheDeskOnEveryEdge(double pixels)
    {
        var monitor = new Rect(-1920, -180, 1920, 1080);
        var work = new Rect(-1880, -180, 1880, 1080);
        var home = new Point(-310, 700);
        foreach (var side in Enum.GetValues<PetSide>())
        foreach (var how in Enum.GetValues<PetCrosses>())
        {
            var depart = new PetCrossingScene(how, PetCrossing.Depart, side, work, monitor, home, pixels);
            var arrive = new PetCrossingScene(how, PetCrossing.Arrive, new PetMove(PetMoveReason.Asked, side).Entry, work, monitor, home, pixels);
            Assert.Equal(home, depart.At(0).Feet);
            Assert.Equal(home, arrive.At(arrive.Seconds).Feet);
            foreach (var scene in new[] { depart, arrive })
            {
                Assert.InRange(scene.Seconds, 1.6, 3.5);
                for (var i = 0; i <= 20; i++)
                {
                    var frame = scene.At(scene.Seconds * i / 20);
                    Assert.True(double.IsFinite(frame.Feet.X) && double.IsFinite(frame.Feet.Y));
                }
            }
        }
    }

    [Fact]
    public void BirdAndGroundCrossingsHaveDifferentPoses()
    {
        var area = new Rect(0, 0, 1600, 900);
        var home = new Point(1200, 780);
        var owl = new PetCrossingScene(PetCrosses.Fly, PetCrossing.Arrive, PetSide.Left, area, area, home, 1);
        var budgie = new PetCrossingScene(PetCrosses.Fly, PetCrossing.Arrive, PetSide.Left, area, area, home, 1, flutter: true);
        Assert.True(owl.At(1).Wings);
        Assert.True(budgie.At(1).Beat > owl.At(1).Beat * 2);
        var hamster = new PetCrossingScene(PetCrosses.Dig, PetCrossing.Depart, PetSide.Left, area, area, home, 1);
        Assert.True(hamster.At(2).Mound > 0);
        Assert.True(hamster.At(2).Crumbs > 0);
        var cat = new PetCrossingScene(PetCrosses.Climb, PetCrossing.Arrive, PetSide.Left, area, area, home, 1);
        Assert.NotNull(cat.At(0.4).Pose.LeftWing);
        Assert.False(cat.At(0.4).Wings);
    }

    [Fact]
    public void TunnelUsesTheTaskbarEdgeOrTheBottomOfTheScreen()
    {
        var monitor = new Rect(0, 0, 1200, 800);
        var home = new Point(900, 600);
        Point Tunnel(Rect work) => new PetCrossingScene(PetCrosses.Dig, PetCrossing.Arrive, PetSide.Left, work, monitor, home, 1).Tunnel;
        Assert.Equal(62, Tunnel(new(40, 0, 1160, 800)).X);
        Assert.Equal(1138, Tunnel(new(0, 0, 1160, 800)).X);
        Assert.Equal(125, Tunnel(new(0, 40, 1200, 760)).Y);
        Assert.Equal(760, Tunnel(new(0, 0, 1200, 760)).Y);
        Assert.Equal(800, Tunnel(monitor).Y);
    }

    [Fact]
    public void ADownwardCrossingContinuesFromTheTopOfTheOtherScreen()
    {
        var area = new Rect(-2000, -700, 1600, 900);
        var home = new Point(-900, 0);
        var source = new PetCrossingScene(PetCrosses.Fly, PetCrossing.Depart, PetSide.Down, area, area, home, 1);
        var entry = new PetMove(PetMoveReason.Typed, PetSide.Down).Entry;
        var target = new PetCrossingScene(PetCrosses.Fly, PetCrossing.Arrive, entry, area, area, home, 1);
        Assert.True(source.At(source.Seconds).Feet.Y > area.Bottom);
        Assert.True(target.At(0).Feet.Y < area.Top);
        var tunnel = new PetCrossingScene(PetCrosses.Dig, PetCrossing.Arrive, entry, area, area, home, 1);
        Assert.InRange(tunnel.At(0).Earth!.Value.Y, area.Top, area.Top + 25);
        Assert.Equal(area.Bottom, tunnel.At(tunnel.Seconds * 0.33).Earth!.Value.Y);
    }
}
