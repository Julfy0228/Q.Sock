using System.ComponentModel.DataAnnotations;
using Q.Sock.Shared.Models.Auth;

namespace Q.Sock.Shared.Models;

public sealed class ProfileUpdateRequest : IValidatableObject
{
    public const int AboutMeMaxLength = 190;

    public sealed class BannerUpdate
    {
        [RegularExpression("^#[0-9a-fA-F]{6}$")]
        public string? Color { get; set; }
    }

    public BannerUpdate? Banner { get; set; }
    [StringLength(80)]
    public string? CustomStatus { get; set; }
    [StringLength(AboutMeMaxLength)]
    public string? AboutMe { get; set; }
    public string UserName { get; set; } = "";
    public string DisplayName { get; set; } = "";

    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        var profile = new RegisterRequest { UserName = UserName, DisplayName = DisplayName };
        foreach (var (member, value) in new[]
        {
            (nameof(UserName), profile.UserName),
            (nameof(DisplayName), profile.DisplayName),
        })
        {
            var errors = new List<ValidationResult>();
            Validator.TryValidateProperty(value, new ValidationContext(profile) { MemberName = member }, errors);
            foreach (var error in errors)
                yield return new ValidationResult(error.ErrorMessage, [member]);
        }
    }
}
