using System.Security.Cryptography;

namespace MichaelClip.Sync;

// MARK: - Device identity, mirrors com.crosspaste.utils.DesktopDeviceUtils
// The app instance id is an upper-cased UUID, persisted per user so a reinstall
// on the same machine keeps the identity peers already trust.

public static class DeviceIdentity
{
    private const string InstanceKey = "mc.appInstanceId";
    private const string DeviceKey = "mc.deviceId";

    public static string AppInstanceId => SettingsStore.GetOrCreate(InstanceKey, () =>
    {
        var id = Guid.NewGuid().ToString("N").ToUpperInvariant();
        // Mirrors DesktopDeviceUtils.createAppInstanceId(): 8-4-4-4-12 upper-cased.
        return Guid.Parse(id).ToString("D").ToUpperInvariant();
    });

    public static string DeviceId => SettingsStore.GetOrCreate(DeviceKey, () => Guid.NewGuid().ToString("D"));

    public static string DeviceName =>
        Environment.MachineName.Length > 0 ? Environment.MachineName : "Windows PC";
}
