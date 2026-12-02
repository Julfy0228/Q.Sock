using Avalonia.Controls;
using Q.Sock.Server.Modules;
using Q.Sock.UI.Plugins;

namespace Q.Sock.Tests.PluginFixture;

public sealed class FirstClient : ClientPlugin
{
    public override string Id => "first-client";
    public override string Version => "1.2.0";
    public override Control CreateView(ClientPluginContext context) => new TextBlock();
}

public sealed class SecondClient : ClientPlugin
{
    public override string Id => "second-client";
    public override string Version => "2.3.0";
    public override Control CreateView(ClientPluginContext context) => new TextBlock();
}

public sealed class FirstServer : ServerModule
{
    public override string Id => "first-server";
    public override string Version => "3.4.0";
}

public sealed class SecondServer : ServerModule
{
    public override string Id => "second-server";
    public override string Version => "4.5.0";
}
