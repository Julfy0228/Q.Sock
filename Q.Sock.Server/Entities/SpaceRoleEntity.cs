namespace Q.Sock.Server.Entities;

public sealed class SpaceRoleEntity
{
    public Guid SpaceId { get; set; }
    public Guid Id { get; set; }
    public string Name { get; set; } = "";
    public string? MentionId { get; set; }
    public string? Color { get; set; }
    public bool SeparateSection { get; set; }
    public bool CanAdminister { get; set; }
    public int Position { get; set; }
}

public sealed class SpaceRoleAssignment
{
    public Guid SpaceId { get; set; }
    public Guid RoleId { get; set; }
    public Guid UserId { get; set; }
}
