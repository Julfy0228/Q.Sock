namespace Q.Sock.Shared.Plugins;

// Targets are public client slots/controls, not DOM selectors or platform-specific names.
// A screen referenced by a patch may use Location = "none" to avoid a second menu entry.
public sealed record UiPatch(
    string Target, string Operation, string? ScreenId = null,
    string? Title = null, string? Icon = null, string? AvailabilityUrl = null);

public static class UiTargets
{
    public const string Sidebar = "workspace.sidebar";
    public const string SpaceToolbar = "space.toolbar";
    public const string ChatToolbar = "chat.toolbar";
    public const string Settings = "settings.sections";
    public const string Admin = "admin.sections";
    public const string ActiveCalls = "workspace.active-calls";
    public const string NewGroup = "chat.new-group";
    public const string ChatDetails = "chat.details";
}
