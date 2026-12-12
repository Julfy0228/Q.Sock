using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;

namespace Q.Sock.Server.Modules;

/// <summary>Persistent, restart-only overrides. The entire document is protected,
/// including nonsecret values, and replaced atomically on the same filesystem.</summary>
public sealed class PluginSettingsStore
{
    private readonly object gate = new();
    private readonly string path;
    private readonly IDataProtector protector;
    private readonly Dictionary<string,string?> baseline;
    private readonly Dictionary<string,string?> startup;
    private Dictionary<string,string?> saved;

    public PluginSettingsStore(string directory, IConfiguration configuration)
    {
        Directory.CreateDirectory(directory);
        path = Path.Combine(directory, "plugin-settings.protected");
        protector = DataProtectionProvider.Create(new DirectoryInfo(Path.Combine(directory, "keys")),
            options => options.SetApplicationName("Q.Sock.PluginSettings")).CreateProtector("plugin-overrides-v1");
        baseline = configuration.GetSection("Modules").AsEnumerable()
            .Where(x => x.Value != null).ToDictionary(x => x.Key, x => x.Value, StringComparer.OrdinalIgnoreCase);
        saved = File.Exists(path)
            ? new(JsonSerializer.Deserialize<Dictionary<string,string?>>(protector.Unprotect(File.ReadAllText(path)))
                ?? throw new InvalidDataException("Invalid plugin settings."), StringComparer.OrdinalIgnoreCase)
            : new(StringComparer.OrdinalIgnoreCase);
        startup = new(saved, StringComparer.OrdinalIgnoreCase);
    }

    public Dictionary<string,string?> StartupOverrides() => new(startup, StringComparer.OrdinalIgnoreCase);

    public string? Desired(string key)
    {
        lock (gate) return saved.TryGetValue(key, out var value) ? value : baseline.GetValueOrDefault(key);
    }

    public bool Pending(string id)
    {
        lock (gate)
        {
            var prefix = "Modules:" + id + ":";
            return saved.Keys.Concat(startup.Keys).Distinct(StringComparer.OrdinalIgnoreCase)
                .Where(k => k.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                .Any(k => (saved.TryGetValue(k,out var a) ? a : baseline.GetValueOrDefault(k))
                    != (startup.TryGetValue(k,out var b) ? b : baseline.GetValueOrDefault(k)));
        }
    }

    public void Save(string id, IReadOnlyDictionary<string,string?> changes)
    {
        lock (gate)
        {
            var next = new Dictionary<string,string?>(saved, StringComparer.OrdinalIgnoreCase);
            foreach (var (key,value) in changes)
            {
                var full = "Modules:" + id + ":" + key;
                if (value is null) next.Remove(full);
                else next[full] = value;
            }
            var temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(temp, protector.Protect(JsonSerializer.Serialize(next)));
                File.Move(temp,path,overwrite:true);
                saved = next;
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }
    }
}
