using Android;
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Q.Sock.UI;

namespace Q.Sock.Android;

internal sealed class AndroidMessageNotifications : IMessageNotifications
{
    private const string ChannelId = "messages";
    private int notificationId;
    public bool IsActive => MainActivity.Active?.HasWindowFocus == true;

    public Task<bool> Enable() => MainActivity.Active?.EnableMessages() ?? Task.FromResult(false);

    public void Show(string title, string body, Guid chatId)
    {
        var context = global::Android.App.Application.Context;
        if (OperatingSystem.IsAndroidVersionAtLeast(33) &&
            context.CheckSelfPermission(Manifest.Permission.PostNotifications) != Permission.Granted)
            return;
        if (context.GetSystemService(Context.NotificationService) is not NotificationManager manager ||
            !manager.AreNotificationsEnabled())
            return;

        Notification.Builder builder;
        if (OperatingSystem.IsAndroidVersionAtLeast(26))
        {
            using var channel = new NotificationChannel(ChannelId, "Сообщения", NotificationImportance.Default);
            manager.CreateNotificationChannel(channel);
            builder = new Notification.Builder(context, ChannelId);
        }
        else
            builder = new Notification.Builder(context);
        var intent = new Intent(context, typeof(MainActivity));
        intent.AddFlags(ActivityFlags.ClearTop | ActivityFlags.SingleTop);
        var number = Interlocked.Increment(ref notificationId);
        using var open = PendingIntent.GetActivity(context, number, intent,
            PendingIntentFlags.UpdateCurrent | PendingIntentFlags.Immutable);
        using var notification = builder
            .SetSmallIcon(global::Android.Resource.Drawable.IcDialogEmail)!
            .SetContentTitle(title)!
            .SetContentText(body)!
            .SetContentIntent(open)!
            .SetAutoCancel(true)!
            .Build();
        manager.Notify(number, notification);
    }
}
