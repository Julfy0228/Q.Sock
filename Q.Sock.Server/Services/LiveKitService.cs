using System.Net;
using System.Text;
using System.Text.Json;
using Google.Protobuf;
using Livekit.Server.Sdk.Dotnet;


namespace Q.Sock.Server.Services;

internal sealed record CallJoinInfo(string Url, string Token);

public sealed class LiveKitService(HttpClient http, IConfiguration config)
{
    public bool Configured => !string.IsNullOrWhiteSpace(config["LiveKit:ApiKey"])
        && config["LiveKit:ApiSecret"] is { } secret && Encoding.UTF8.GetByteCount(secret) >= 32
        && Uri.TryCreate(config["LiveKit:Url"], UriKind.Absolute, out var url)
        && url.Scheme is "http" or "https" or "ws" or "wss";

    private string RoomPrefix => config["LiveKit:RoomPrefix"] is { Length: > 0 } prefix ? prefix : "qsock-";

    internal string RoomName(Guid id) => $"{RoomPrefix}{id:N}";

    internal bool TryRoomId(string room, out Guid id)
    {
        id = default;
        return room.StartsWith(RoomPrefix, StringComparison.Ordinal)
            && Guid.TryParseExact(room.AsSpan(RoomPrefix.Length), "N", out id);
    }

    internal static string Identity(Guid user, Guid session) => $"{user:N}:{session:N}";

    internal static bool TryIdentity(string identity, out Guid user, out Guid session)
    {
        user = session = default;
        return identity.Length == 65 && identity[32] == ':'
            && Guid.TryParseExact(identity.AsSpan(0, 32), "N", out user)
            && Guid.TryParseExact(identity.AsSpan(33), "N", out session);
    }

    internal CallJoinInfo Join(Guid call, Guid user, Guid session, bool muted, bool deafened, bool canShare)
    {
        EnsureConfigured();
        var token = new AccessToken(config["LiveKit:ApiKey"]!, config["LiveKit:ApiSecret"]!)
            .WithIdentity(Identity(user, session))
            .WithTtl(TimeSpan.FromMinutes(1))
            .WithGrants(new VideoGrants
            {
                Room = RoomName(call),
                RoomJoin = true,
                CanSubscribe = !deafened,
                CanPublish = true,
                CanPublishData = false,
                CanUpdateOwnMetadata = true,
                CanPublishSources = Sources(muted, canShare)
                    .Select(source => JsonNamingPolicy.SnakeCaseLower.ConvertName(source.ToString())).ToList(),
            })
            .ToJwt();

        var endpoint = new UriBuilder(config["LiveKit:Url"]!);
        endpoint.Scheme = endpoint.Scheme is "https" or "wss" ? "wss" : "ws";
        return new CallJoinInfo(endpoint.Uri.AbsoluteUri, token);
    }

    internal async Task<Room[]> ListRooms(CancellationToken token) =>
        (await Request(client => client.ListRooms(new ListRoomsRequest()), token))!.Rooms.ToArray();

    internal async Task<ParticipantInfo[]> ListParticipants(string room, CancellationToken token) =>
        (await Request(client => client.ListParticipants(new ListParticipantsRequest { Room = room }),
            token, ignoreMissing: true))?.Participants.ToArray() ?? [];

    internal Task Remove(string room, string identity, CancellationToken token) =>
        Request(client => client.RemoveParticipant(new RoomParticipantIdentity { Room = room, Identity = identity }),
            token, ignoreMissing: true);

    internal Task DeleteRoom(string room, CancellationToken token) =>
        Request(client => client.DeleteRoom(new DeleteRoomRequest { Room = room }), token, ignoreMissing: true);

    internal Task Update(string room, string identity, bool muted, bool deafened, bool canShare, CancellationToken token) =>
        Request(client => client.UpdateParticipant(new UpdateParticipantRequest
        {
            Room = room,
            Identity = identity,
            Permission = new ParticipantPermission
            {
                CanSubscribe = !deafened,
                CanPublish = true,
                CanPublishData = false,
                CanUpdateMetadata = true,
                CanPublishSources = { Sources(muted, canShare) },
            },
        }), token, ignoreMissing: true);

    internal static bool HasPermissions(ParticipantPermission? actual, bool muted, bool deafened, bool canShare) =>
        actual is { CanPublish: true, CanPublishData: false, CanUpdateMetadata: true }
        && actual.CanSubscribe == !deafened
        && actual.CanPublishSources.ToHashSet().SetEquals(Sources(muted, canShare));

    private static List<TrackSource> Sources(bool muted, bool canShare)
    {
        var sources = new List<TrackSource> { TrackSource.Camera };
        if (!muted)
            sources.Add(TrackSource.Microphone);
        if (canShare)
            sources.AddRange([TrackSource.ScreenShare, TrackSource.ScreenShareAudio]);
        return sources;
    }

    private void EnsureConfigured()
    {
        if (!Configured)
            throw new ApiException(503, "Медиасервер звонков не настроен.");
    }

    private async Task<T?> Request<T>(
        Func<RoomServiceClient, Task<T>> operation, CancellationToken token, bool ignoreMissing = false)
        where T : class
    {
        token.ThrowIfCancellationRequested();
        EnsureConfigured();
        var url = config["LiveKit:ServiceUrl"];
        var client = new RoomServiceClient(string.IsNullOrWhiteSpace(url) ? config["LiveKit:Url"]! : url, config["LiveKit:ApiKey"]!,
            config["LiveKit:ApiSecret"]!, http);
        try
        {
            return await operation(client).WaitAsync(token);
        }
        catch (TwirpException exception) when (ignoreMissing
            && exception.Status == (int)HttpStatusCode.NotFound && exception.Type == Twirp.ErrorCode.Not_Found)
        {
            return null;
        }
        catch (Exception exception) when (exception is TwirpException or HttpRequestException or InvalidProtocolBufferException
            || exception is OperationCanceledException && !token.IsCancellationRequested)
        {
            throw new ApiException(503, "Медиасервер звонков временно недоступен.");
        }
    }
}
