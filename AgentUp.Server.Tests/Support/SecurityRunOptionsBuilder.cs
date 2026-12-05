using AgentUp.Server.Features.Security.Models;

namespace AgentUp.Server.Tests.Support;

/// <summary>
/// Builds a <see cref="SecurityRunOptions"/> from the per-call defaults every tool documents,
/// so a test states only the researcher choice it is actually about.
/// </summary>
/// <remarks>
/// This exists so no test constructs <see cref="SecurityRunOptions"/> positionally.
/// </remarks>
internal sealed class SecurityRunOptionsBuilder
{
    private string? _extensions;
    private string? _formPath;
    private string? _userField;
    private string? _passField;
    private string? _failureText;
    private string? _username;
    private bool _deep;

    public SecurityRunOptionsBuilder WithExtensions(string extensions)
    {
        _extensions = extensions;
        return this;
    }

    public SecurityRunOptionsBuilder PostingTo(string formPath)
    {
        _formPath = formPath;
        return this;
    }

    public SecurityRunOptionsBuilder WithFields(string userField, string passField)
    {
        _userField = userField;
        _passField = passField;
        return this;
    }

    public SecurityRunOptionsBuilder FailingWith(string failureText)
    {
        _failureText = failureText;
        return this;
    }

    public SecurityRunOptionsBuilder AsUser(string username)
    {
        _username = username;
        return this;
    }

    public SecurityRunOptionsBuilder Deep()
    {
        _deep = true;
        return this;
    }

    public SecurityRunOptions Build() =>
        new(_extensions, _formPath, _userField, _passField, _failureText, _username, _deep);
}
