using Android;
using Android.App;
using Android.Content.PM;
using Android.OS;
using Android.Views;
using Avalonia;
using Avalonia.Android;

namespace Q.Sock.Android;

[Activity(
    Label = "Q.Sock",
    MainLauncher = true,
    Exported = true,
    Theme = "@style/Theme.AppCompat.DayNight.NoActionBar",
    WindowSoftInputMode = SoftInput.AdjustResize,
    ConfigurationChanges = ConfigChanges.Orientation
        | ConfigChanges.ScreenSize
        | ConfigChanges.UiMode
)]
public sealed class MainActivity : AvaloniaMainActivity
{
    private const int NotificationsPermissionRequest = 71;
    private TaskCompletionSource<bool>? notificationsPermission;
    internal static MainActivity? Active { get; private set; }

    protected override void OnCreate(Bundle? savedInstanceState)
    {
        Active = this;
        base.OnCreate(savedInstanceState);
        ApplyOrientation(new AndroidDisplaySettings().AllowRotation);
    }

    internal void ApplyOrientation(bool allowRotation) =>
        RequestedOrientation = allowRotation
            ? ScreenOrientation.FullUser
            : ScreenOrientation.Portrait;

    internal Task<bool> EnableMessages()
    {
        if (OperatingSystem.IsAndroidVersionAtLeast(33) &&
            CheckSelfPermission(Manifest.Permission.PostNotifications) != Permission.Granted)
        {
            if (notificationsPermission is not null)
                return notificationsPermission.Task;
            notificationsPermission = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            var result = notificationsPermission.Task;
            RequestPermissions([Manifest.Permission.PostNotifications], NotificationsPermissionRequest);
            return result;
        }
        return Task.FromResult(GetSystemService(NotificationService) is NotificationManager manager &&
            manager.AreNotificationsEnabled());
    }

    public override void OnRequestPermissionsResult(int requestCode, string[] permissions, Permission[] results)
    {
        base.OnRequestPermissionsResult(requestCode, permissions, results);
        if (requestCode != NotificationsPermissionRequest)
            return;
        notificationsPermission?.TrySetResult(results.Length > 0 && results[0] == Permission.Granted);
        notificationsPermission = null;
    }

    protected override void OnDestroy()
    {
        notificationsPermission?.TrySetResult(false);
        if (Active == this)
            Active = null;
        base.OnDestroy();
    }
}
