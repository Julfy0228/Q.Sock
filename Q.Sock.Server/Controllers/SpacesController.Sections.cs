using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Q.Sock.Server.Services;

namespace Q.Sock.Server.Controllers;

public sealed partial class SpacesController
{
    [HttpGet("spaces/{id:guid}/sections")]
    public async Task<string[]> Sections(Guid id)
    {
        if (!await db.SpaceMembers.AnyAsync(p => p.SpaceId == id && p.UserId == Me && p.Active))
            throw new ApiException(403, "Нет доступа.");
        return await db.Database.SqlQuery<string>($"""
            SELECT Name AS Value FROM (
                SELECT Name, Position, 0 AS Derived FROM ChannelSections WHERE SpaceId = {id}
                UNION ALL
                SELECT DISTINCT c.Category, 0, 1
                FROM Chats c
                WHERE c.SpaceId = {id} AND c.Category <> ''
                    AND NOT EXISTS (
                        SELECT 1 FROM ChannelSections s WHERE s.SpaceId = {id} AND s.Name = c.Category
                    )
            )
            ORDER BY Derived, Position, Name
            """).ToArrayAsync();
    }

    public sealed record SectionChange(string Operation, string Name, string? Target, Guid? ChannelId, Guid? Before = null);

    [HttpPost("spaces/{id:guid}/sections")]
    public async Task<IActionResult> ChangeSection(Guid id, SectionChange request)
    {
        await access.ManageSpace(id, Me);
        await using var tx = await db.Database.BeginTransactionAsync();
        var sections = (await Sections(id)).ToList();
        var name = request.Name.Trim();
        var target = request.Target?.Trim() ?? "";
        if (name.Length > 60 || target.Length > 60)
            throw new ApiException(400, "Название раздела должно содержать до 60 символов.");
        if (request.Operation != "create" && name.Length > 0 && !sections.Contains(name))
            throw new ApiException(409, "Раздел уже изменился.");
        switch (request.Operation)
        {
            case "create" when name.Length > 0 && !sections.Contains(name):
                sections.Add(name);
                break;
            case "rename" when name.Length > 0 && target.Length > 0 && !sections.Contains(target):
                sections[sections.IndexOf(name)] = target;
                await db.Chats.Where(c => c.SpaceId == id && c.Category == name)
                    .ExecuteUpdateAsync(set => set.SetProperty(c => c.Category, target));
                break;
            case "delete" when name.Length > 0:
                sections.Remove(name);
                await db.Chats.Where(c => c.SpaceId == id && c.Category == name)
                    .ExecuteUpdateAsync(set => set.SetProperty(c => c.Category, ""));
                break;
            case "move" when name.Length > 0 && name != target && (target == "" || sections.Contains(target)):
                sections.Remove(name);
                sections.Insert(target == "" ? sections.Count : sections.IndexOf(target), name);
                break;
            case "channel" when request.ChannelId is { } channel:
                var moved = await db.Chats.SingleOrDefaultAsync(c => c.Id == channel && c.SpaceId == id)
                    ?? throw new ApiException(404, "Канал не найден.");
                var siblings = await db.Chats.Where(c => c.SpaceId == id && c.Category == name && c.Id != channel)
                    .OrderBy(c => c.ChannelPosition).ThenBy(c => c.Name).ThenBy(c => c.Id).ToListAsync();
                var position = request.Before is { } before ? siblings.FindIndex(c => c.Id == before) : siblings.Count;
                if (position < 0) throw new ApiException(409, "Положение канала изменилось.");
                moved.Category = name;
                siblings.Insert(position, moved);
                for (int i = 0; i < siblings.Count; i++) siblings[i].ChannelPosition = i;
                await db.SaveChangesAsync();
                break;
            default:
                throw new ApiException(400, "Проверьте название и положение раздела.");
        }
        if (request.Operation != "channel")
        {
            await db.Database.ExecuteSqlAsync($"DELETE FROM ChannelSections WHERE SpaceId = {id}");
            for (int i = 0; i < sections.Count; i++)
                await db.Database.ExecuteSqlAsync($"INSERT INTO ChannelSections VALUES ({id}, {sections[i]}, {i})");
        }
        await tx.CommitAsync();
        await messenger.NotifySections(id);
        return NoContent();
    }
}
