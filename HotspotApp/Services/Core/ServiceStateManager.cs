using HotspotApp.Constants;
using HotspotApp.Helpers;
using HotspotApp.Services.Infrastructure;
using Microsoft.Extensions.Logging;
using Microsoft.Win32;

namespace HotspotApp.Services.Core;

public sealed class ServiceStateManager(
    ServiceManager serviceManager,
    ILogger<ServiceStateManager> logger
)
{
    private const string RunKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Run";
    internal const string HotspotStartupArgument = "--start-hotspot";

    public bool StartsHotspotAtLogon
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue(AppConstants.AppName) is string command
                && command.EndsWith(" " + HotspotStartupArgument, StringComparison.Ordinal);
        }
    }

    public void SetHotspotStartup(bool enabled)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        if (enabled)
            key.SetValue(AppConstants.AppName,
                $"\"{ProcessExecutablePathProvider.GetExecutablePath()}\" {HotspotStartupArgument}");
        else if (StartsHotspotAtLogon)
            key.DeleteValue(AppConstants.AppName, false);
    }

    public async Task ApplyAsync(bool wantsEnabled)
    {
        var exePath = ProcessExecutablePathProvider.GetExecutablePath();

        if (wantsEnabled)
        {
            var forceReinstall = false;

            var currentImagePath = await serviceManager.GetServiceImagePathAsync(
                AppConstants.AppName
            );
            var expectedImagePath = $"\"{exePath}\" --service";

            if (
                currentImagePath == null
                || !string.Equals(
                    currentImagePath,
                    expectedImagePath,
                    StringComparison.OrdinalIgnoreCase
                )
            )
            {
                forceReinstall = true;
            }

            await serviceManager.ApplyServiceStateAsync(
                AppConstants.AppName,
                true,
                () => exePath,
                forceReinstall
            );

            if (!StartsHotspotAtLogon) SetAutostart(true, exePath);
        }
        else
        {
            await serviceManager.ApplyServiceStateAsync(AppConstants.AppName, false, () => exePath);

            if (!StartsHotspotAtLogon) RemoveAutostart();
            await ElevatedMaintenance.ExecuteAsync("restore-service");
        }
    }

    public void SetAutostart(bool enable, string exePath)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey, true);
            if (enable)
            {
                if (!string.IsNullOrEmpty(exePath))
                {
                    key?.SetValue(AppConstants.AppName, $"\"{exePath}\" --tray");
                }
            }
            else
            {
                key?.DeleteValue(AppConstants.AppName, false);
            }
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "AutostartUpdateFailed");
        }
    }

    public void RemoveAutostart()
    {
        SetAutostart(false, string.Empty);
    }

    public void RemoveAdapter()
    {
        try
        {
            var handle = Wintun.OpenAdapter(AppConstants.VirtualAdapterName);
            if (handle != IntPtr.Zero)
            {
                Wintun.CloseAdapter(handle);
            }
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "RemoveAdapterFailed");
        }
    }
}
