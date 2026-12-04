using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Q.Sock.UI;

namespace Q.Sock.Android;

[Service(Exported = false, ForegroundServiceType =
    ForegroundService.TypeMediaPlayback | ForegroundService.TypeMicrophone | ForegroundService.TypeCamera)]
public sealed class CallForegroundService : Service
{
    private const string Channel = "active_call";
    private static CallForegroundService? current;
    private static bool microphone;
    private static bool camera;
    private PowerManager.WakeLock? wakeLock;

    internal static void Start(Context context)
    {
        using var request = new Intent(context, typeof(CallForegroundService));
        if (OperatingSystem.IsAndroidVersionAtLeast(26)) context.StartForegroundService(request);
        else context.StartService(request);
    }

    internal static void UpdateCapture(bool mic, bool video)
    {
        microphone = mic;
        camera = video;
        current?.UpdateNotification();
    }

    internal static void Stop()
    {
        microphone = camera = false;
        var context = Application.Context;
        using var request = new Intent(context, typeof(CallForegroundService));
        context.StopService(request);
    }

    public override IBinder? OnBind(Intent? intent) => null;

    public override StartCommandResult OnStartCommand(Intent? intent, StartCommandFlags flags, int startId)
    {
        current = this;
        UpdateNotification();
        if (wakeLock is null && GetSystemService(PowerService) is PowerManager power)
        {
            wakeLock = power.NewWakeLock(WakeLockFlags.Partial, "Q.Sock:call");
            wakeLock?.Acquire();
        }
        return StartCommandResult.NotSticky;
    }

    private void UpdateNotification()
    {
        Notification.Builder builder;
        if (OperatingSystem.IsAndroidVersionAtLeast(26))
        {
            using var channel = new NotificationChannel(Channel, "Активный звонок", NotificationImportance.Low);
            (GetSystemService(NotificationService) as NotificationManager)?.CreateNotificationChannel(channel);
            builder = new Notification.Builder(this, Channel);
        }
        else builder = new Notification.Builder(this);
        using var open = new Intent(this, typeof(MainActivity)).AddFlags(ActivityFlags.SingleTop);
        var action = PendingIntent.GetActivity(this, 75, open, PendingIntentFlags.Immutable);
        using var notification = builder.SetContentTitle("Звонок Q.Sock").SetContentText("Нажмите, чтобы открыть приложение")
            .SetSmallIcon(global::Android.Resource.Drawable.IcMenuCall).SetContentIntent(action).SetOngoing(true).Build();
        try
        {
            if (OperatingSystem.IsAndroidVersionAtLeast(29))
            {
                var types = ForegroundService.TypeMediaPlayback;
                if (OperatingSystem.IsAndroidVersionAtLeast(30))
                {
                    if (microphone) types |= ForegroundService.TypeMicrophone;
                    if (camera) types |= ForegroundService.TypeCamera;
                }
                StartForeground(9, notification, types);
            }
            else StartForeground(9, notification);
        }
        catch (Java.Lang.SecurityException error)
        {
            ClientDiagnostics.Record("Android call foreground permissions", error);
            if (OperatingSystem.IsAndroidVersionAtLeast(29))
                StartForeground(9, notification, ForegroundService.TypeMediaPlayback);
        }
    }

    public override void OnDestroy()
    {
        if (ReferenceEquals(current, this)) current = null;
        if (wakeLock?.IsHeld == true) wakeLock.Release();
        wakeLock?.Dispose();
        base.OnDestroy();
    }
}
