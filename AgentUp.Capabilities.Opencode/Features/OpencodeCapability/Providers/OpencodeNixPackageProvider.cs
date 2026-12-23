namespace AgentUp.Capabilities.Opencode.Features.OpencodeCapability.Providers;

/// <summary>
/// The OpenCode release Agent-Up runs, as a Nix expression over the pinned <c>pkgs</c>. The
/// nixpkgs release branch trails OpenCode by a major version, so the release's own binary is
/// fetched by content hash instead. The baseline builds are used on x64 because the default ones
/// need AVX2.
/// </summary>
public static class OpencodeNixPackageProvider
{
    /// <summary>The npm release of <c>@opencode/cli</c>. The inference script installs the same one.</summary>
    public const string Version = "2.6.7";

    public const string Expression = $$"""
        (let
            version = "{{Version}}";
            release = {
              x86_64-linux = { name = "linux-x64-baseline"; hash = "sha512-Eyx9g0Exkm1EukCL8FWOSwBVfuNxOUHBJz/hsJjizjj+oBD86utXfJ8cs9ucGoJ+vippZe3UfqFSaQS6+39RmA=="; };
              aarch64-linux = { name = "linux-arm64"; hash = "sha512-AorHS/AjYMOe28JI/EWBVpNLf7eQSMpU8sGf8rK8SENixtiKGtYxPRGdwPvNUVtyf+5tuVgiwmmOiZdiS4K1Ug=="; };
              x86_64-darwin = { name = "darwin-x64-baseline"; hash = "sha512-OninPXgdL/9Dl5TYxPAC7LNoG4oyUUycE7+nJnsF3IvO9ahh8ZWfHxdOE8lRdI8X8Ylqmd7YzGg+PZgbXHSPZw=="; };
              aarch64-darwin = { name = "darwin-arm64"; hash = "sha512-mgAUxpX7mVpQRyMUaEFw2/bZI6GiVSr56aCCEShJGHRB+AYIG9bZhj/+v4VCITClBbUVKxu8PV1Q6F2tWAYtHw=="; };
            }.${pkgs.stdenv.hostPlatform.system};
            linux = pkgs.stdenv.hostPlatform.isLinux;
          in pkgs.stdenvNoCC.mkDerivation {
            pname = "opencode";
            inherit version;
            src = pkgs.fetchurl {
              url = "https://registry.npmjs.org/@opencode/cli-${release.name}/-/cli-${release.name}-${version}.tgz";
              hash = release.hash;
            };
            nativeBuildInputs = pkgs.lib.optional linux pkgs.patchelf;
            # The binary carries its program appended to the executable; stripping it removes that.
            dontStrip = true;
            dontPatchELF = true;
            installPhase = "install -Dm755 bin/opencode $out/bin/opencode"
              + pkgs.lib.optionalString linux "\npatchelf --set-interpreter ${pkgs.stdenv.cc.bintools.dynamicLinker} --set-rpath ${pkgs.glibc}/lib $out/bin/opencode";
          })
        """;
}
