using System.Net;
using Q.Sock.Core;

namespace Q.Sock.UI;

public interface IAndroidPushNotifications
{
    void SetActiveSession(Guid? sessionId);
    Guid KeyForSession(Guid sessionId);
    void Forget(Guid sessionId);
    Task<string?> GetRegistrationToken(string projectId);
}

public sealed partial class MessengerView
{
    private const string AndroidPushRoute = "api/notifications/android-push";
    private readonly SemaphoreSlim androidPushSync = new(1, 1);
    private bool androidPushRegistered;

    public async Task SyncAndroidPush()
    {
        if (notifications is not IAndroidPushNotifications android || client is not { } source ||
            account is not { SessionId: var sessionId } || sessionId == Guid.Empty || profile is null ||
            (source.Server.Scheme != "https" && !source.Server.IsLoopback))
            return;

        await androidPushSync.WaitAsync();
        try
        {
            if (source != client)
                return;
            var status = await source.Get<AndroidPushStatus>(AndroidPushRoute);
            if (status.ProjectId is not { } project || source != client)
                return;
            if (!notificationsEnabled && !callNotificationsEnabled)
            {
                android.Forget(sessionId);
                await source.Mutate(AndroidPushRoute, HttpMethod.Delete);
                if (source == client)
                    androidPushRegistered = false;
                return;
            }
            var token = await android.GetRegistrationToken(project);
            if (token is null || source != client)
                return;
            await source.Mutate(AndroidPushRoute, HttpMethod.Put, new
            {
                token,
                key = android.KeyForSession(sessionId),
                messages = notificationsEnabled,
                calls = callNotificationsEnabled,
                mutedChats = ScopedIds("chat"),
                mutedSpaces = ScopedIds("guild"),
            });
            if (source == client)
                androidPushRegistered = true;
        }
        catch (OperationCanceledException) { }
        catch (HttpRequestException error)
        {
            if (source == client)
                androidPushRegistered = false;
            if (error.StatusCode is not (HttpStatusCode.NotFound or HttpStatusCode.Unauthorized))
                ClientDiagnostics.Record("Android push registration", error);
        }
        catch (Exception error) when (error is IOException or WebException or System.Text.Json.JsonException)
        {
            if (source == client)
                androidPushRegistered = false;
            ClientDiagnostics.Record("Android push registration", error);
        }
        finally
        {
            androidPushSync.Release();
        }
    }

    private sealed record AndroidPushStatus(string? ProjectId);
}
