namespace Q.Sock.Shared.Plugins.UI;

/// <summary>Portable view description. Bindings are paths, never executable code.</summary>
public sealed record UiNode(
    string Type,
    string? Text = null,
    string? Icon = null,
    string? Value = null,
    string? Visible = null,
    string? Action = null,
    UiNode[]? Children = null,
    string? Items = null,
    string? Style = null,
    string? Max = null,
    string? Label = null);
