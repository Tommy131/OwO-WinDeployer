using System.Windows;
using System.Windows.Controls;

namespace OwOWinDeployer.App.Views.Tools;

/// <summary>Chooses whose page is shown. Checked while its pet is the picked one, however that was picked.</summary>
public sealed class PetTab : RadioButton
{
    private static PropertyMetadata Compares() => new(null, (d, _) => ((PetTab)d).Compare());
    public static readonly DependencyProperty PetProperty = DependencyProperty.Register(nameof(Pet), typeof(PetCard), typeof(PetTab), Compares());
    public static readonly DependencyProperty PickedProperty = DependencyProperty.Register(nameof(Picked), typeof(PetCard), typeof(PetTab), Compares());

    public PetCard? Pet { get => (PetCard?)GetValue(PetProperty); set => SetValue(PetProperty, value); }
    public PetCard? Picked { get => (PetCard?)GetValue(PickedProperty); set => SetValue(PickedProperty, value); }

    private void Compare() => SetCurrentValue(IsCheckedProperty, Pet != null && Pet.Design == Picked?.Design);
}
