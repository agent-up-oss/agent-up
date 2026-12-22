namespace AgentUp.Sdk.Common;

/// <param name="Package">The attribute in the pinned nixpkgs, and the package's name.</param>
/// <param name="Expression">
/// A parenthesized Nix expression over <c>pkgs</c> that builds the package, for a release the
/// pinned nixpkgs does not carry. Null takes the attribute.
/// </param>
public sealed record NixPackageDeclaration(
    string Package,
    string? NixpkgsRev = null,
    string? NixpkgsSha256 = null,
    string? Expression = null);
