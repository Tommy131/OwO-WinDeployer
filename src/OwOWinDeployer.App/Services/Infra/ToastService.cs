using System.IO;
using System.Security;
using Windows.Data.Xml.Dom;
using Windows.UI.Notifications;

namespace OwOWinDeployer.App.Services.Infra;

/// <summary>Sends a modern Windows toast through the app's registered <see cref="AppUserModel.Aumid"/>, so the
/// notification is correctly attributed to "OwO! Win Deployer" with the app icon — unlike the legacy
/// <c>NotifyIcon</c> balloon, which the shell labels with an auto-generated AUMID and no app icon.</summary>
public static class ToastService
{
    /// <summary>Show a toast. Returns false if toasts are unavailable (old OS / policy) so the caller can fall
    /// back to a legacy balloon. Best-effort — never throws.</summary>
    /// <param name="picture">Instead of the icon of the app: a file.</param>
    /// <param name="clicked">Called on some thread, as long as the app runs.</param>
    public static bool TryShow(string title, string body, string? picture = null, Action? clicked = null, string? action = null, string? tag = null)
    {
        try
        {
            var logo = picture ?? AppUserModel.IconPath;
            var logoElement = logo != null && File.Exists(logo)
                ? $"<image placement=\"appLogoOverride\" src=\"{SecurityElement.Escape(logo)}\"/>"
                : "";

            var actions = action == null ? "" :
                $"<actions><action content=\"{SecurityElement.Escape(action)}\" arguments=\"open\" activationType=\"foreground\"/></actions>";
            var xml = new XmlDocument();
            xml.LoadXml($"""
                <toast>
                  <visual>
                    <binding template="ToastGeneric">
                      {logoElement}
                      <text>{SecurityElement.Escape(title)}</text>
                      <text>{SecurityElement.Escape(body)}</text>
                    </binding>
                  </visual>
                  {actions}
                </toast>
                """);

            var toast = new ToastNotification(xml);
            if (tag != null) toast.Tag = tag;
            if (clicked != null) toast.Activated += (_, _) => clicked();
            ToastNotificationManager.CreateToastNotifier(AppUserModel.Aumid).Show(toast);
            return true;
        }
        catch { return false; }
    }

    internal static void Dismiss(string tag)
    {
        try { ToastNotificationManager.History.Remove(tag, "", AppUserModel.Aumid); }
        catch { /* The shell may disable notifications. */ }
    }
}
