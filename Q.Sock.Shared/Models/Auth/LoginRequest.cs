using System.ComponentModel.DataAnnotations;

namespace Q.Sock.Shared.Models.Auth;

public sealed class LoginRequest : DeviceAuthRequest
{
    [Required(ErrorMessage = "Введите логин.")]
    public string UserName { get; set; } = string.Empty;

    [Required(ErrorMessage = "Введите пароль.")]
    public string Password { get; set; } = string.Empty;
}
