using Android;
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.Media;
using Q.Sock.UI;

namespace Q.Sock.Android;

internal sealed partial class AndroidMessageNotifications : IMessageNotifications
{
    internal const string ChatExtra = "org.qsock.notification.chat";
    internal const string SessionExtra = "org.qsock.notification.session";

    internal const string CallExtra = "org.qsock.notification.call";
    private const string Messages = "messages";
    private const string MessageSoundChannel = "messages-sound-v1";
    private const string Calls = "calls";
    private static int notificationId = (int)(Environment.TickCount64 & int.MaxValue);
    private static readonly object RecentGate = new();
    private static readonly Queue<string> Recent = new();
    public bool IsActive => MainActivity.Active?.HasWindowFocus == true;

    public Task<bool> Enable() => MainActivity.Active?.EnableMessages() ?? Task.FromResult(false);

    public void Show(string title, string body, Guid chatId, Guid sessionId, Guid? callId = null)
        => Display(title, body, chatId, sessionId, callId, callId.HasValue ? "ring" : null, callId);

    public void ShowMessage(string title, string body, Guid chatId, Guid sessionId, Guid messageId) =>
        Display(title, body, chatId, sessionId, null, "message", messageId);

    public void ShowMissedCall(string title, string body, Guid chatId, Guid sessionId, Guid callId)
    {
        DismissCall(callId);
        Display(title, body, chatId, sessionId, null, "missed", callId);
    }

    private static void Display(string title, string body, Guid chatId, Guid sessionId, Guid? callId, string? kind, Guid? alertId)
    {
        var context = global::Android.App.Application.Context;
        if (OperatingSystem.IsAndroidVersionAtLeast(33) &&
            context.CheckSelfPermission(Manifest.Permission.PostNotifications) != Permission.Granted)
            return;
        if (context.GetSystemService(Context.NotificationService) is not NotificationManager manager ||
            !manager.AreNotificationsEnabled())
            return;

        var tag = alertId is Guid id ? $"{kind}:{id:D}" : null;
        if (tag is not null)
        {
            var key = kind == "ring" ? tag : $"{sessionId:D}:{tag}";
            lock (RecentGate)
            {
                if (Recent.Contains(key))
                    return;
                Recent.Enqueue(key);
                if (Recent.Count > 256)
                    Recent.Dequeue();
            }
            if (kind != "ring")
                tag = key;
        }

        using var sound = kind == "message"
            ? global::Android.Net.Uri.Parse($"android.resource://{context.PackageName}/raw/qsock_message")
            : null;
        Notification.Builder builder;
        if (OperatingSystem.IsAndroidVersionAtLeast(26))
        {
            var channelId = kind is "ring" or "missed" ? Calls : Messages;
            if (sound is not null && UseCustomMessageChannel(manager))
                channelId = MessageSoundChannel;
            if (manager.GetNotificationChannel(channelId) is not { } existing)
            {
                using var channel = new NotificationChannel(channelId, channelId == Calls ? "Звонки" : "Сообщения",
                    channelId == Calls ? NotificationImportance.High : NotificationImportance.Default);
                if (channelId == MessageSoundChannel)
                {
                    using var audio = new AudioAttributes.Builder().SetUsage(AudioUsageKind.Notification)!.Build();
                    channel.SetSound(sound, audio);
                }
                manager.CreateNotificationChannel(channel);
            }
            else
                existing.Dispose();
            builder = new Notification.Builder(context, channelId);
        }
        else
        {
            builder = new Notification.Builder(context);
            if (sound is not null)
                builder.SetSound(sound);
        }
        var intent = new Intent(context, typeof(MainActivity));
        intent.AddFlags(ActivityFlags.ClearTop | ActivityFlags.SingleTop);
        intent.PutExtra(ChatExtra, chatId.ToString("D"));
        intent.PutExtra(SessionExtra, sessionId.ToString("D"));
        if (callId is Guid call)
            intent.PutExtra(CallExtra, call.ToString("D"));
        var number = Interlocked.Increment(ref notificationId);
        using var open = PendingIntent.GetActivity(context, number, intent,
            PendingIntentFlags.UpdateCurrent | PendingIntentFlags.Immutable);
        if (callId.HasValue && OperatingSystem.IsAndroidVersionAtLeast(26))
            builder.SetTimeoutAfter(60_000);
        using var notification = builder
            .SetSmallIcon(callId.HasValue ? global::Android.Resource.Drawable.IcMenuCall
                : Resource.Drawable.qsock_notification)!
            .SetContentTitle(title)!
            .SetContentText(body)!
            .SetContentIntent(open)!
            .SetAutoCancel(true)!
            .Build();
        if (tag is not null)
            manager.Notify(tag, 0, notification);
        else
            manager.Notify(number, notification);
    }

    [System.Runtime.Versioning.SupportedOSPlatform("android26.0")]
    private static bool UseCustomMessageChannel(NotificationManager manager)
    {
        using var current = manager.GetNotificationChannel(MessageSoundChannel);
        if (current is not null)
            return true;

        using var previous = manager.GetNotificationChannel(Messages);
        if (previous is null)
            return true;

        using var previousSound = previous.Sound;
        using var defaultSound = RingtoneManager.GetDefaultUri(RingtoneType.Notification);
        return previous.Importance == NotificationImportance.Default &&
            (!OperatingSystem.IsAndroidVersionAtLeast(29) || !previous.HasUserSetImportance) &&
            (!OperatingSystem.IsAndroidVersionAtLeast(30) || !previous.HasUserSetSound) &&
            previousSound is not null && previousSound.Equals(defaultSound);
    }

    public void DismissCall(Guid callId)
    {
        if (global::Android.App.Application.Context.GetSystemService(Context.NotificationService)
            is NotificationManager manager)
            manager.Cancel($"ring:{callId:D}", 0);
    }
}
