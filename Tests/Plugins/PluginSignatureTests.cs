using NUnit.Framework;
using Q.Sock.Core.Plugins;

namespace Q.Sock.Tests.Plugins;

[TestFixture]
[Category("Security")]
internal sealed class PluginSignatureTests : PluginTestBase
{
    [Test]
    public async Task TamperedManifestTitleIsRejected()
    {
        var title = Package.Title;
        Package.Title += " подмена";
        await Trust.Trust(Server, Package);

        await Invalid(() => Loader.Load(Server, Package, Bytes));
        Package.Title = title;
    }

    [Test]
    public async Task TamperedAssetBytesAreRejected()
    {
        await Trust.Trust(Server, Package);
        var altered = Bytes.ToArray();
        altered[^1] ^= 1;

        await Invalid(() => Loader.Load(Server, Package, altered));
    }

    [Test]
    public async Task MissingSignatureIsRejected()
    {
        await Trust.Trust(Server, Package);
        var signature = Package.Signature;
        Package.Signature = "";

        await Invalid(() => Loader.Load(Server, Package, Bytes));
        Package.Signature = signature;
    }
}
