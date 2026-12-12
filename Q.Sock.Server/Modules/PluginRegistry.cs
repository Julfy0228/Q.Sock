using System.Globalization;
using System.Text.RegularExpressions;

namespace Q.Sock.Server.Modules;

public sealed record PluginRegistration(string Id, string Title, PluginMetadata Metadata, string SharedVersion,
    PluginSetting[] Settings, bool EnabledByDefault, string Status, string? Diagnostic);

public sealed record PluginDiscoveryDiagnostic(string FileName, string? SharedVersion, string Status, string Message);

public sealed class PluginRegistry
{
    private readonly Dictionary<string,PluginRegistration> modules = new(StringComparer.Ordinal);
    private readonly List<PluginDiscoveryDiagnostic> diagnostics = [];
    public IReadOnlyList<PluginDiscoveryDiagnostic> Diagnostics => diagnostics;
    internal void Report(PluginDiscoveryDiagnostic diagnostic) => diagnostics.Add(diagnostic);
    public IReadOnlyCollection<PluginRegistration> All => modules.Values;
    public PluginRegistration? Find(string id) => modules.GetValueOrDefault(id);

    internal void Add(PluginRegistration registration)
    {
        if (!modules.TryAdd(registration.Id, registration))
            throw new InvalidOperationException("Duplicate plugin identifier: " + registration.Id);
    }

    internal void Update(PluginRegistration registration) => modules[registration.Id] = registration;

    public static bool Compatible(Version? requested, Version? actual) =>
        requested != null && actual != null && requested.Major == actual.Major && requested.Minor == actual.Minor
        && requested <= actual;

    internal static void ValidateSchema(PluginSetting[] settings)
    {
        if (settings.Length > 100 || settings.Select(s => s.Key).Distinct(StringComparer.OrdinalIgnoreCase).Count() != settings.Length)
            throw new InvalidOperationException("Invalid plugin settings schema.");
        foreach (var field in settings)
            if (!Regex.IsMatch(field.Key, @"^[A-Za-z][A-Za-z0-9_]*(?::[A-Za-z][A-Za-z0-9_]*)*$")
                || field.Key.Length > 128 || field.Key.Split(':')[0].Equals("Enabled", StringComparison.OrdinalIgnoreCase)
                || field.Kind is not ("text" or "secret" or "integer" or "boolean" or "select")
                || string.IsNullOrWhiteSpace(field.Label) || field.Label.Length > 160
                || field.Kind == "select" && (field.Options is not { Length: > 0 and <= 100 }
                    || field.Options.Select(o=>o.Value).Distinct(StringComparer.Ordinal).Count()!=field.Options.Length)
                || field.Minimum > field.Maximum)
                throw new InvalidOperationException("Invalid plugin settings schema.");
        foreach (var field in settings)
            if (settings.Any(other => other.Key.StartsWith(field.Key + ":", StringComparison.OrdinalIgnoreCase)))
                throw new InvalidOperationException("Overlapping plugin settings keys.");
    }

    public static bool ValidValue(PluginSetting field, string value)
    {
        if (value.Length > 8192 || field.Required && string.IsNullOrWhiteSpace(value)) return false;
        return field.Kind switch
        {
            "integer" => int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var number)
                && number >= (field.Minimum ?? int.MinValue) && number <= (field.Maximum ?? int.MaxValue),
            "boolean" => value is "true" or "false",
            "select" => field.Options?.Any(o=>o.Value==value)==true,
            "text" or "secret" => true,
            _ => false
        };
    }
}
