using System.Windows;
using DeskPartner.Services;

namespace DeskPartner.Views;

public static class ConnectFlow
{
    public static void Start(string host, int port, string? fingerprint, string? deviceId,
        string displayName, bool wantsControl, Window? owner, string? relayId = null)
    {
        var rec = deviceId != null
            ? AppState.I.Data.Devices.FirstOrDefault(d => d.Id == deviceId)
            : AppState.I.Data.Devices.FirstOrDefault(d => d.Address == host && d.Port == port);
        string savedPwd = rec != null && !string.IsNullOrEmpty(rec.PasswordBlob)
            ? SecretBox.Unprotect(rec.PasswordBlob) : "";

        var dialog = new PasswordDialog(displayName, savedPwd);
        if (owner != null) dialog.Owner = owner;
        if (dialog.ShowDialog() != true) return;

        // Relay connections have no discovery thumbprint; reuse the pin from a
        // previous successful session so a fake host cannot impersonate later.
        var pin = fingerprint;
        if (string.IsNullOrEmpty(pin) && rec != null && !string.IsNullOrEmpty(rec.Thumbprint))
            pin = rec.Thumbprint;

        if (deviceId != null)
        {
            var record = AppState.I.GetOrAdd(deviceId, displayName);
            if (!string.IsNullOrEmpty(host))
            {
                record.Address = host;
                record.Port = port;
            }
            record.LastConnected = DateTime.Now;
            record.EverConnected = true;
            record.HasPassword = dialog.Remember;
            record.PasswordBlob = dialog.Remember ? SecretBox.Protect(dialog.Password) : "";
            AppState.I.TouchRecent(deviceId);
        }

        var session = new SessionWindow(host, port, dialog.Password, wantsControl, pin, deviceId, displayName, relayId);
        MainWindow.SessionWindows.Add(session);
        session.Closed += (_, _) => MainWindow.SessionWindows.Remove(session);
        session.Show();
    }
}
