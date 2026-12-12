using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Q.Sock.Server.Data;
using Q.Sock.Server.Services;

namespace Q.Sock.Server.Controllers;

[ApiController, Authorize, Route("api/admin/chats")]
public sealed class AdminChatsController(ChatDbContext db, AccessService access, MessengerService messenger) : ControllerBase
{
    [HttpGet]
    public async Task<object> List(string? search = null, int offset = 0, int limit = 30)
    {
        await access.Admin(User.UserId());
        offset = Math.Max(0, offset);
        limit = Math.Clamp(limit, 1, 100);
        var chats = db.Chats.AsNoTracking().Where(chat => chat.Type == "direct" || chat.Type == "group");
        var term = search?.Trim().TrimStart('@');
        if (!string.IsNullOrEmpty(term))
        {
            var upper = term.ToUpperInvariant();
            chats = chats.Where(chat => chat.Name.ToUpper().Contains(upper) || db.ChatParticipants.Any(member =>
                member.ChatId == chat.Id && member.Active && db.Users.Any(user => user.Id == member.UserId &&
                    user.NormalizedUserName != null && user.NormalizedUserName.Contains(upper))));
        }
        var total = await chats.CountAsync();
        var items = await chats.OrderBy(chat => chat.Name).ThenBy(chat => chat.Id).Skip(offset).Take(limit)
            .Select(chat => new
            {
                chat.Id, chat.Name, chat.Type,
                Members = db.ChatParticipants.Count(member => member.ChatId == chat.Id && member.Active),
            }).ToArrayAsync();
        return new { items, total };
    }

    [HttpDelete("{id:guid}")]
    public async Task<IActionResult> Delete(Guid id)
    {
        var actor = User.UserId();
        Guid[] members;
        await using (var transaction = await db.Database.BeginTransactionAsync())
        {
            await access.Admin(actor);
            var chat = await db.Chats.SingleOrDefaultAsync(chat => chat.Id == id && (chat.Type == "direct" || chat.Type == "group"))
                ?? throw new ApiException(404, "Чат не найден.");
            members = await db.ChatParticipants.Where(member => member.ChatId == id && member.Active)
                .Select(member => member.UserId).ToArrayAsync();
            db.Chats.Remove(chat);
            access.Audit(actor, "chat.delete", id);
            await db.SaveChangesAsync();
            await transaction.CommitAsync();
        }
        await messenger.NotifyChatDeleted(id, members);
        return NoContent();
    }
}
