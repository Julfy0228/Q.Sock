using System.ComponentModel.DataAnnotations;

namespace Q.Sock.Shared.Models.Auth;

public sealed class RegisterRequest : DeviceAuthRequest
{
    [StringLength(128)]
    public string? InviteCode { get; set; }

    private string userName = string.Empty;
    private string displayName = string.Empty;

    [Required(ErrorMessage = "Введите логин.")]
    [StringLength(256, ErrorMessage = "Логин должен содержать не более {1} символов.")]
    [RegularExpression("[a-zA-Z0-9]+", ErrorMessage = "Логин может содержать только латинские буквы и цифры.")]
    public string UserName
    {
        get => userName;
        set => userName = value?.Trim() ?? string.Empty;
    }

    [Required(ErrorMessage = "Введите отображаемое имя.")]
    [StringLength(32, ErrorMessage = "Отображаемое имя должно содержать не более {1} символов.")]
    [RegularExpression(@"\s*\S[\s\S]*", ErrorMessage = "Введите отображаемое имя.")]
    public string DisplayName
    {
        get => displayName;
        set => displayName = value?.Trim() ?? string.Empty;
    }

    [Required(ErrorMessage = "Введите пароль.")]
    [MinLength(8, ErrorMessage = "Пароль должен содержать не менее {1} символов.")]
    public string Password { get; set; } = string.Empty;
}
