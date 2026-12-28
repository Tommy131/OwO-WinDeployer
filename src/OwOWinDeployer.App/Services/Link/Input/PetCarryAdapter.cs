using System.Windows;

namespace OwOWinDeployer.App.Services.Link.Input;

internal sealed class PetCarryAdapter : IPetCarry
{
    private readonly Action<Action> _ui;
    private readonly Action _cancel;
    private readonly InputCarry _input;
    private volatile bool _lifted, _allowed;
    private int _checking;
    public Func<bool>? IsCarryingPet { get; set; }
    internal Action? Refused { get; set; }
    internal bool Returning => _input.Returning;
    public event Action<PetSide, double>? CarriedOut;
    public event Action<Point>? CarriedIn;
    public event Action<Point>? CarryMoved;
    public event Action<Point>? CarryDropped;
    public event Action? CarryCancelled;

    public PetCarryAdapter(InputCarry input, Action<Action> ui, Action cancel)
    {
        (_ui, _cancel) = (ui, cancel);
        _input = input;
        input.IsCarryingPet = CanCross;
        input.CarriedOut += (edge, fraction) => CarriedOut?.Invoke(Side(edge), fraction);
        input.CarriedIn += at => CarriedIn?.Invoke(at);
        input.CarryMoved += at => CarryMoved?.Invoke(at);
        input.CarryDropped += at => CarryDropped?.Invoke(at);
        input.CarryCancelled += () => CarryCancelled?.Invoke();
    }

    // Called by the widget on its dispatcher, including capture loss.
    internal void SetLifted(bool lifted)
    {
        _allowed = lifted && IsCarryingPet?.Invoke() == true;
        _lifted = lifted;
    }

    internal void Refuse()
    {
        _allowed = false;
        _cancel();
    }

    private bool CanCross()
    {
        if (!_lifted || _allowed) return _lifted && _allowed;
        if (Interlocked.Exchange(ref _checking, 1) == 0) _ui(() =>
        {
            Interlocked.Exchange(ref _checking, 0);
            if (!_lifted) return;
            _allowed = IsCarryingPet?.Invoke() == true;
            if (!_allowed) Refused?.Invoke();
        });
        return false;
    }

    internal static PetSide Side(InputEdge? edge) => edge switch
    {
        InputEdge.Left => PetSide.Left, InputEdge.Top => PetSide.Up, InputEdge.Bottom => PetSide.Down, _ => PetSide.Right,
    };
}
