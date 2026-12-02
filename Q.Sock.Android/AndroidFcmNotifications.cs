#if QSOCK_FCM
using Android.App;
using Android.Content;
using Android.Gms.Extensions;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using Firebase;
using Firebase.Messaging;
using Q.Sock.UI;

namespace Q.Sock.Android;

internal sealed partial class AndroidMessageNotifications : IAndroidPushNotifications
{
    private static Guid? activeSession;
    private static readonly object Sessions = new();
    private static AndroidMessageNotifications Instance { get; } = new();

    private static ISharedPreferences PushKeys =>
        Application.Context.GetSharedPreferences("push-keys", FileCreationMode.Private)!;

    public void SetActiveSession(Guid? sessionId)
    {
        lock (Sessions)
            activeSession = sessionId;
    }

    public Guid KeyForSession(Guid sessionId)
    {
        lock (Sessions)
        {
            if (Guid.TryParse(PushKeys.GetString(sessionId.ToString("D"), null), out var key))
                return key;
            key = Guid.NewGuid();
            using var editor = PushKeys.Edit()!;
            editor.PutString(sessionId.ToString("D"), key.ToString("D"))!.Commit();
            return key;
        }
    }

    public void Forget(Guid sessionId)
    {
        lock (Sessions)
        {
            using var editor = PushKeys.Edit()!;
            editor.Remove(sessionId.ToString("D"))!.Commit();
        }
    }

    public async Task<string?> GetRegistrationToken(string projectId)
    {
        try
        {
            if (!string.Equals(FirebaseApp.Instance.Options.ProjectId, projectId, StringComparison.Ordinal))
                return null;
            using var token = await FirebaseMessaging.Instance.GetToken().AsAsync<Java.Lang.String>();
            return token?.ToString();
        }
        catch (Exception error) when (error is Java.Lang.Exception or InvalidOperationException)
        {
            ClientDiagnostics.Record("Android FCM token", error);
            return null;
        }
    }

    internal static void Receive(IDictionary<string, string> data)
    {
        if (!data.TryGetValue("chatId", out var chat) || !Guid.TryParse(chat, out var chatId) ||
            !data.TryGetValue("sessionId", out var session) || !Guid.TryParse(session, out var sessionId) ||
            !data.TryGetValue("key", out var signature) || !Guid.TryParse(signature, out var key) ||
            !data.TryGetValue("id", out var alert) || !Guid.TryParse(alert, out var id) ||
            !data.TryGetValue("kind", out var kind))
            return;

        lock (Sessions)
        {
            if (!Guid.TryParse(PushKeys.GetString(sessionId.ToString("D"), null), out var saved) || saved != key)
                return;
            if (kind == "dismiss")
            {
                Instance.DismissCall(id);
                return;
            }
            if (kind == "missed")
            {
                Instance.DismissCall(id);
                if (!Instance.IsActive || activeSession != sessionId)
                    Instance.ShowMissedCall("Пропущенный звонок", "Откройте Q.Sock, чтобы перейти к чату.", chatId, sessionId, id);
            }
            else if (!Instance.IsActive || activeSession != sessionId)
            {
                if (kind == "incoming")
                    Instance.Show("Входящий звонок", "Откройте Q.Sock, чтобы ответить.", chatId, sessionId, id);
                if (kind == "message")
                    Instance.ShowMessage("Новое сообщение", "Откройте Q.Sock, чтобы прочитать.", chatId, sessionId, id);
            }
        }
    }

    internal static void RefreshToken()
    {
        if (MainActivity.Active is null)
            return;
        Dispatcher.UIThread.Post(async () =>
        {
            if (Avalonia.Application.Current?.ApplicationLifetime is ISingleViewApplicationLifetime
                { MainView: MessengerView view })
                await view.SyncAndroidPush();
        });
    }
}

[Service(Exported = false)]
[IntentFilter(["com.google.firebase.MESSAGING_EVENT"])]
public sealed class QSockFirebaseService : FirebaseMessagingService
{
    public override void OnMessageReceived(RemoteMessage message) =>
        AndroidMessageNotifications.Receive(message.Data);

    public override void OnNewToken(string token) => AndroidMessageNotifications.RefreshToken();
}
#endif
