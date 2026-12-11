using System.Net;
using System.Text;
using AgentUp.Capabilities.Github.Features.GithubCapability.Providers;
using AgentUp.Capabilities.Github.Features.GithubCapability.Services;
using AgentUp.Sdk.Forge;

namespace AgentUp.Capabilities.Github.Tests.Features.GithubCapability.Provider;

[TestFixture]
public sealed class GithubApiProviderTests
{
    [Test]
    public async Task ReadIssueAsync_reads_a_closed_issue_by_number_without_an_open_issue_page()
    {
        var handler = Recorded(("GET /repos/acme/widgets/issues/301", """{"id":301,"number":301,"title":"Closed task","state":"closed","body":"done","created_at":"2026-01-01T00:00:00Z","updated_at":"2026-01-01T00:00:00Z","html_url":"https://github.com/acme/widgets/issues/301","milestone":{"number":3}}"""));
        var issue = await new GithubForgeCapability(handler).ReadIssueAsync(Request(), 301);
        Assert.That(issue!.State, Is.EqualTo("closed"));
        Assert.That(issue.MilestoneNumber, Is.EqualTo(3));
        Assert.That(handler.Requests, Is.EqualTo(new[] { "GET /repos/acme/widgets/issues/301" }));
    }

    [Test]
    public async Task ReadIssueAsync_returns_null_for_a_missing_issue()
    {
        Assert.That(await new GithubForgeCapability(Recorded()).ReadIssueAsync(Request(), 301), Is.Null);
    }

    [Test]
    public async Task CloseProposalAsync_closes_the_proposal_without_merging_it()
    {
        var handler = Recorded(("PATCH /repos/acme/widgets/pulls/42", "{}"));
        await new GithubForgeCapability(handler).CloseProposalAsync(Request(), "42");
        Assert.That(handler.Requests, Is.EqualTo(new[] { "PATCH /repos/acme/widgets/pulls/42" }));
        Assert.That(handler.Bodies.Single(), Is.EqualTo("""{"state":"closed"}"""));
    }

    [Test]
    public async Task CloseProposalAsync_surfaces_a_host_refusal()
    {
        await Assert.ThrowsAsync<HttpRequestException>(() => new GithubForgeCapability(Recorded()).CloseProposalAsync(Request(), "42"));
    }

    [Test]
    public async Task ReadAsync_returns_proposal_checks_threads_and_mergeability()
    {
        var handler = Recorded(
            ("GET /repos/acme/widgets/pulls?head=acme:topic&state=open", Pulls),
            ("GET /repos/acme/widgets/commits/abc123/check-runs", Checks),
            ("GET /repos/acme/widgets/pulls/42/comments", Comments),
            ("GET /repos/acme/widgets/pulls/42/reviews?per_page=100", Reviews));
        var snapshot = await new GithubForgeCapability(handler).ReadAsync(Request());

        Assert.Multiple(() =>
        {
            Assert.That(snapshot.Proposal!.Number, Is.EqualTo("42"));
            Assert.That(snapshot.Checks.Single().Conclusion, Is.EqualTo("success"));
            Assert.That(snapshot.Threads.Single().Id, Is.EqualTo("99"));
            Assert.That(snapshot.Mergeability!.Mergeable, Is.True);
        });
    }

    [Test]
    public async Task ReadAsync_returns_empty_when_no_proposal_is_open()
    {
        var snapshot = await new GithubForgeCapability(Recorded(("GET /repos/acme/widgets/pulls?head=acme:topic&state=open", "[]")))
            .ReadAsync(Request());

        Assert.That(snapshot.Proposal, Is.Null);
        Assert.That(snapshot.Checks, Is.Empty);
    }

    [Test]
    public async Task ReadAsync_namesTheAccountTheCredentialActsAs()
    {
        var handler = Recorded(
            ("GET /user", Account),
            ("GET /repos/acme/widgets/pulls?head=acme:topic&state=open", Pulls),
            ("GET /repos/acme/widgets/commits/abc123/check-runs", Checks),
            ("GET /repos/acme/widgets/pulls/42/comments", Comments),
            ("GET /repos/acme/widgets/pulls/42/reviews?per_page=100", Reviews));

        var snapshot = await new GithubForgeCapability(handler).ReadAsync(Request());

        Assert.Multiple(() =>
        {
            Assert.That(snapshot.Account!.Login, Is.EqualTo("lucy-aup[bot]"));
            Assert.That(snapshot.Account.DisplayName, Is.EqualTo("Lucy"));
            Assert.That(snapshot.Account.IsBot, Is.True);
            Assert.That(snapshot.Account.Url, Is.EqualTo("https://github.com/apps/lucy-aup"));
        });
    }

    [Test]
    public async Task ReadAsync_namesTheAccountEvenWithNoProposalOpen()
    {
        var handler = Recorded(
            ("GET /user", Account),
            ("GET /repos/acme/widgets/pulls?head=acme:topic&state=open", "[]"));

        var snapshot = await new GithubForgeCapability(handler).ReadAsync(Request());

        Assert.That(snapshot.Proposal, Is.Null);
        Assert.That(snapshot.Account!.Login, Is.EqualTo("lucy-aup[bot]"));
    }

    [Test]
    public async Task ReadAsync_fallsBackToTheLoginWhenTheHostNamesNoDisplayName()
    {
        var handler = Recorded(
            ("GET /user", PlainAccount),
            ("GET /repos/acme/widgets/pulls?head=acme:topic&state=open", "[]"));

        var snapshot = await new GithubForgeCapability(handler).ReadAsync(Request());

        Assert.Multiple(() =>
        {
            Assert.That(snapshot.Account!.DisplayName, Is.EqualTo("carla"));
            Assert.That(snapshot.Account.IsBot, Is.False);
            Assert.That(snapshot.Account.Url, Is.EqualTo("https://github.com/carla"));
        });
    }

    [Test]
    public async Task ReadAsync_aHostThatWillNotIdentifyTheTokenStillReturnsTheProposal()
    {
        var handler = Recorded(
            ("GET /repos/acme/widgets/pulls?head=acme:topic&state=open", Pulls),
            ("GET /repos/acme/widgets/commits/abc123/check-runs", Checks),
            ("GET /repos/acme/widgets/pulls/42/comments", Comments),
            ("GET /repos/acme/widgets/pulls/42/reviews?per_page=100", Reviews));

        var snapshot = await new GithubForgeCapability(handler).ReadAsync(Request());

        Assert.That(snapshot.Account, Is.Null);
        Assert.That(snapshot.Proposal!.Number, Is.EqualTo("42"));
    }

    [Test]
    public async Task ReadAsync_keepsOnlyEachReviewersLatestVerdict()
    {
        var handler = Recorded(
            ("GET /user", Account),
            ("GET /repos/acme/widgets/pulls?head=acme:topic&state=open", Pulls),
            ("GET /repos/acme/widgets/commits/abc123/check-runs", Checks),
            ("GET /repos/acme/widgets/pulls/42/comments", Comments),
            ("GET /repos/acme/widgets/pulls/42/reviews?per_page=100", Reviews));

        var snapshot = await new GithubForgeCapability(handler).ReadAsync(Request());

        Assert.Multiple(() =>
        {
            Assert.That(snapshot.Reviews!, Has.Count.EqualTo(2), "one verdict per reviewer, not one per review");
            Assert.That(snapshot.Reviews!.Single(review => review.Login == "hector-aup[bot]").State,
                Is.EqualTo("APPROVED"), "the approval came after the changes were requested");
            Assert.That(snapshot.Reviews!.Single(review => review.Login == "lucy-aup[bot]").State,
                Is.EqualTo("COMMENTED"));
        });
    }

    [Test]
    public async Task ReadAsync_aLaterCommentDoesNotUnseatADecisiveVerdict()
    {
        var handler = Recorded(
            ("GET /user", Account),
            ("GET /repos/acme/widgets/pulls?head=acme:topic&state=open", Pulls),
            ("GET /repos/acme/widgets/commits/abc123/check-runs", Checks),
            ("GET /repos/acme/widgets/pulls/42/comments", Comments),
            ("GET /repos/acme/widgets/pulls/42/reviews?per_page=100", CommentedAfterVerdict));

        var snapshot = await new GithubForgeCapability(handler).ReadAsync(Request());

        // The host leaves an approval or a change request standing when the same reviewer comments
        // again, so taking the newest review outright would clear a slot that still blocks.
        Assert.Multiple(() =>
        {
            Assert.That(snapshot.Reviews!.Single(review => review.Login == "hector-aup[bot]").State,
                Is.EqualTo("APPROVED"), "a comment after approving does not withdraw the approval");
            Assert.That(snapshot.Reviews!.Single(review => review.Login == "lucy-aup[bot]").State,
                Is.EqualTo("CHANGES_REQUESTED"), "a comment after requesting changes still blocks");
        });
    }

    [Test]
    public async Task ReadAsync_aProposalNobodyReviewedCarriesNoVerdicts()
    {
        var handler = Recorded(
            ("GET /repos/acme/widgets/pulls?head=acme:topic&state=open", Pulls),
            ("GET /repos/acme/widgets/commits/abc123/check-runs", Checks),
            ("GET /repos/acme/widgets/pulls/42/comments", Comments),
            ("GET /repos/acme/widgets/pulls/42/reviews?per_page=100", "[]"));

        var snapshot = await new GithubForgeCapability(handler).ReadAsync(Request());

        Assert.That(snapshot.Reviews!, Is.Empty);
    }

    [Test]
    public async Task ReadAsync_skipsAReviewWithNoReviewerAndToleratesMissingStateOrTime()
    {
        var handler = Recorded(
            ("GET /repos/acme/widgets/pulls?head=acme:topic&state=open", Pulls),
            ("GET /repos/acme/widgets/commits/abc123/check-runs", Checks),
            ("GET /repos/acme/widgets/pulls/42/comments", Comments),
            ("GET /repos/acme/widgets/pulls/42/reviews?per_page=100", PartialReviews));

        var snapshot = await new GithubForgeCapability(handler).ReadAsync(Request());
        var reviews = snapshot.Reviews!.OrderBy(review => review.Login).ToArray();

        Assert.Multiple(() =>
        {
            Assert.That(reviews.Select(review => review.Login), Is.EqualTo(new[] { "mia-aup[bot]", "ola-aup[bot]" }),
                "entries without a reviewer login are not verdicts");
            Assert.That(reviews.Select(review => review.State), Is.EqualTo(new[] { "", "" }));
            Assert.That(reviews.Select(review => review.SubmittedAt), Is.All.EqualTo(DateTimeOffset.MinValue));
        });
    }

    [Test]
    public async Task ReadAsync_readsNoVerdictsWhenTheReviewsPayloadIsNotAList()
    {
        var handler = Recorded(
            ("GET /repos/acme/widgets/pulls?head=acme:topic&state=open", Pulls),
            ("GET /repos/acme/widgets/commits/abc123/check-runs", Checks),
            ("GET /repos/acme/widgets/pulls/42/comments", Comments),
            ("GET /repos/acme/widgets/pulls/42/reviews?per_page=100", """{"message":"Not Found"}"""));

        var snapshot = await new GithubForgeCapability(handler).ReadAsync(Request());

        Assert.That(snapshot.Reviews!, Is.Empty);
    }

    [TestCase("[]")]
    [TestCase("""{"name":"No login"}""")]
    [TestCase("""{"login":"  "}""")]
    public async Task ReadAsync_leavesTheAccountUnsetWhenTheHostNamesNoLogin(string user)
    {
        var handler = Recorded(
            ("GET /user", user),
            ("GET /repos/acme/widgets/pulls?head=acme:topic&state=open", "[]"));

        var snapshot = await new GithubForgeCapability(handler).ReadAsync(Request());

        Assert.That(snapshot.Account, Is.Null);
    }

    [Test]
    public async Task ReadAsync_usesTheLoginWhenTheDisplayNameIsBlank()
    {
        var handler = Recorded(
            ("GET /user", """{"login":"dana","name":" ","html_url":"https://github.com/dana"}"""),
            ("GET /repos/acme/widgets/pulls?head=acme:topic&state=open", "[]"));

        var snapshot = await new GithubForgeCapability(handler).ReadAsync(Request());

        Assert.That(snapshot.Account!.DisplayName, Is.EqualTo("dana"));
    }

    [Test]
    public async Task ListAssignedAsync_maps_stable_ids()
    {
        var issues = await new GithubForgeCapability(Recorded(("GET /issues?filter=assigned&state=open&per_page=100", Assigned)))
            .ListAssignedAsync(Request());

        Assert.That(issues.Single().Number, Is.EqualTo(3));
        Assert.That(issues.Single().Id, Is.EqualTo("7"));
    }

    [Test]
    public async Task ListAssignedAsync_returnsEmptyWhenThePayloadIsNotAnArray()
    {
        var issues = await new GithubForgeCapability(Recorded(("GET /issues?filter=assigned&state=open&per_page=100", "{}")))
            .ListAssignedAsync(Request());

        Assert.That(issues, Is.Empty);
    }

    [Test]
    public async Task ListIssuesAsync_takesTheFirstAssigneesLoginWhenAssigneeIsMissing()
    {
        var handler = Recorded(
            ("GET /repos/acme/widgets/issues?state=open&sort=updated&direction=desc&per_page=100", AssigneesOnlyIssues));

        var issues = await new GithubForgeCapability(handler).ListIssuesAsync(Request());

        Assert.That(issues.Single().AssigneeLogin, Is.EqualTo("mia"));
    }

    [Test]
    public async Task ListIssuesAsync_readsTheWorkspacesOwnRepositoryRatherThanWhatIsAssigned()
    {
        var handler = Recorded(
            ("GET /repos/acme/widgets/issues?state=open&sort=updated&direction=desc&per_page=100", RepositoryIssues));

        var issues = await new GithubForgeCapability(handler).ListIssuesAsync(Request());

        Assert.That(issues.Single().Number, Is.EqualTo(3));
        Assert.That(issues.Single().Id, Is.EqualTo("7"));
        Assert.That(issues.Single().AssigneeLogin, Is.EqualTo("bob"));
    }

    [Test]
    public async Task ListIssuesAsync_readsMissingOrNullTextAsEmpty()
    {
        var handler = Recorded(
            ("GET /repos/acme/widgets/issues?state=open&sort=updated&direction=desc&per_page=100", BodilessIssues));

        var issues = await new GithubForgeCapability(handler).ListIssuesAsync(Request());

        Assert.Multiple(() =>
        {
            Assert.That(issues.Select(issue => issue.Body), Is.EqualTo(new[] { "", "" }));
            Assert.That(issues.Select(issue => issue.Title), Is.EqualTo(new[] { "", "Null body" }));
            Assert.That(issues.Select(issue => issue.Url), Is.EqualTo(new[] { "", "https://github.com/acme/widgets/issues/9" }));
        });
    }

    [Test]
    public async Task ListIssuesAsync_readsLabelsAuthorAndHowManyComments()
    {
        var handler = Recorded(
            ("GET /repos/acme/widgets/issues?state=open&sort=updated&direction=desc&per_page=100", """
                [{"id":7,"number":3,"title":"Cart","body":"","created_at":"2026-01-01T00:00:00Z","updated_at":"2026-01-02T00:00:00Z","html_url":"https://github.com/acme/widgets/issues/3",
                  "user":{"login":"mia"},"comments":4,"labels":[{"name":"bug","color":"d73a4a"},{"name":"","color":"000000"},{"name":"ui"},"stray"]}]
                """));

        var issue = (await new GithubForgeCapability(handler).ListIssuesAsync(Request())).Single();

        Assert.Multiple(() =>
        {
            Assert.That(issue.Labels, Is.EqualTo(new[] { new ForgeLabel("bug", "d73a4a"), new ForgeLabel("ui") }));
            Assert.That(issue.Author, Is.EqualTo("mia"));
            Assert.That(issue.Comments, Is.EqualTo(4));
        });
    }

    [Test]
    public async Task ListCommentsAsync_readsTheConversationOldestFirst()
    {
        var handler = Recorded(
            ("GET /repos/acme/widgets/issues/3/comments?per_page=100&page=1", """
                [{"id":11,"user":{"login":"bob"},"body":"On it.","created_at":"2026-01-02T00:00:00Z","html_url":"https://github.com/acme/widgets/issues/3#c11"},
                 {"id":12,"user":null,"created_at":"2026-01-03T00:00:00Z"}]
                """));

        var comments = await new GithubForgeCapability(handler).ListCommentsAsync(Request(), 3);

        Assert.That(comments.Select(comment => (comment.Id, comment.Author, comment.Body, comment.Url)), Is.EqualTo(new[]
        {
            ("11", "bob", "On it.", "https://github.com/acme/widgets/issues/3#c11"),
            ("12", "", "", ""),
        }));
    }

    [Test]
    public async Task ListCommentsAsync_readsEveryPageSoTheNewestCommentIsKept()
    {
        var full = "[" + string.Join(",", Enumerable.Range(1, 100).Select(id =>
            $"{{\"id\":{id},\"user\":{{\"login\":\"bob\"}},\"body\":\"c{id}\",\"created_at\":\"2026-01-01T00:00:00Z\"}}")) + "]";
        var handler = Recorded(
            ("GET /repos/acme/widgets/issues/3/comments?per_page=100&page=1", full),
            ("GET /repos/acme/widgets/issues/3/comments?per_page=100&page=2", """
                [{"id":101,"user":{"login":"mia"},"body":"newest","created_at":"2026-01-02T00:00:00Z"}]
                """));

        var comments = await new GithubForgeCapability(handler).ListCommentsAsync(Request(), 3);

        Assert.That((comments.Count, comments[^1].Body), Is.EqualTo((101, "newest")));
    }

    [Test]
    public async Task ListCommentsAsync_returnsEmptyWhenThePayloadIsNotAnArray()
    {
        var handler = Recorded(("GET /repos/acme/widgets/issues/3/comments?per_page=100&page=1", "{}"));

        Assert.That(await new GithubForgeCapability(handler).ListCommentsAsync(Request(), 3), Is.Empty);
    }

    [Test]
    public async Task ListIssuesAsync_leavesOutPullRequests()
    {
        var handler = Recorded(
            ("GET /repos/acme/widgets/issues?state=open&sort=updated&direction=desc&per_page=100", RepositoryIssues));

        var issues = await new GithubForgeCapability(handler).ListIssuesAsync(Request());

        Assert.That(issues.Select(issue => issue.Number), Has.None.EqualTo(5));
    }

    [Test]
    public async Task ListIssuesAsync_returnsEmptyWhenThePayloadIsNotAnArray()
    {
        var handler = Recorded(
            ("GET /repos/acme/widgets/issues?state=open&sort=updated&direction=desc&per_page=100", "{}"));

        var issues = await new GithubForgeCapability(handler).ListIssuesAsync(Request());

        Assert.That(issues, Is.Empty);
    }

    [Test]
    public async Task ReadAsync_skipsChecksWhenTheHeadShaIsMissing()
    {
        const string pulls = """
            [{"id":1,"number":42,"title":"Topic","html_url":"https://github.com/acme/widgets/pull/42","state":"open","mergeable":true,"mergeable_state":"clean","head":{"ref":"topic","sha":""},"base":{"ref":"main"}}]
            """;
        var handler = Recorded(
            ("GET /repos/acme/widgets/pulls?head=acme:topic&state=open", pulls),
            ("GET /repos/acme/widgets/pulls/42/comments", "{}"),
            ("GET /repos/acme/widgets/pulls/42/reviews?per_page=100", "{}"));
        var snapshot = await new GithubForgeCapability(handler).ReadAsync(Request());

        Assert.That(snapshot.Checks, Is.Empty);
        Assert.That(snapshot.Threads, Is.Empty);
        Assert.That(handler.Requests, Has.None.Contains("check-runs"));
    }

    [Test]
    public async Task ReadAsync_returnsEmptyChecksWhenCheckRunsAreMissing()
    {
        var handler = Recorded(
            ("GET /repos/acme/widgets/pulls?head=acme:topic&state=open", Pulls),
            ("GET /repos/acme/widgets/commits/abc123/check-runs", "{}"),
            ("GET /repos/acme/widgets/pulls/42/comments", "[]"),
            ("GET /repos/acme/widgets/pulls/42/reviews?per_page=100", "[]"));
        var snapshot = await new GithubForgeCapability(handler).ReadAsync(Request());

        Assert.That(snapshot.Checks, Is.Empty);
        Assert.That(snapshot.Threads, Is.Empty);
    }

    [Test]
    public async Task OpenProposalAsync_posts_the_recorded_pull()
    {
        var proposal = await new GithubForgeCapability(Recorded(("POST /repos/acme/widgets/pulls", Opened)))
            .OpenProposalAsync(Request(), new ForgeOpenProposalCommand("Title", "Body", "topic", "main"));

        Assert.That(proposal.Number, Is.EqualTo("42"));
        Assert.That(proposal.Url, Does.Contain("pull/42"));
    }

    [Test]
    public async Task UpdateRefAsync_refuses_a_protected_ref_without_calling_the_host()
    {
        var handler = Recorded();

        var error = await Assert.ThrowsAsync<ForgeProtectedRefException>(() =>
            new GithubForgeCapability(handler).UpdateRefAsync(Request(), new ForgeUpdateRefCommand("main", "abc")));
        Assert.That(error!.Ref, Is.EqualTo("main"));
        Assert.That(handler.Requests, Is.Empty);
    }

    [Test]
    public async Task UpdateRefAsync_patches_an_unprotected_ref()
    {
        var handler = Recorded(("PATCH /repos/acme/widgets/git/refs/heads/topic", "{}"));

        await new GithubForgeCapability(handler).UpdateRefAsync(Request(), new ForgeUpdateRefCommand("topic", "abc"));

        Assert.That(handler.Requests.Single(), Does.Contain("PATCH /repos/acme/widgets/git/refs/heads/topic"));
    }

    [Test]
    public async Task CommentAsync_posts_to_the_issue()
    {
        var handler = Recorded(("POST /repos/acme/widgets/issues/42/comments", "{}"));

        await new GithubForgeCapability(handler).CommentAsync(Request(), new ForgeCommentCommand("42", "noted"));

        Assert.That(handler.Requests.Single(), Does.Contain("issues/42/comments"));
    }

    [Test]
    public async Task CreateClient_uses_the_configured_api_base_url()
    {
        var host = GithubHostConfigurationProvider.From("https://ghe.example.test/api/v3", null, null);
        var handler = Recorded(("GET /api/v3/repos/acme/widgets/pulls?head=acme:topic&state=open", "[]"));

        await new GithubForgeCapability(handler, host).ReadAsync(Request());

        // ReadAsync asks the host who the credential is before it looks for a proposal, so this
        // route makes more than one request. Every one of them has to go to the configured host.
        Assert.That(handler.Uris, Is.Not.Empty);
        Assert.That(handler.Uris, Is.All.StartWith("https://ghe.example.test/api/v3/"));
    }

    [Test]
    public void HostConfiguration_overrides_each_endpoint_independently()
    {
        var host = GithubHostConfigurationProvider.From(
            "https://ghe.example.test/api/v3",
            "https://ghe.example.test/login/oauth/authorize",
            "https://ghe.example.test/login/oauth/access_token");

        Assert.That(host.ApiBaseUrl, Is.EqualTo("https://ghe.example.test/api/v3/"));
        Assert.That(host.OAuthAuthorizeUrl, Is.EqualTo("https://ghe.example.test/login/oauth/authorize"));
        Assert.That(host.OAuthTokenUrl, Is.EqualTo("https://ghe.example.test/login/oauth/access_token"));
    }

    [Test]
    public void HostConfiguration_treatsBlankOverridesAsGithubDotComDefaults()
    {
        var host = GithubHostConfigurationProvider.From("  ", "  ", "  ");

        Assert.That(host.ApiBaseUrl, Is.EqualTo(GithubHostConfigurationProvider.DefaultApiBaseUrl));
        Assert.That(host.OAuthAuthorizeUrl, Is.EqualTo(GithubHostConfigurationProvider.DefaultAuthorizeUrl));
        Assert.That(host.OAuthTokenUrl, Is.EqualTo(GithubHostConfigurationProvider.DefaultTokenUrl));
    }

    [Test]
    public void ApiBaseFromEndpoint_mapsGithubDotComToThePublicApiAndEnterpriseToApiV3()
    {
        Assert.Multiple(() =>
        {
            Assert.That(GithubHostConfigurationProvider.ApiBaseFromEndpoint("https://github.com"), Is.EqualTo("https://api.github.com/"));
            Assert.That(GithubHostConfigurationProvider.ApiBaseFromEndpoint("https://www.github.com"), Is.EqualTo("https://api.github.com/"));
            Assert.That(GithubHostConfigurationProvider.ApiBaseFromEndpoint("https://ghe.example.test"), Is.EqualTo("https://ghe.example.test/api/v3/"));
            Assert.That(GithubHostConfigurationProvider.ApiBaseFromEndpoint("https://ghe.example.test/api/v3"), Is.EqualTo("https://ghe.example.test/api/v3/"));
        });
    }

    [Test]
    public void HostConfiguration_Read_returnsTheConfiguredEndpoints()
    {
        var previousApi = Environment.GetEnvironmentVariable("AGENTUP_GITHUB_API_URL");
        var previousAuthorize = Environment.GetEnvironmentVariable("AGENTUP_GITHUB_AUTHORIZE_URL");
        var previousToken = Environment.GetEnvironmentVariable("AGENTUP_GITHUB_TOKEN_URL");
        try
        {
            Environment.SetEnvironmentVariable("AGENTUP_GITHUB_API_URL", "https://ghe.example.test/api/v3");
            Environment.SetEnvironmentVariable("AGENTUP_GITHUB_AUTHORIZE_URL", "https://ghe.example.test/login/oauth/authorize");
            Environment.SetEnvironmentVariable("AGENTUP_GITHUB_TOKEN_URL", "https://ghe.example.test/login/oauth/access_token");

            var host = new GithubHostConfigurationProvider().Read();

            Assert.That(host.ApiBaseUrl, Is.EqualTo("https://ghe.example.test/api/v3/"));
            Assert.That(host.OAuthAuthorizeUrl, Is.EqualTo("https://ghe.example.test/login/oauth/authorize"));
            Assert.That(host.OAuthTokenUrl, Is.EqualTo("https://ghe.example.test/login/oauth/access_token"));
        }
        finally
        {
            Environment.SetEnvironmentVariable("AGENTUP_GITHUB_API_URL", previousApi);
            Environment.SetEnvironmentVariable("AGENTUP_GITHUB_AUTHORIZE_URL", previousAuthorize);
            Environment.SetEnvironmentVariable("AGENTUP_GITHUB_TOKEN_URL", previousToken);
        }
    }

    [Test]
    public void HandlerConstructor_usesOneResolvedHostForApiAndOAuth()
    {
        var previousApi = Environment.GetEnvironmentVariable("AGENTUP_GITHUB_API_URL");
        var previousAuthorize = Environment.GetEnvironmentVariable("AGENTUP_GITHUB_AUTHORIZE_URL");
        var previousToken = Environment.GetEnvironmentVariable("AGENTUP_GITHUB_TOKEN_URL");
        try
        {
            Environment.SetEnvironmentVariable("AGENTUP_GITHUB_API_URL", "https://ghe.example.test/api/v3");
            Environment.SetEnvironmentVariable("AGENTUP_GITHUB_AUTHORIZE_URL", "https://ghe.example.test/login/oauth/authorize");
            Environment.SetEnvironmentVariable("AGENTUP_GITHUB_TOKEN_URL", "https://ghe.example.test/login/oauth/access_token");

            using var handler = new HttpClientHandler();
            var capability = new GithubForgeCapability(handler);

            Assert.That(capability.Host.ApiBaseUrl, Is.EqualTo("https://ghe.example.test/api/v3/"));
            Assert.That(capability.Host.OAuthAuthorizeUrl, Is.EqualTo("https://ghe.example.test/login/oauth/authorize"));
            Assert.That(capability.Host.OAuthTokenUrl, Is.EqualTo("https://ghe.example.test/login/oauth/access_token"));
        }
        finally
        {
            Environment.SetEnvironmentVariable("AGENTUP_GITHUB_API_URL", previousApi);
            Environment.SetEnvironmentVariable("AGENTUP_GITHUB_AUTHORIZE_URL", previousAuthorize);
            Environment.SetEnvironmentVariable("AGENTUP_GITHUB_TOKEN_URL", previousToken);
        }
    }

    [Test]
    public void HostConfiguration_trimsTrailingSlashesOnOAuthUrls()
    {
        var host = GithubHostConfigurationProvider.From(
            "https://ghe.example.test/api/v3/",
            "https://ghe.example.test/login/oauth/authorize/",
            "https://ghe.example.test/login/oauth/access_token/");

        Assert.That(host.ApiBaseUrl, Is.EqualTo("https://ghe.example.test/api/v3/"));
        Assert.That(host.OAuthAuthorizeUrl, Is.EqualTo("https://ghe.example.test/login/oauth/authorize"));
        Assert.That(host.OAuthTokenUrl, Is.EqualTo("https://ghe.example.test/login/oauth/access_token"));
    }

    [Test]
    public async Task SubmitReviewAsync_posts_a_review()
    {
        var handler = Recorded(("POST /repos/acme/widgets/pulls/42/reviews", "{}"));

        await new GithubForgeCapability(handler).SubmitReviewAsync(
            Request(),
            new ForgeSubmitReviewCommand("42", "lgtm", "COMMENT"));

        Assert.That(handler.Requests.Single(), Does.Contain("pulls/42/reviews"));
    }

    [Test]
    public async Task SubmitReviewAsync_postsEachFindingOnTheNewSideOfItsLine()
    {
        var handler = Recorded(("POST /repos/acme/widgets/pulls/42/reviews", "{}"));

        await new GithubForgeCapability(handler).SubmitReviewAsync(Request(), new ForgeSubmitReviewCommand(
            "42", "One thing.", "REQUEST_CHANGES", [new ForgeReviewComment("src/greeting.js", 3, "Keep the comma.")], "abc123"));

        Assert.That(handler.Bodies.Single(), Does.Contain("\"path\":\"src/greeting.js\"").And.Contain("\"line\":3").And.Contain("\"side\":\"RIGHT\"").And.Contain("\"commit_id\":\"abc123\""));
    }

    [Test]
    public async Task AssignIssueAsync_andRequestReviewAsync_nameTheTeamMembersAccount()
    {
        var handler = Recorded(
            ("POST /repos/acme/widgets/issues/3/assignees", "{}"),
            ("POST /repos/acme/widgets/pulls/42/requested_reviewers", "{}"));
        var forge = new GithubForgeCapability(handler);

        await forge.AssignIssueAsync(Request(), 3, "bob");
        await forge.RequestReviewAsync(Request(), "42", "hector");

        Assert.That(handler.Bodies, Is.EqualTo(new[] { """{"assignees":["bob"]}""", """{"reviewers":["hector"]}""" }));
    }

    [Test]
    public async Task ReadAsync_readsALineFindingsLocationAuthorAndTheReviewedCommit()
    {
        const string findings = """
            [{"id":5,"html_url":"https://github.com/acme/widgets/pull/42#discussion_r5","body":"Assert the new headline.","path":"test/page.test.js","line":8,"user":{"login":"hector"}}]
            """;
        const string reviews = """
            [{"id":9,"user":{"login":"hector"},"state":"CHANGES_REQUESTED","submitted_at":"2026-01-02T00:00:00Z","commit_id":"abc123"}]
            """;
        var handler = Recorded(
            ("GET /repos/acme/widgets/pulls?head=acme:topic&state=open", Pulls),
            ("GET /repos/acme/widgets/commits/abc123/check-runs", Checks),
            ("GET /repos/acme/widgets/pulls/42/comments", findings),
            ("GET /repos/acme/widgets/pulls/42/reviews?per_page=100", reviews));
        var snapshot = await new GithubForgeCapability(handler).ReadAsync(Request());

        Assert.Multiple(() =>
        {
            Assert.That((snapshot.Threads.Single().Path, snapshot.Threads.Single().Line, snapshot.Threads.Single().Author), Is.EqualTo(("test/page.test.js", 8, "hector")));
            Assert.That(snapshot.Reviews!.Single().CommitId, Is.EqualTo("abc123"));
            Assert.That(snapshot.Proposal!.HeadSha, Is.EqualTo("abc123"));
        });
    }


    [Test]
    public async Task ListRepositoriesAsync_readsTheRepositoriesTheTokenCanSee()
    {
        var handler = Recorded(("GET /user/repos?per_page=100&sort=updated&affiliation=owner,collaborator,organization_member", """
            [{"name":"widgets","owner":{"login":"acme"}},{"name":"store","owner":{"login":"harbor"}}]
            """));

        var repositories = await new GithubForgeCapability(handler).ListRepositoriesAsync("token", "https://github.com");

        Assert.That(repositories.Select(repository => $"{repository.Owner}/{repository.Name}"), Is.EqualTo(new[] { "acme/widgets", "harbor/store" }));
    }

    [Test]
    public async Task ListRepositoriesAsync_talksToTheEndpointUrlNotTheConfiguredHost()
    {
        var handler = Recorded(("GET /api/v3/user/repos?per_page=100&sort=updated&affiliation=owner,collaborator,organization_member", """
            [{"name":"widgets","owner":{"login":"acme"}}]
            """));

        await new GithubForgeCapability(handler).ListRepositoriesAsync("token", "https://ghe.example.test");

        Assert.That(handler.Uris.Single(), Does.StartWith("https://ghe.example.test/api/v3/"));
    }

    [Test]
    public async Task ListPullRequestsAsync_readsRequestedReviewersAndReviews()
    {
        var handler = Recorded(
            ("GET /repos/acme/widgets/pulls?state=open&sort=updated&direction=desc&per_page=100&page=1", """
                [{"id":9,"number":42,"title":"Product cards","html_url":"https://github.com/acme/widgets/pull/42","body":"Ship the cards.","head":{"ref":"feature","sha":"aaa"},"base":{"ref":"main"},"requested_reviewers":[{"login":"hector"}],"user":{"login":"bob"},"labels":[{"name":"ui","color":"0e8a16"}]}]
                """),
            ("GET /repos/acme/widgets/pulls/42/reviews?per_page=100", """
                [{"user":{"login":"lucy"},"state":"APPROVED","submitted_at":"2026-01-02T00:00:00Z"}]
                """));

        var pulls = await new GithubForgeCapability(handler).ListPullRequestsAsync(Request());

        Assert.Multiple(() =>
        {
            Assert.That(pulls.Single().RequestedReviewers, Is.EqualTo(new[] { "hector" }));
            Assert.That(pulls.Single().Reviews.Single().Login, Is.EqualTo("lucy"));
            Assert.That(pulls.Single().Reviews.Single().State, Is.EqualTo("APPROVED"));
            Assert.That(pulls.Single().HeadRef, Is.EqualTo("feature"));
            Assert.That(pulls.Single().BaseRef, Is.EqualTo("main"));
            Assert.That(pulls.Single().HeadSha, Is.EqualTo("aaa"));
            Assert.That(pulls.Single().Body, Is.EqualTo("Ship the cards."));
            Assert.That(pulls.Single().HeadOwner, Is.Null);
            Assert.That((pulls.Single().Author, pulls.Single().Labels!.Single().Name), Is.EqualTo(("bob", "ui")));
            Assert.That(pulls.Single().Comments, Is.Zero, "the pull list carries no comment count");
        });
    }

    [Test]
    public async Task ListPullRequestsAsync_readsTheHeadRepositoryOwnerAndFollowsPages()
    {
        var handler = Recorded(
            ($"GET /repos/acme/widgets/pulls?state=open&sort=updated&direction=desc&per_page=100&page=1", PullPage(1, 100)),
            ($"GET /repos/acme/widgets/pulls?state=open&sort=updated&direction=desc&per_page=100&page=2", """
                [{"id":101,"number":101,"title":"Forked","html_url":"https://github.com/acme/widgets/pull/101","head":{"ref":"topic","sha":"bbb","repo":{"owner":{"login":"harbor"}}},"base":{"ref":"main"}}]
                """));

        var pulls = await new GithubForgeCapability(handler).ListPullRequestsAsync(Request());

        Assert.Multiple(() =>
        {
            Assert.That(pulls, Has.Count.EqualTo(101));
            Assert.That(pulls[^1].HeadOwner, Is.EqualTo("harbor"));
            Assert.That(handler.Requests.Count(key => key.Contains("/pulls?", StringComparison.Ordinal)), Is.EqualTo(2));
        });
    }

    [Test]
    public async Task ReadTokenAccessAsync_refusesAClassicTokenWithoutRepoScope()
    {
        var handler = Recorded(("GET /user", """{"login":"dana"}"""));
        handler.Scope = "read:user";

        var access = await new GithubForgeCapability(handler).ReadTokenAccessAsync("token", "https://github.com");

        Assert.Multiple(() =>
        {
            Assert.That(access.CanReadPullRequests, Is.False);
            Assert.That(access.Detail, Does.Contain("repo scope"));
        });
    }

    [Test]
    public async Task ReadTokenAccessAsync_probesPullRequestsWhenTheTokenHasNoScopeHeader()
    {
        var handler = Recorded(
            ("GET /user", """{"login":"dana"}"""),
            ("GET /user/repos?per_page=1&affiliation=owner,collaborator,organization_member", """[{"name":"widgets","owner":{"login":"acme"}}]"""),
            ("GET /repos/acme/widgets/pulls?state=open&per_page=1", "[]"));

        var access = await new GithubForgeCapability(handler).ReadTokenAccessAsync("token", "https://github.com");

        Assert.Multiple(() =>
        {
            Assert.That(access.CanListRepositories, Is.True);
            Assert.That(access.CanReadPullRequests, Is.True);
        });
    }

    [Test]
    public async Task ReadTokenAccessAsync_refusesATokenTheHostWillNotAccept()
    {
        var handler = Recorded();
        handler.Statuses["GET /user"] = HttpStatusCode.Unauthorized;

        var access = await new GithubForgeCapability(handler).ReadTokenAccessAsync("token", "https://github.com");

        Assert.Multiple(() =>
        {
            Assert.That(access.CanListRepositories, Is.False);
            Assert.That(access.CanReadPullRequests, Is.False);
            Assert.That(access.Detail, Does.Contain("refused"));
        });
    }

    [Test]
    public async Task ReadTokenAccessAsync_refusesATokenThatCannotListRepositories()
    {
        var handler = Recorded(("GET /user", """{"login":"dana"}"""));
        handler.Statuses["GET /user/repos?per_page=1&affiliation=owner,collaborator,organization_member"] = HttpStatusCode.Forbidden;

        var access = await new GithubForgeCapability(handler).ReadTokenAccessAsync("token", "https://github.com");

        Assert.That(access.CanListRepositories, Is.False);
        Assert.That(access.Detail, Does.Contain("list repositories"));
    }

    [Test]
    public async Task ReadTokenAccessAsync_acceptsATokenWithNoRepositoriesYet()
    {
        var handler = Recorded(
            ("GET /user", """{"login":"dana"}"""),
            ("GET /user/repos?per_page=1&affiliation=owner,collaborator,organization_member", "[]"));

        var access = await new GithubForgeCapability(handler).ReadTokenAccessAsync("token", "https://github.com");

        Assert.That(access.CanListRepositories, Is.True);
        Assert.That(access.CanReadPullRequests, Is.True);
    }

    [Test]
    public async Task ReadTokenAccessAsync_refusesATokenThatCannotReadPullRequests()
    {
        var handler = Recorded(
            ("GET /user", """{"login":"dana"}"""),
            ("GET /user/repos?per_page=1&affiliation=owner,collaborator,organization_member", """[{"name":"widgets","owner":{"login":"acme"}}]"""));
        handler.Statuses["GET /repos/acme/widgets/pulls?state=open&per_page=1"] = HttpStatusCode.Forbidden;

        var access = await new GithubForgeCapability(handler).ReadTokenAccessAsync("token", "https://github.com");

        Assert.That(access.CanReadPullRequests, Is.False);
        Assert.That(access.Detail, Does.Contain("pull requests"));
    }

    [Test]
    public async Task ListPullRequestsAsync_returnsEmptyWhenThePayloadIsNotAnArray()
    {
        var pulls = await new GithubForgeCapability(Recorded(
                ("GET /repos/acme/widgets/pulls?state=open&sort=updated&direction=desc&per_page=100&page=1", "{}")))
            .ListPullRequestsAsync(Request());

        Assert.That(pulls, Is.Empty);
    }

    [Test]
    public async Task ListPullRequestsAsync_returnsEmptyWhenThePageIsEmpty()
    {
        var pulls = await new GithubForgeCapability(Recorded(
                ("GET /repos/acme/widgets/pulls?state=open&sort=updated&direction=desc&per_page=100&page=1", "[]")))
            .ListPullRequestsAsync(Request());

        Assert.That(pulls, Is.Empty);
    }

    [Test]
    public async Task ListPullRequestsAsync_keepsAPullWhenItsReviewsCannotBeRead()
    {
        var handler = Recorded(
            ("GET /repos/acme/widgets/pulls?state=open&sort=updated&direction=desc&per_page=100&page=1", """
                [{"id":9,"number":42,"title":"Product cards","html_url":"https://github.com/acme/widgets/pull/42"}]
                """));
        handler.Statuses["GET /repos/acme/widgets/pulls/42/reviews?per_page=100"] = HttpStatusCode.InternalServerError;

        var pulls = await new GithubForgeCapability(handler).ListPullRequestsAsync(Request());

        Assert.That(pulls.Single().Title, Is.EqualTo("Product cards"));
        Assert.That(pulls.Single().Reviews, Is.Empty);
    }

    [Test]
    public async Task ListRepositoriesAsync_returnsEmptyWhenThePayloadIsNotAnArray()
    {
        var repositories = await new GithubForgeCapability(Recorded(
                ("GET /user/repos?per_page=100&sort=updated&affiliation=owner,collaborator,organization_member", "{}")))
            .ListRepositoriesAsync("token", "https://github.com");

        Assert.That(repositories, Is.Empty);
    }

    [Test]
    public async Task ListEpicsAsync_isEmptyWhenMilestonesAreNotAnArray()
    {
        var epics = await new GithubForgeCapability(Recorded(
            ("GET /repos/acme/widgets/milestones?state=open&per_page=100", "{}")))
            .ListEpicsAsync(Request());

        Assert.That(epics, Is.Empty);
    }

    [Test]
    public async Task ListEpicsAsync_mapsOpenMilestones()
    {
        var epics = await new GithubForgeCapability(Recorded(
            ("GET /repos/acme/widgets/milestones?state=open&per_page=100", Milestones)))
            .ListEpicsAsync(Request());

        Assert.Multiple(() =>
        {
            Assert.That(epics.Single().Number, Is.EqualTo(3));
            Assert.That(epics.Single().Title, Is.EqualTo("Checkout"));
            Assert.That(epics.Single().Kind, Is.EqualTo("milestone"));
            Assert.That(epics.Single().OpenTickets, Is.EqualTo(2));
        });
    }

    [Test]
    public async Task ListEpicTicketsAsync_readsIssuesOnThatMilestone()
    {
        var tickets = await new GithubForgeCapability(Recorded(
            ("GET /repos/acme/widgets/issues?milestone=3&state=all&per_page=100", RepositoryIssues)))
            .ListEpicTicketsAsync(Request(), 3);

        Assert.Multiple(() =>
        {
            Assert.That(tickets.Single().Number, Is.EqualTo(3));
            Assert.That(tickets.Single().State, Is.EqualTo("open"));
        });
    }

    [Test]
    public async Task CreateIssueAsync_postsTheTitleOntoTheMilestone()
    {
        var handler = Recorded(("POST /repos/acme/widgets/issues", CreatedIssue));

        var created = await new GithubForgeCapability(handler).CreateIssueAsync(
            Request(),
            new ForgeCreateIssueCommand("Follow-up", "Do the rest.", 3));

        Assert.Multiple(() =>
        {
            Assert.That(created!.Number, Is.EqualTo(11));
            Assert.That(handler.Bodies.Single(), Does.Contain("\"milestone\":3"));
            Assert.That(handler.Bodies.Single(), Does.Contain("Follow-up"));
        });
    }

    [Test]
    public async Task ListMergedPullRequestsAsync_keepsOnlyPullsThatHaveMerged()
    {
        var pulls = await new GithubForgeCapability(Recorded(
            ("GET /repos/acme/widgets/pulls?state=closed&sort=updated&direction=desc&per_page=100&page=1", ClosedPulls)))
            .ListMergedPullRequestsAsync(Request());

        Assert.Multiple(() =>
        {
            Assert.That(pulls.Single().Number, Is.EqualTo(9));
            Assert.That(pulls.Single().HeadRef, Is.EqualTo("agent-up/issue-3"));
            Assert.That(pulls.Single().MilestoneNumber, Is.EqualTo(3));
        });
    }

    private static RecordedHandler Recorded() => Recorded(Array.Empty<(string Key, string Body)>());

    private static ForgeRequest Request() => new("token", "acme", "widgets", "topic");

    private static string PullPage(int start, int count) =>
        "[" + string.Join(",", Enumerable.Range(start, count).Select(number =>
            $$"""{"id":{{number}},"number":{{number}},"title":"p{{number}}","html_url":"https://github.com/acme/widgets/pull/{{number}}"}""")) + "]";

    private static RecordedHandler Recorded(params (string Key, string Body)[] responses)
        => new(responses.ToDictionary(pair => pair.Key, pair => pair.Body, StringComparer.Ordinal));

    private sealed class RecordedHandler(IReadOnlyDictionary<string, string> responses) : HttpMessageHandler
    {
        public List<string> Requests { get; } = [];
        public List<string> Uris { get; } = [];
        public List<string> Bodies { get; } = [];
        public string? Scope { get; set; }

        public Dictionary<string, HttpStatusCode> Statuses { get; } = new(StringComparer.Ordinal);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (request.Content is not null)
                Bodies.Add(await request.Content.ReadAsStringAsync(cancellationToken));
            var path = request.RequestUri is null
                ? ""
                : request.RequestUri.PathAndQuery.TrimStart('/');
            var key = $"{request.Method.Method} /{path}";
            Requests.Add(key);
            if (request.RequestUri is not null)
                Uris.Add(request.RequestUri.ToString());
            var status = Statuses.TryGetValue(key, out var named)
                ? named
                : responses.ContainsKey(key) ? HttpStatusCode.OK : HttpStatusCode.NotFound;
            responses.TryGetValue(key, out var body);
            var message = new HttpResponseMessage(status)
            {
                Content = new StringContent(body ?? "", Encoding.UTF8, "application/json"),
            };
            if (Scope is not null)
                message.Headers.TryAddWithoutValidation("X-OAuth-Scopes", Scope);
            return message;
        }
    }

    private const string Pulls = """
        [{"id":1,"number":42,"title":"Topic","html_url":"https://github.com/acme/widgets/pull/42","state":"open","mergeable":true,"mergeable_state":"clean","head":{"ref":"topic","sha":"abc123"},"base":{"ref":"main"}}]
        """;

    private const string Checks = """
        {"check_runs":[{"name":"ci","status":"completed","conclusion":"success","html_url":"https://github.com/acme/widgets/runs/1"}]}
        """;

    private const string Comments = """
        [{"id":99,"html_url":"https://github.com/acme/widgets/pull/42#discussion_r99","body":"please fix"}]
        """;

    private const string Reviews = """
        [{"user":{"login":"hector-aup[bot]"},"state":"CHANGES_REQUESTED","submitted_at":"2026-09-22T06:00:00Z"},
         {"user":{"login":"hector-aup[bot]"},"state":"APPROVED","submitted_at":"2026-09-22T07:00:00Z"},
         {"user":{"login":"lucy-aup[bot]"},"state":"COMMENTED","submitted_at":"2026-09-22T07:30:00Z"}]
        """;

    /// <summary>Each reviewer leaves a decisive verdict and then comments again afterwards.</summary>
    private const string CommentedAfterVerdict = """
        [{"user":{"login":"hector-aup[bot]"},"state":"APPROVED","submitted_at":"2026-09-22T06:00:00Z"},
         {"user":{"login":"hector-aup[bot]"},"state":"COMMENTED","submitted_at":"2026-09-22T08:00:00Z"},
         {"user":{"login":"lucy-aup[bot]"},"state":"CHANGES_REQUESTED","submitted_at":"2026-09-22T06:30:00Z"},
         {"user":{"login":"lucy-aup[bot]"},"state":"COMMENTED","submitted_at":"2026-09-22T08:30:00Z"}]
        """;

    /// <summary>Reviews with no user, a user that is not an object, a user with no login, and two reviewers with neither state nor a usable time.</summary>
    private const string PartialReviews = """
        [{"user":null,"state":"APPROVED","submitted_at":"2026-09-22T06:00:00Z"},
         {"user":"ghost","state":"APPROVED"},
         {"user":{"id":3},"state":"APPROVED"},
         {"state":"APPROVED"},
         {"user":{"login":"mia-aup[bot]"},"state":null},
         {"user":{"login":"ola-aup[bot]"},"submitted_at":null}]
        """;

    private const string Account = """
        {"login":"lucy-aup[bot]","name":"Lucy","type":"Bot","html_url":"https://github.com/apps/lucy-aup"}
        """;

    private const string PlainAccount = """
        {"login":"carla","type":"User"}
        """;

    private const string Assigned = """
        [{"id":7,"number":3,"title":"Assigned","body":"do it","created_at":"2026-01-01T00:00:00Z","updated_at":"2026-01-02T00:00:00Z","html_url":"https://github.com/acme/widgets/issues/3"}]
        """;

    private const string AssigneesOnlyIssues = """
        [{"id":7,"number":3,"title":"Assigned","body":"do it","created_at":"2026-01-01T00:00:00Z","updated_at":"2026-01-02T00:00:00Z","html_url":"https://github.com/acme/widgets/issues/3","assignees":[{},{"login":"mia"}]}]
        """;

    // The repository issues route serves pull requests alongside issues; only the second entry
    // here is a real issue, and the first carries the pull_request member that marks it.
    private const string RepositoryIssues = """
        [{"id":9,"number":5,"title":"A proposal","body":"","created_at":"2026-01-03T00:00:00Z","updated_at":"2026-01-04T00:00:00Z","html_url":"https://github.com/acme/widgets/pull/5","pull_request":{"url":"https://api.github.com/repos/acme/widgets/pulls/5"}},
         {"id":7,"number":3,"title":"Restock","body":"do it","created_at":"2026-01-01T00:00:00Z","updated_at":"2026-01-02T00:00:00Z","html_url":"https://github.com/acme/widgets/issues/3","state":"open","assignee":{"login":"bob"}}]
        """;

    /// <summary>One issue with no body member and a null title and URL, and one whose body is null.</summary>
    private const string BodilessIssues = """
        [{"id":11,"number":8,"title":null,"created_at":"2026-01-01T00:00:00Z","updated_at":"2026-01-02T00:00:00Z","html_url":null},
         {"id":12,"number":9,"title":"Null body","body":null,"created_at":"2026-01-01T00:00:00Z","updated_at":"2026-01-02T00:00:00Z","html_url":"https://github.com/acme/widgets/issues/9"}]
        """;

    private const string Opened = """
        {"id":1,"number":42,"title":"Title","html_url":"https://github.com/acme/widgets/pull/42","state":"open","head":{"ref":"topic","sha":"abc123"},"base":{"ref":"main"}}
        """;

    private const string Milestones = """
        [{"id":8,"number":3,"title":"Checkout","description":"Never forget the cart.","html_url":"https://github.com/acme/widgets/milestone/3","state":"open","open_issues":2,"closed_issues":1}]
        """;

    private const string CreatedIssue = """
        {"id":11,"number":11,"title":"Follow-up","body":"Do the rest.","created_at":"2026-01-01T00:00:00Z","updated_at":"2026-01-01T00:00:00Z","html_url":"https://github.com/acme/widgets/issues/11"}
        """;

    private const string ClosedPulls = """
        [{"id":9,"number":9,"title":"Landed","html_url":"https://github.com/acme/widgets/pull/9","merged_at":"2026-01-02T00:00:00Z","body":"Closes #3","head":{"ref":"agent-up/issue-3"},"base":{"ref":"main"},"milestone":{"number":3}},
         {"id":8,"number":8,"title":"Closed without merge","html_url":"https://github.com/acme/widgets/pull/8","merged_at":null,"head":{"ref":"topic"},"base":{"ref":"main"}},
         {"id":7,"number":7,"title":"Bad merge date","html_url":"https://github.com/acme/widgets/pull/7","merged_at":"soon","head":{"ref":"topic"},"base":{"ref":"main"}}]
        """;
}
