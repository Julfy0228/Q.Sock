namespace Q.Sock.Shared.Models;

public sealed class PhotoGalleryItem
{
    public Guid Id { get; set; }
    public Guid MessageId { get; set; }
    public string Name { get; set; } = "";
    public string ContentType { get; set; } = "";
}

public sealed record PhotoGalleryPage(PhotoGalleryItem[] Items, bool HasPrevious, bool HasNext);
