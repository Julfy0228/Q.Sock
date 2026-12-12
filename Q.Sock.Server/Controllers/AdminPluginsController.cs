using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Q.Sock.Server.Data;
using Q.Sock.Server.Modules;
using Q.Sock.Server.Services;
using Q.Sock.Shared.Models;

namespace Q.Sock.Server.Controllers;

[ApiController, Authorize, Route("api/admin/plugins")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class AdminPluginsController(PluginRegistry registry, PluginSettingsStore store,
    ChatDbContext db, AccessService access) : ControllerBase
{
    public sealed record Change(bool? Enabled, Dictionary<string,string?>? Values);

    [HttpGet]
    public async Task<object> List()
    {
        await access.Admin(User.UserId());
        return new { items = registry.All.OrderBy(p=>p.Id).Select(Row).ToArray(), diagnostics = registry.Diagnostics };
    }

    private object Row(PluginRegistration p)
    {
        var prefix = "Modules:" + p.Id + ":";
        return new
        {
            p.Id,p.Title,p.Metadata,p.SharedVersion,p.Status,p.Diagnostic,
            HostSharedVersion = typeof(ModuleManifest).Assembly.GetName().Version?.ToString(),
            Enabled = bool.TryParse(store.Desired(prefix+"Enabled"),out var enabled) ? enabled : p.EnabledByDefault,
            RestartRequired = store.Pending(p.Id),
            Fields = p.Settings.Select(field => new
            {
                field.Key,field.Label,field.Kind,field.Required,field.Description,field.Minimum,field.Maximum,field.Options,
                Value = field.Kind == "secret" ? null : store.Desired(prefix+field.Key),
                HasValue = !string.IsNullOrEmpty(store.Desired(prefix+field.Key))
            })
        };
    }

    [HttpPut("{id}")]
    [RequestSizeLimit(131072)]
    public async Task<object> Save(string id, Change change)
    {
        var actor = User.UserId();
        await access.Admin(actor);
        var plugin = registry.Find(id) ?? throw new ApiException(404,"Плагин не найден.");
        if (plugin.Status == "incompatible") throw new ApiException(409,"Сначала обновите DLL плагина.");
        var changes = new Dictionary<string,string?>(StringComparer.OrdinalIgnoreCase);
        if (change.Enabled is bool enabled) changes["Enabled"] = enabled ? "true" : "false";
        foreach (var (key,value) in change.Values ?? new Dictionary<string,string?>())
        {
            var field = plugin.Settings.SingleOrDefault(f=>f.Key==key);
            if (field is null || value != null && !PluginRegistry.ValidValue(field,value))
                throw new ApiException(400,"Недопустимый параметр или значение.");
            changes.Add(key,value);
        }
        if (changes.Count == 0) return Row(plugin);
        await using var tx = await db.Database.BeginTransactionAsync();
        if (!await db.Users.AnyAsync(u=>u.Id==actor && u.Role==UserRole.Admin && !u.IsSuspended))
            throw new ApiException(403,"Только администратор сервера.");
        // Record only the action and module ID, never configuration values.
        access.Audit(actor,"plugin.settings.request",id);
        await db.SaveChangesAsync();
        // Serialize changes with account-role mutations until the file write finishes.
        store.Save(id,changes);
        await tx.CommitAsync();
        return Row(plugin);
    }
}
