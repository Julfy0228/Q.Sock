using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Q.Sock.Server.Data;
using Q.Sock.Server.Entities;
using Q.Sock.Server.Hubs;
using Q.Sock.Server.Services;
using Q.Sock.Shared.Models;
using Q.Sock.Shared.Models.Auth;

namespace Q.Sock.Server.Controllers;

[ApiController, Authorize, Route("api/admin/users")]
public sealed class AdminAccountsController(ChatDbContext db, AccessService access,
    UserManager<UserEntity> manager, IHubContext<ChatHub> hub, MessengerService messenger) : ControllerBase
{
    private Guid Me => User.UserId();
    public sealed record ProfileChange(string UserName, string DisplayName);
    public sealed record CreateAccount(string UserName, string DisplayName, string Password);
    public sealed record PasswordChange(string Password);

    [HttpPost]
    public async Task<IActionResult> Create(CreateAccount request)
    {
        await using var tx = await db.Database.BeginTransactionAsync();
        await access.Admin(Me);
        var profile = ValidateProfile(request.UserName, request.DisplayName);
        ValidatePassword(request.Password);
        var user = new UserEntity { Id = Guid.NewGuid(), UserName = profile.UserName.ToLowerInvariant(),
            DisplayName = profile.DisplayName, Role = UserRole.User };
        try { Ensure(await manager.CreateAsync(user, request.Password)); }
        catch (DbUpdateException e) when (e.InnerException is SqliteException { SqliteExtendedErrorCode: 2067 })
        { throw new ApiException(409, "Этот логин уже занят."); }
        access.Audit(Me, "user.create", user.Id);
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return StatusCode(201, new { user.Id, user.UserName, user.DisplayName, user.Role });
    }

    [HttpPut("{id:guid}/profile")]
    public async Task<IActionResult> UpdateProfile(Guid id, ProfileChange request)
    {
        await using var tx = await db.Database.BeginTransactionAsync();
        await access.Admin(Me);
        var profile = ValidateProfile(request.UserName, request.DisplayName);
        var user = await db.Users.FindAsync(id) ?? throw new ApiException(404, "Пользователь не найден.");
        user.UserName = profile.UserName.ToLowerInvariant();
        user.DisplayName = profile.DisplayName;
        try { Ensure(await manager.UpdateAsync(user)); }
        catch (DbUpdateException e) when (e.InnerException is SqliteException { SqliteExtendedErrorCode: 2067 })
        { throw new ApiException(409, "Этот логин уже занят."); }
        access.Audit(Me, "user.profile.update", id);
        await db.SaveChangesAsync();
        await tx.CommitAsync();
        return NoContent();
    }

    [HttpPost("{id:guid}/password")]
    public async Task<IActionResult> ResetPassword(Guid id, PasswordChange request)
    {
        Guid[] revoked;
        await using (var tx = await db.Database.BeginTransactionAsync())
        {
            await access.Admin(Me);
            ValidatePassword(request.Password);
            var user = await db.Users.FindAsync(id) ?? throw new ApiException(404, "Пользователь не найден.");
            foreach (var validator in manager.PasswordValidators)
                Ensure(await validator.ValidateAsync(manager, user, request.Password));
            user.PasswordHash = manager.PasswordHasher.HashPassword(user, request.Password);
            user.AccessFailedCount = 0;
            user.LockoutEnd = null;
            Ensure(await manager.UpdateSecurityStampAsync(user));
            var sessions = db.DeviceSessions.Where(s => s.UserId == id && s.RevokedAtUtc == null);
            revoked = await sessions.Select(s => s.Id).ToArrayAsync();
            var now = DateTime.UtcNow;
            await sessions.ExecuteUpdateAsync(setters => setters.SetProperty(s => s.RevokedAtUtc, now));
            access.Audit(Me, "user.password.reset", id);
            await db.SaveChangesAsync();
            await tx.CommitAsync();
        }
        if (revoked.Length > 0)
            await hub.Clients.Groups(revoked.Select(ChatHub.SessionGroup).ToArray()).SendAsync("SessionRevoked");
        return NoContent();
    }

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id)
    {
        Guid[] sessions;
        ILookup<Guid, Guid> directMembers;
        await using (var transaction = await db.Database.BeginTransactionAsync())
        {
            await access.Admin(Me);
            var user = await db.Users.FindAsync(id) ?? throw new ApiException(404, "Пользователь не найден.");
            if (user.Role == UserRole.Admin && !user.IsSuspended &&
                !await db.Users.AnyAsync(other => other.Id != id && other.Role == UserRole.Admin && !other.IsSuspended))
                throw new ApiException(409, "Нельзя удалить последнего активного администратора.");

            var key = id.ToString("N");
            var directChats = await db.Chats.Where(chat => chat.Type == "direct" && (chat.OwnerId == id ||
                db.ChatParticipants.Any(member => member.ChatId == chat.Id && member.UserId == id) ||
                chat.DirectKey != null && (chat.DirectKey.StartsWith(key + ":") || chat.DirectKey.EndsWith(":" + key))))
                .ToArrayAsync();
            var directIds = directChats.Select(chat => chat.Id).ToArray();
            const string historyConflict = "Аккаунт связан с общими чатами или пространствами. Для сохранения этой истории можно заблокировать аккаунт.";
            if (await db.Spaces.AnyAsync(space => space.OwnerId == id) ||
                await db.Chats.AnyAsync(chat => chat.OwnerId == id && !directIds.Contains(chat.Id)) ||
                await db.Messages.AnyAsync(message => message.SenderId == id && (!message.ChatId.HasValue || !directIds.Contains(message.ChatId.Value))) ||
                await db.Attachments.AnyAsync(file => file.UploadedBy == id && !directIds.Contains(file.ChatId)) ||
                await db.Calls.AnyAsync(call => call.OrganizerId == id && !directIds.Contains(call.ChatId)))
                throw new ApiException(409, historyConflict);

            sessions = await db.DeviceSessions.Where(session => session.UserId == id && session.RevokedAtUtc == null)
                .Select(session => session.Id).ToArrayAsync();
            directMembers = (await db.ChatParticipants.Where(member => directIds.Contains(member.ChatId) && member.Active)
                .Select(member => new { member.ChatId, member.UserId }).ToArrayAsync())
                .ToLookup(member => member.ChatId, member => member.UserId);
            db.Chats.RemoveRange(directChats);
            await db.SaveChangesAsync();
            try
            {
                Ensure(await manager.DeleteAsync(user));
            }
            catch (DbUpdateException error) when (error.InnerException is SqliteException
                { SqliteExtendedErrorCode: 787 or 1811 })
            {
                throw new ApiException(409, historyConflict);
            }

            access.Audit(Me, "user.delete", id);
            await db.SaveChangesAsync();
            await transaction.CommitAsync();
        }

        if (sessions.Length > 0)
            await hub.Clients.Groups(sessions.Select(ChatHub.SessionGroup).ToArray()).SendAsync("SessionRevoked");
        foreach (var members in directMembers)
            await messenger.NotifyChatDeleted(members.Key, members.ToArray());
        return NoContent();
    }

    private static RegisterRequest ValidateProfile(string login, string name)
    {
        var request = new RegisterRequest { UserName = login, DisplayName = name };
        Validate(request, nameof(RegisterRequest.UserName), request.UserName);
        Validate(request, nameof(RegisterRequest.DisplayName), request.DisplayName);
        return request;
    }

    private static void ValidatePassword(string password)
    {
        if (password is null || password.Length > 1024)
            throw new ApiException(400, "Недопустимый пароль.");
        Validate(new RegisterRequest { Password = password }, nameof(RegisterRequest.Password), password);
    }

    private static void Validate(RegisterRequest request, string field, object value)
    {
        var errors = new List<ValidationResult>();
        if (!Validator.TryValidateProperty(value, new ValidationContext(request) { MemberName = field }, errors))
            throw new ApiException(400, string.Join(" ", errors.Select(e => e.ErrorMessage)));
    }

    private static void Ensure(IdentityResult result)
    {
        if (result.Succeeded) return;
        throw new ApiException(result.Errors.Any(e => e.Code is nameof(IdentityErrorDescriber.DuplicateUserName)
            or nameof(IdentityErrorDescriber.ConcurrencyFailure)) ? 409 : 400,
            string.Join(" ", result.Errors.Select(e => e.Description)));
    }
}
