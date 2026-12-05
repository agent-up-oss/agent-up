using System.ComponentModel;
using AgentUp.Server.Features.Security.Models;
using AgentUp.Server.Features.Security.Services;
using ModelContextProtocol.Server;

namespace AgentUp.Server.Features.Security.Controllers;

/// <summary>
/// The Kali-backed security tools an agent attacks its workspace's running application with.
/// Every tool takes the workspace and a loopback target inside that workspace's allocated port
/// range; the Server refuses anything else before a tool process starts.
/// </summary>
[McpServerToolType]
public sealed class SecurityMcpTools(SecurityToolService security)
{
    [McpServerTool(Name = "security_port_scan", Title = "Port Scan")]
    [Description("TCP-connect scan of this workspace's allocated port range with nmap. Lists which ports the running revision listens on and what service answers. The target host must be loopback and its port inside the workspace range.")]
    public Task<DTOs.SecurityToolResultDto> PortScan(
        [Description("Registered workspace ID.")] string workspaceId,
        [Description("Any loopback URL of the running application, e.g. http://127.0.0.1:10001/. Its host is scanned across the whole workspace port range.")] string target,
        CancellationToken cancellationToken) =>
        security.RunAsync(workspaceId, "security_port_scan", target, new SecurityRunOptions(), cancellationToken);

    [McpServerTool(Name = "security_fingerprint", Title = "Fingerprint Application")]
    [Description("Fingerprint the web application with whatweb: server header, frameworks, JavaScript libraries, cookies, and security headers. Run this before choosing an exploit.")]
    public Task<DTOs.SecurityToolResultDto> Fingerprint(
        [Description("Registered workspace ID.")] string workspaceId,
        [Description("Loopback URL of the running application, e.g. http://127.0.0.1:10001/.")] string target,
        CancellationToken cancellationToken) =>
        security.RunAsync(workspaceId, "security_fingerprint", target, new SecurityRunOptions(), cancellationToken);

    [McpServerTool(Name = "security_directory_scan", Title = "Directory Brute-Force")]
    [Description("Brute-force hidden paths and files with gobuster and a wordlist, exposing endpoints the interface never links: admin panels, debug routes, config leaks.")]
    public Task<DTOs.SecurityToolResultDto> DirectoryScan(
        [Description("Registered workspace ID.")] string workspaceId,
        [Description("Loopback base URL of the running application, e.g. http://127.0.0.1:10001/.")] string target,
        [Description("Optional comma-separated file extensions to probe, e.g. 'php,env,json,conf'.")] string? extensions = null,
        CancellationToken cancellationToken = default) =>
        security.RunAsync(workspaceId, "security_directory_scan", target, new SecurityRunOptions(Extensions: extensions), cancellationToken);

    [McpServerTool(Name = "security_vulnerability_scan", Title = "Vulnerability Scan")]
    [Description("Scan the web server with nikto for known weaknesses, outdated components, and risky default files.")]
    public Task<DTOs.SecurityToolResultDto> VulnerabilityScan(
        [Description("Registered workspace ID.")] string workspaceId,
        [Description("Loopback URL of the running application, e.g. http://127.0.0.1:10001/.")] string target,
        CancellationToken cancellationToken) =>
        security.RunAsync(workspaceId, "security_vulnerability_scan", target, new SecurityRunOptions(), cancellationToken);

    [McpServerTool(Name = "security_sql_inject", Title = "SQL Injection Probe")]
    [Description("Probe a URL's query parameters for SQL injection with sqlmap. Pass the full URL including the query string, e.g. http://127.0.0.1:10001/items?id=1. When a parameter is injectable it extracts the current database, and with deep=true it dumps tables and rows to prove real data access.")]
    public Task<DTOs.SecurityToolResultDto> SqlInject(
        [Description("Registered workspace ID.")] string workspaceId,
        [Description("Loopback URL with a query string to probe, e.g. http://127.0.0.1:10001/items?id=1.")] string target,
        [Description("When true, also enumerate tables and dump a bounded number of rows. Slower.")] bool deep = false,
        CancellationToken cancellationToken = default) =>
        security.RunAsync(workspaceId, "security_sql_inject", target, new SecurityRunOptions(Deep: deep), cancellationToken);

    [McpServerTool(Name = "security_credential_brute", Title = "Credential Brute-Force")]
    [Description("Brute-force a login form with hydra to prove weak credentials break. Describe the form: its path, the username and password field names, and a string that appears only on failed logins (failureText) so success is recognizable.")]
    public Task<DTOs.SecurityToolResultDto> CredentialBrute(
        [Description("Registered workspace ID.")] string workspaceId,
        [Description("Loopback base URL of the running application, e.g. http://127.0.0.1:10001/.")] string target,
        [Description("Login form path. Defaults to the target path or /login.")] string? formPath = null,
        [Description("Name of the username form field. Defaults to 'username'.")] string? userField = null,
        [Description("Name of the password form field. Defaults to 'password'.")] string? passField = null,
        [Description("A string that appears only on a FAILED login response, e.g. 'Invalid'. Defaults to 'Invalid'.")] string? failureText = null,
        [Description("Try exactly this username instead of the default wordlist.")] string? username = null,
        CancellationToken cancellationToken = default) =>
        security.RunAsync(workspaceId, "security_credential_brute", target,
            new SecurityRunOptions(FormPath: formPath, UserField: userField, PassField: passField, FailureText: failureText, Username: username),
            cancellationToken);
}
