using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;

namespace Q.Sock.Android;

[Service(Exported = false, ForegroundServiceType = ForegroundService.TypeMediaProjection)]
public sealed class ProjectionCaptureService : Service
{
    private const string Channel = "screen_share";
    private static Guid? active;
    private Guid? session;
    internal static event Action<Guid, Intent>? Ready;
    internal static event Action<Guid>? Stopped;

    internal static void Start(Context context, Intent permission, Guid id)
    {
        using var request = new Intent(context, typeof(ProjectionCaptureService));
        request.PutExtra("session", id.ToString());
        request.PutExtra("permission", permission);
        active = id;
        try
        {
            if (OperatingSystem.IsAndroidVersionAtLeast(26))
                context.StartForegroundService(request);
            else
                context.StartService(request);
        }
        catch
        {
            active = null;
            throw;
        }
    }

    internal static void Stop(Guid id)
    {
        if (active != id) return;
        active = null;
        var context = Application.Context;
        using var request = new Intent(context, typeof(ProjectionCaptureService));
        context.StopService(request);
    }

    public override IBinder? OnBind(Intent? intent) => null;

    public override StartCommandResult OnStartCommand(Intent? intent, StartCommandFlags flags, int startId)
    {
        if (OperatingSystem.IsAndroidVersionAtLeast(29))
            StartForeground(8, CreateNotification(), ForegroundService.TypeMediaProjection);
        else
            StartForeground(8, CreateNotification());
        if (!Guid.TryParse(intent?.GetStringExtra("session"), out var id) || active != id
            || ReadPermission(intent) is not { } permission)
        {
            StopSelf(startId);
            return StartCommandResult.NotSticky;
        }
        session = id;
        Ready?.Invoke(id, permission);
        return StartCommandResult.NotSticky;
    }

    private static Intent? ReadPermission(Intent? intent) =>
        OperatingSystem.IsAndroidVersionAtLeast(33)
            ? intent?.GetParcelableExtra("permission", Java.Lang.Class.FromType(typeof(Intent))) as Intent
            : intent?.GetParcelableExtra("permission") as Intent;

    private Notification CreateNotification()
    {
        Notification.Builder builder;
        if (OperatingSystem.IsAndroidVersionAtLeast(26))
        {
            var manager = (NotificationManager)GetSystemService(NotificationService)!;
            using var channel = new NotificationChannel(Channel, "Демонстрация экрана", NotificationImportance.Low);
            manager.CreateNotificationChannel(channel);
            builder = new Notification.Builder(this, Channel);
        }
        else
            builder = new Notification.Builder(this);
        return builder.SetSmallIcon(global::Android.Resource.Drawable.IcMenuCamera)!
            .SetContentTitle("Q.Sock показывает экран")!
            .SetOngoing(true)!
            .Build();
    }

    public override void OnDestroy()
    {
        if (session is { } id)
        {
            if (active == id) active = null;
            Stopped?.Invoke(id);
        }
        base.OnDestroy();
    }
}
