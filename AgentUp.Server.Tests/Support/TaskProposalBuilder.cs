using AgentUp.Server.Features.Agents.Models;

namespace AgentUp.Server.Tests.Support;

internal sealed class TaskProposalBuilder
{
    private string _number = "42";
    private string _url = "https://example.test/42";
    private string _branch = "feature";
    private string _baseBranch = "main";
    private int _revision = 1;
    private string? _head;

    public TaskProposalBuilder Numbered(string value) { _number = value; return this; }
    public TaskProposalBuilder At(string value) { _url = value; return this; }
    public TaskProposalBuilder From(string value) { _branch = value; return this; }
    public TaskProposalBuilder Against(string value) { _baseBranch = value; return this; }
    public TaskProposalBuilder Revision(int value) { _revision = value; return this; }
    public TaskProposalBuilder Head(string value) { _head = value; return this; }

    public TaskProposal Build() => new(_number, _url, _branch, _baseBranch, _revision, _head);
}
