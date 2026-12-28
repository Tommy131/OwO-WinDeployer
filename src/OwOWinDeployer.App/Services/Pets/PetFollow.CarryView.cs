using System.Windows;
using OwOWinDeployer.App.Services.Link.Input;

namespace OwOWinDeployer.App.Services.Pets;

public sealed partial class PetFollow
{
    private static void BindCarry(PetFollow follow, AppSettings settings, IPetCarry carry, Func<KeyWidgetWindow?> widget)
    {
        follow.IsLifted = () => widget()?.IsCarryingPet == true;
        follow.CarryLeft = () => widget()?.FollowCarryLeft();
        follow.CarryReturned = () => widget()?.FollowCarryReturned();
        follow.CarryRefused = reason => widget()?.FollowCarryRefused(reason);
        follow.AttachCarry(carry, carry is PetCarryAdapter input ? () => input.Returning : null);
        if (carry is PetCarryAdapter adapter)
        {
            adapter.IsCarryingPet = () => follow.IsLifted() && !follow.IsAway && follow.MoveProblem == null;
            adapter.Refused = () => follow.CarryRefused?.Invoke(follow.MoveProblem ?? "pets.follow.moveBusy");
            follow.CarryRefused = reason => { adapter.Refuse(); widget()?.FollowCarryRefused(reason); };
            KeyWidgetWindow.CarryLiftChanged += adapter.SetLifted;
            Application.Current.Exit += (_, _) => KeyWidgetWindow.CarryLiftChanged -= adapter.SetLifted;
            adapter.SetLifted(follow.IsLifted());
        }
        PetTripWindow? picture = null;
        DesktopMonitor? screen = null;
        PetDesign? shown = null;
        Dangle? swing = null, landingSwing = null;
        var lines = new PetLines(new Random());
        follow.OnScreen = at => screen?.Bounds.Contains(at) == true || DesktopWindow.Monitors().Any(m => m.Bounds.Contains(at));
        follow.CarryPicture = (at, design) =>
        {
            if (at is not { } pointer)
            {
                picture?.Close();
                picture = null;
                shown = null;
                (landingSwing, swing) = (swing, null);
                return;
            }
            if (!SystemParameters.ClientAreaAnimation) return;
            var monitor = screen?.Bounds.Contains(pointer) == true ? screen
                : DesktopWindow.Monitors().FirstOrDefault(m => m.Bounds.Contains(pointer));
            if (monitor == null) return;
            design ??= shown ?? PetLibrary.Get(settings.KeyWidgetPet);
            if (picture != null && screen == monitor && ReferenceEquals(design, shown))
            {
                picture.CarriedPointer = pointer;
                return;
            }
            picture?.Close();
            screen = monitor;
            shown = design;
            var size = Math.Clamp(settings.KeyWidgetScale, 0.5, 2);
            var feet = pointer + new Vector(0, (PetFigure.FeetY - PetFigure.GripY + PetActs.LiftHeight) * size * monitor.Scale);
            lines.Design = design;
            lines.Names = () => (follow._care.Household.UserName, follow._care.DisplayName(design));
            picture = new(design, Trip.Walk, size, monitor.Scale, () => feet, monitor.Work, lines, clickThrough: true)
            {
                CarriedPointer = pointer,
                CarrySwing = swing ?? new(),
                CarryPop = swing == null,
                Narrate = settings.KeyWidgetTripNarration,
            };
            swing = picture.CarrySwing;
            picture.Show();
        };
        follow.CarryLanded = at =>
        {
            if (widget() is { CanReceivePet: true } window) window.FollowCarryLanded(at, landingSwing);
            else
            {
                // Remember the drop even when the desktop widget is turned off.
                settings.KeyWidgetPendingDrop = new((int)Math.Round(at.X), (int)Math.Round(at.Y));
                SettingsStore.Save(settings);
            }
            landingSwing = null;
        };
    }
}
