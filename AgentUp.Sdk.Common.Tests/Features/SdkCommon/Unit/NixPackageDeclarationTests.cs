namespace AgentUp.Sdk.Common.Tests.Features.SdkCommon.Unit;

[TestFixture]
public sealed class NixPackageDeclarationTests
{
    [Test]
    public void Expression_isAbsentUnlessThePackageIsBuiltFromOne()
    {
        Assert.Multiple(() =>
        {
            Assert.That(new NixPackageDeclaration("git").Expression, Is.Null);
            Assert.That(new NixPackageDeclaration("opencode", Expression: "(pkgs.hello)").Expression, Is.EqualTo("(pkgs.hello)"));
        });
    }
}
