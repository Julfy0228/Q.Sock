using Q.Sock.Shared.Models;

namespace Q.Sock.Server.Services;

public sealed class UserPresence
{
    private readonly object gate = new();
    private readonly Dictionary<string, Guid> connections = new();
    private readonly Dictionary<Guid, OnlineUser> users = new();

    public PresenceChangedInfo? Connect(string connectionId, Guid userId)
    {
        lock (gate)
        {
            if (!connections.TryAdd(connectionId, userId))
                return null;

            if (users.TryGetValue(userId, out var user))
            {
                user.Connections++;
                return null;
            }

            users.Add(userId, new OnlineUser());
            return new PresenceChangedInfo(userId, true, DateTime.UtcNow);
        }
    }

    public PresenceChangedInfo? Disconnect(string connectionId)
    {
        lock (gate)
        {
            if (!connections.Remove(connectionId, out var userId))
                return null;

            var user = users[userId];
            user.Connections--;
            if (user.Connections > 0)
                return null;

            users.Remove(userId);
            return new PresenceChangedInfo(userId, false, DateTime.UtcNow);
        }
    }

    public HashSet<Guid> OnlineUsers()
    {
        lock (gate)
            return users.Keys.ToHashSet();
    }

    public bool TryPublishTyping(Guid userId)
    {
        lock (gate)
        {
            var now = Environment.TickCount64;
            if (!users.TryGetValue(userId, out var user) || now < user.NextTypingAt)
                return false;

            user.NextTypingAt = now + 2000;
            return true;
        }
    }

    private sealed class OnlineUser
    {
        public int Connections { get; set; } = 1;
        public long NextTypingAt { get; set; }
    }
}
