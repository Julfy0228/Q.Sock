namespace Q.Sock.Shared.Plugins;

public interface ISpaceCreationPolicy
{
    Task EnsureCanCreate(Guid userId, CancellationToken token);
}
