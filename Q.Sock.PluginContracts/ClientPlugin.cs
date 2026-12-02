using Avalonia.Controls;
using Q.Sock.Core;
using Q.Sock.Shared.Models;

namespace Q.Sock.UI.Plugins;

public abstract class ClientPlugin
{
    public abstract string Id { get; }
    public abstract string Version { get; }
    public virtual string Title => Id;
    public virtual string Slot => "action";

    public abstract Control CreateView(ClientPluginContext context);
    public virtual IReadOnlyList<ClientUiAction> GetActions(ClientPluginContext context) => [];
    public virtual string? GetManagedDescription(ClientPluginContext context) => null;
    public virtual string? GetRoleCaption(string role) => null;
    public virtual Task<bool> OpenCallAudience(ClientPluginContext context) => Task.FromResult(false);
    public virtual Task EnrichMembers(ClientPluginContext context, IReadOnlyList<MemberInfo> members) => Task.CompletedTask;
    public virtual Control? CreateShell(ClientPluginContext context) => null;
}

public sealed class ClientPluginContext
{
    public required MessengerClient Client { get; init; }
    public IReadOnlySet<string> ServerModuleIds { get; init; } = new HashSet<string>();
    public Guid? ChatId { get; init; }
    public ChatInfo? Chat { get; init; }
    public GuildInfo? Guild { get; init; }
    public Profile? Profile { get; init; }
    public IReadOnlyList<ChatInfo> Chats { get; init; } = [];
    public IReadOnlyList<GuildInfo> Guilds { get; init; } = [];
    public Func<string, Control, double, Task> OpenDialog { get; init; } =
        (_, _, _) => Task.CompletedTask;
    public Func<string, Control, Task>? OpenPage { get; init; }
    public Func<Guid, Task> OpenChat { get; init; } = _ => Task.CompletedTask;
    public Func<Guid, Task> OpenCall { get; init; } = _ => Task.CompletedTask;
    public Func<Task> RefreshMembers { get; init; } = () => Task.CompletedTask;
    public required Action RefreshWorkspace { get; init; }
    public required Action<string> ShowMessage { get; init; }
}

public enum ClientUiLocation
{
    Sidebar,
    Workspace,
    Chat,
    ServerSettings,
}

public sealed class ClientUiAction
{
    public string Id { get; init; } = "";
    public string Title { get; init; } = "";
    public string Icon { get; init; } = "ExtensionOutlined";
    public ClientUiLocation Location { get; init; }
    public Func<Task> Execute { get; init; } = () => Task.CompletedTask;
}
