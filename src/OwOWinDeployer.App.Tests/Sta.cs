using System.Runtime.ExceptionServices;

namespace OwOWinDeployer.App.Tests;

/// <summary>WPF elements have to be made on an STA thread.</summary>
internal static class Sta
{
    public static void Run(Action test)
    {
        ExceptionDispatchInfo? failed = null;
        var thread = new Thread(() =>
        {
            try { test(); }
            catch (Exception ex) { failed = ExceptionDispatchInfo.Capture(ex); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        failed?.Throw();
    }
}
