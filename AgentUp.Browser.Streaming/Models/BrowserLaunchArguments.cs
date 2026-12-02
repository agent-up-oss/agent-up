namespace AgentUp.Browser.Streaming.Models;

/// <summary>
/// The Chromium switches one workspace's headless browser starts with. A workspace whose owner
/// names an egress proxy sends every request through it, loopback included, so the proxy alone
/// decides what that browser can reach; a workspace without one keeps the default network.
/// </summary>
public static class BrowserLaunchArguments
{
    private static readonly string[] Base =
    [
        "--no-sandbox",
        "--disable-setuid-sandbox",
        "--disable-dev-shm-usage",
        "--disable-gpu"
    ];

    public static string[] Build(string? proxyServer)
    {
        if (string.IsNullOrWhiteSpace(proxyServer))
            return [.. Base];
        return
        [
            .. Base,
            $"--proxy-server={proxyServer}",
            // Chromium bypasses a proxy for loopback by default; removing that keeps the
            // workspace's own ports behind the same fence as everything else.
            "--proxy-bypass-list=<-loopback>",
            // WebRTC may otherwise open UDP around an HTTP proxy.
            "--force-webrtc-ip-handling-policy=disable_non_proxied_udp",
            "--dns-prefetch-disable"
        ];
    }
}
