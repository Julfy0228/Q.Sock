namespace Q.Sock.Shared.Plugins;

public sealed record ModuleManifest(string Id, string Title, int SchemaVersion, ModuleScreen[] Screens, UiPatch[]? Patches = null);

public sealed record ModuleScreen(
    string Id,
    string Title,
    string Kind,
    string DataUrl,
    ModuleAction[] Actions,
    string Location = "sidebar",
    string? Icon = null,
    string? AvailabilityUrl = null)
{
    public UI.UiNode? Ui { get; init; }
    public Dictionary<string, UI.UiNode>? Regions { get; init; }
}

public sealed record ModuleAction(
    string Id, string Label, string Method, string Url, string? Navigation = null, string? Icon = null);

public sealed record ModuleListItem(string Title, string? Description, ModuleAction[]? Actions = null,
    DateTime? StartsAtUtc = null, int? DurationMinutes = null);

public sealed record ModuleScreenData(
    ModuleListItem[]? Items = null,
    ModuleField[]? Fields = null,
    Dictionary<string, object?>? Values = null,
    ModuleAction[]? Actions = null,
    string? Title = null,
    string? Kind = null,
    ModuleAudienceGroup[]? Groups = null,
    ModuleMemberDecoration[]? Decorations = null,
    string? Description = null);

public sealed record ModuleField(
    string Id,
    string Label,
    string Kind,
    bool Required = false,
    ModuleOption[]? Options = null,
    string? Placeholder = null,
    string? VisibleWhenField = null,
    string? VisibleWhenValue = null,
    string[]? VisibleWhenValues = null);

public sealed record ModuleOption(string Value, string Label);

public sealed record ModuleAudienceGroup(string Id, string Title, ModuleAudienceMember[] Members);

public sealed record ModuleAudienceMember(Guid UserId, string Name);

public sealed record ModuleMemberDecoration(Guid UserId, ModuleMemberRole[] Roles, string? RoleCaption = null);

public sealed record ModuleMemberRole(string Name, string? Section, string? Color, int Position = 0);

public sealed record ModuleActionResult(string? Message = null, Guid? ChatId = null, Guid? CallId = null);
