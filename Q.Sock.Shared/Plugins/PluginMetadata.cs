namespace Q.Sock.Shared.Plugins;

/// <summary>Public descriptive metadata. Do not put credentials in any of these fields.</summary>
public sealed record PluginMetadata(string? Version = null, string? Author = null, string? Description = null);

/// <summary>Explicitly declares a configuration key editable by a server administrator.
/// Kinds: text, secret, integer, boolean, select. Keys are relative to Modules:Id.
/// Secret values are never returned by the administration API.</summary>
public sealed record PluginSetting(string Key, string Label, string Kind = "text",
    bool Required = false, string? Description = null, int? Minimum = null, int? Maximum = null,
    ModuleOption[]? Options = null);
