using System.ComponentModel.DataAnnotations;

namespace Q.Sock.Shared.Models.Auth;

public abstract class DeviceAuthRequest
{
    [Required(ErrorMessage = "Не переданы корректные данные устройства.")]
    [StringLength(128, ErrorMessage = "Не переданы корректные данные устройства.")]
    public string DeviceId { get; set; } = string.Empty;

    [Required(ErrorMessage = "Не переданы корректные данные устройства.")]
    [StringLength(128, ErrorMessage = "Не переданы корректные данные устройства.")]
    public string DeviceName { get; set; } = string.Empty;
}
