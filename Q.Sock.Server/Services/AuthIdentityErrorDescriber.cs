using Microsoft.AspNetCore.Identity;

namespace Q.Sock.Server.Services;

public sealed class AuthIdentityErrorDescriber : IdentityErrorDescriber
{
    public override IdentityError DuplicateUserName(string userName) => new()
    {
        Code = nameof(DuplicateUserName),
        Description = "Этот логин уже занят.",
    };

    public override IdentityError PasswordTooShort(int length)
    {
        var error = base.PasswordTooShort(length);
        error.Description = AuthValidation.Registration.Password.MinimumLengthMessage ?? error.Description;
        return error;
    }
}
