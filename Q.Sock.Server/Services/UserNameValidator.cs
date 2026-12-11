using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Identity;
using Q.Sock.Server.Entities;
using Q.Sock.Shared.Models.Auth;

namespace Q.Sock.Server.Services;

public sealed class UserNameValidator : IUserValidator<UserEntity>
{
    public Task<IdentityResult> ValidateAsync(UserManager<UserEntity> manager, UserEntity user)
    {
        if (string.IsNullOrWhiteSpace(user.UserName))
            return Task.FromResult(IdentityResult.Success);

        var context = new ValidationContext(new RegisterRequest()) { MemberName = nameof(RegisterRequest.UserName) };
        var errors = new List<ValidationResult>();
        if (Validator.TryValidateProperty(user.UserName, context, errors))
            return Task.FromResult(IdentityResult.Success);

        return Task.FromResult(IdentityResult.Failed(errors.Select(error => new IdentityError
        {
            Code = nameof(IdentityErrorDescriber.InvalidUserName),
            Description = error.ErrorMessage!,
        }).ToArray()));
    }
}
