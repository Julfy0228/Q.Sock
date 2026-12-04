using System.Collections.Concurrent;

namespace Q.Sock.Server.Services;

public sealed class UserPresence
{
    private readonly ConcurrentDictionary<string, Guid> connections = new();

    public void Connect(string connectionId, Guid userId) => connections[connectionId] = userId;
    public void Disconnect(string connectionId) => connections.TryRemove(connectionId, out _);
    public HashSet<Guid> OnlineUsers() => connections.Values.ToHashSet();
}
