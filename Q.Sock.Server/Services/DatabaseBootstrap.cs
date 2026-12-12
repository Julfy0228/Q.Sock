using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Q.Sock.Server.Data;
using Q.Sock.Server.Entities;
using Q.Sock.Shared.Models.Auth;
using Q.Sock.Shared.Models;

namespace Q.Sock.Server.Services;

public static class DatabaseBootstrap
{
    public static async Task Initialize(IServiceProvider services)
    {
        var db = services.GetRequiredService<ChatDbContext>();
        var cfg = services.GetRequiredService<IConfiguration>();
        var login = cfg["Bootstrap:AdminUser"]?.Trim();
        var password = cfg["Bootstrap:AdminPassword"];
        if (string.IsNullOrWhiteSpace(login) || string.IsNullOrWhiteSpace(password) ||
            await db.Users.AnyAsync(existing => existing.Role == UserRole.Admin && !existing.IsSuspended))
            return;

        var request = new RegisterRequest { UserName = login, Password = password };
        Validator.ValidateProperty(request.UserName, new ValidationContext(request) { MemberName = nameof(request.UserName) });
        Validator.ValidateProperty(request.Password, new ValidationContext(request) { MemberName = nameof(request.Password) });

        var manager = services.GetRequiredService<UserManager<UserEntity>>();
        var user = await manager.FindByNameAsync(request.UserName);
        if (user is not null)
        {
            if (user.IsSuspended || !await manager.CheckPasswordAsync(user, request.Password))
                throw new InvalidOperationException("Bootstrap: логин занят. Для назначения администратора укажите пароль этой учётной записи или другой логин.");
            user.Role = UserRole.Admin;
            EnsureSuccess(await manager.UpdateAsync(user));
            return;
        }

        var admin = new UserEntity
        {
            Id = Guid.NewGuid(),
            UserName = request.UserName.ToLowerInvariant(),
            DisplayName = login,
            Role = UserRole.Admin,
        };
        EnsureSuccess(await manager.CreateAsync(admin, request.Password));
    }

    private static void EnsureSuccess(IdentityResult result)
    {
        if (!result.Succeeded)
            throw new InvalidOperationException(string.Join("; ", result.Errors.Select(error => error.Description)));
    }
}
