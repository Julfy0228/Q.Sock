namespace Q.Sock.Server.Services;

public interface ISpaceCreationPolicy
{
    Task EnsureCanCreate(Guid userId, CancellationToken token);
}
