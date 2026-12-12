using System.Windows;
using DeskPartner.Services;

namespace DeskPartner.Views;

public static class ConnectFlow
{
    public static void Start(string host, int port, string? fingerprint, string? deviceId,
        string displayName, bool wantsControl, Window? owner)
    {
        var rec = deviceId != null
            ? AppState.I.Data.Devices.FirstOrDefault(d => d.Id == deviceId)
            : AppState.I.Data.Devices.FirstOrDefault(d => d.Address == host && d.Port == port);
        string savedPwd = rec != null && !string.IsNullOrEmpty(rec.PasswordBlob)
            ? SecretBox.Unprotect(rec.PasswordBlob) : "";

        var dialog = new PasswordDialog(displayName, savedPwd);
        if (owner != null) dialog.Owner = owner;
        if (dialog.ShowDialog() != true) return;

        if (deviceId != null)
        {
            var record = AppState.I.GetOrAdd(deviceId, displayName);
            record.Address = host;
            record.Port = port;
            record.LastConnected = DateTime.Now;
            record.EverConnected = true;
            record.HasPassword = dialog.Remember;
            record.PasswordBlob = dialog.Remember ? SecretBox.Protect(dialog.Password) : "";
            AppState.I.TouchRecent(deviceId);
        }

        var session = new SessionWindow(host, port, dialog.Password, wantsControl, fingerprint, deviceId, displayName);
        MainWindow.SessionWindows.Add(session);
        session.Closed += (_, _) => MainWindow.SessionWindows.Remove(session);
        session.Show();
    }
}
