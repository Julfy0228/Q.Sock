using System.Security.Cryptography;
using NUnit.Framework;
using Q.Sock.Core.Plugins;

namespace Q.Sock.Tests.Core;

[TestFixture]
[Category("Security")]
internal sealed class PluginSecurityTests
{
    [Test]
    public void CorrectlySignedPackageIsAccepted()
    {
        using var publisher = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var asset = "test data only"u8.ToArray();
        var package = SignedPackage(publisher, asset);

        Assert.That(() => package.Verify(asset), Throws.Nothing,
            "Корректно подписанный пакет должен проходить проверку.");
    }

    [Test]
    public void TamperedAssetIsRejected()
    {
        using var publisher = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var asset = "test data only"u8.ToArray();
        var package = SignedPackage(publisher, asset);

        asset[0] ^= 1;

        Assert.That(
            () => package.Verify(asset),
            Throws.TypeOf<ArgumentException>().Or.TypeOf<System.IO.InvalidDataException>(),
            "Подменённые данные пакета должны отклоняться."
        );
    }

    [Test]
    public void VersionChangeInvalidatesSignature()
    {
        using var publisher = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var asset = "test data only"u8.ToArray();
        var package = SignedPackage(publisher, asset);

        package.Version = "2";

        Assert.That(
            () => package.Verify(asset),
            Throws.TypeOf<ArgumentException>().Or.TypeOf<System.IO.InvalidDataException>(),
            "Изменение версии после подписи должно отклоняться."
        );
    }

    private static PluginPackage SignedPackage(ECDsa publisher, byte[] asset)
    {
        var package = new PluginPackage
        {
            Id = "moodle",
            Version = "1",
            Target = "avalonia",
            AssetUrl = "/modules/test.dll",
            Sha256 = Convert.ToHexString(SHA256.HashData(asset)),
            PublisherKey = Convert.ToBase64String(publisher.ExportSubjectPublicKeyInfo()),
        };
        package.Signature = Convert.ToBase64String(
            publisher.SignData(
                package.SigningPayload(),
                HashAlgorithmName.SHA256,
                DSASignatureFormat.IeeeP1363FixedFieldConcatenation
            )
        );
        return package;
    }
}
