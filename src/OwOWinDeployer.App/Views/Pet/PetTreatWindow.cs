using System.Windows;
using System.Windows.Media;
using OwOWinDeployer.App.Services.Infra;
using OwOWinDeployer.App.Services.Pets;

namespace OwOWinDeployer.App.Views.Pet;

/// <summary>Where treats can be given: the widget with the pet.</summary>
public interface ITreatTaker
{
    /// <summary>False while the pet is out, asleep for the night, paused or hidden.</summary>
    bool CanTake { get; }
    /// <summary>The user holds this near the pet; null when no longer.</summary>
    void Offer(Snack? snack);
    Serving Serve(Snack snack);
    /// <summary>Let go of it here, in screen pixels. Too far from the pet it goes back to the pantry.</summary>
    void ServeAt(Snack snack, Point pointer);
}

/// <summary>A treat on its way from the pantry to the pet, held by the pointer.</summary>
public sealed class PetTreatWindow : Window
{
    private const double Side = 44;

    public PetTreatWindow(Snack snack)
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = ShowActivated = false;
        ResizeMode = ResizeMode.NoResize;
        Topmost = true;
        IsHitTestVisible = false;
        (Width, Height) = (Side, Side);
        Content = new SnackPicture { Kind = snack };
        SourceInitialized += (_, _) => DesktopWindow.KeepInBackground(this, clickThrough: true);
    }

    public void Follow(Point pointer) => DesktopWindow.MoveMiddleTo(this, pointer + new Vector(6, 10));
}
