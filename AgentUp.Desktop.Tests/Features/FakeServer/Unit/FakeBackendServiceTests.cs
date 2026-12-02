using System.Text.Json.Nodes;
using AgentUp.Desktop.Features.FakeServer.Models;
using AgentUp.Desktop.Features.FakeServer.Services;
using AgentUp.Desktop.Tests.Support;

namespace AgentUp.Desktop.Tests.Features.FakeServer.Unit;

[TestFixture]
public sealed class FakeBackendServiceTests
{
    [Test]
    public void Handle_authenticationAndCatalogDoNotRequireAPassword()
    {
        var backend = FakeServerTestComposition.Backend();

        Assert.Multiple(() =>
        {
            Assert.That(Json(backend, Get("/api/auth/status"))["authenticationRequired"]!.GetValue<bool>(), Is.False);
            Assert.That(Json(backend, Post("/api/auth/login"))["accessToken"]!.GetValue<string>(), Is.EqualTo("fake-token"));
            Assert.That(Json(backend, Get("/api/connection"))["kind"]!.GetValue<string>(), Is.EqualTo("selfHosted"));
            Assert.That(Json(backend, Get("/api/entitlements"))["edition"]!.GetValue<string>(), Is.EqualTo("community"));
        });
    }

    [Test]
    public void Handle_listsTheBundledWorkspaceAndOverview()
    {
        var backend = FakeServerTestComposition.Backend();
        var workspaces = Json(backend, Get("/api/workspaces")).AsArray();
        var overview = Json(backend, Get("/api/workspaces/bob/overview"));

        // The definition lists the team in the reverse of the order a client shows them, because
        // each arriving workspace event promotes its workspace to the top. So find Bob rather
        // than taking the first entry: where he sits in the file is not what this is about.
        var bob = workspaces.Single(entry => entry!["id"]!.GetValue<string>() == "bob");

        Assert.Multiple(() =>
        {
            Assert.That(workspaces.Select(entry => entry!["id"]!.GetValue<string>()),
                Is.EquivalentTo(new[] { "bob", "lucy", "hector", "frank", "mia" }));
            Assert.That(bob["state"]!.GetValue<string>(), Is.EqualTo("Running"));
            Assert.That(overview["displayName"]!.GetValue<string>(), Is.EqualTo("Bob"));
            Assert.That(overview["applicationCount"]!.GetValue<int>(), Is.EqualTo(3));
        });
    }

    [Test]
    public void AgentEventsAfter_replaysAPastConversation_andAgainAfterAReset()
    {
        var backend = FakeServerTestComposition.Backend();
        var replayed = backend.AgentEventsAfter("frank", 0);
        backend.Reset();

        Assert.Multiple(() =>
        {
            Assert.That(replayed.Count(item => item.Type == "user_message"), Is.GreaterThanOrEqualTo(25));
            Assert.That(backend.AgentEventsAfter("frank", 0), Has.Count.EqualTo(replayed.Count));
            Assert.That(backend.AgentEventsAfter("mia", 0), Is.Empty);
        });
    }

    [Test]
    public void AgentEventsAfter_aCursorFromBeforeAResetStillSeesTheReseededHistory()
    {
        var backend = FakeServerTestComposition.Backend();
        var cursor = backend.AgentEventsAfter("frank", 0)[^1].Sequence;
        backend.Reset();

        Assert.That(backend.AgentEventsAfter("frank", cursor), Is.Not.Empty);
    }

    [Test]
    public void AgentEventsAfter_replaysOnlyHistoryThatNamesAnEvent()
    {
        var definition = new FakeServerDefinition(JsonNode.Parse("""
            {
              "workspaces": [],
              "agents": {
                "gone": null,
                "quiet": { "session": {} },
                "talker": { "history": [
                  { "type": "user_message", "payload": { "text": "hi" } },
                  { "type": "prompt_result" },
                  { "payload": { "text": "no type" } }
                ] }
              }
            }
            """)!);
        var backend = new FakeBackendService(definition);
        var replayed = backend.AgentEventsAfter("talker", 0);

        Assert.Multiple(() =>
        {
            Assert.That(replayed.Select(item => item.Type), Is.EqualTo(new[] { "user_message", "prompt_result" }));
            Assert.That(replayed[1].Payload.ToJsonString(), Is.EqualTo("{}"));
            Assert.That(backend.AgentEventsAfter("quiet", 0), Is.Empty);
            Assert.That(new FakeBackendService(new FakeServerDefinition(JsonNode.Parse("""{"workspaces":[]}""")!)).AgentEventsAfter("talker", 0), Is.Empty);
        });
    }

    [Test]
    public void Handle_frankCarriesEnoughOfEverythingToScroll()
    {
        var backend = FakeServerTestComposition.Backend();
        var frank = Json(backend, Get("/api/workspaces")).AsArray()
            .Single(entry => entry!["id"]!.GetValue<string>() == "frank")!;
        var changes = Json(backend, Get("/api/workspaces/frank/git/changes"));

        Assert.Multiple(() =>
        {
            Assert.That(frank["applications"]!.AsArray(), Has.Count.GreaterThanOrEqualTo(50));
            Assert.That(changes["fileCount"]!.GetValue<int>(), Is.GreaterThanOrEqualTo(50));
        });
    }

    [Test]
    public void Handle_permissionPolicyReadsBackWhatWasSaved_perWorkspace()
    {
        var backend = FakeServerTestComposition.Backend();

        var saved = Run(backend, Put("/api/workspaces/bob/agent/policy", """{"rules":[{"id":"read-files","decision":"allow"}]}"""));
        var bob = Json(backend, Get("/api/workspaces/bob/agent/policy"))["rules"]!.AsArray();
        var lucy = Json(backend, Get("/api/workspaces/lucy/agent/policy"))["rules"]!.AsArray();
        Run(backend, Put("/api/workspaces/bob/agent/policy", "not json"));
        var unreadable = Json(backend, Get("/api/workspaces/bob/agent/policy"))["rules"]!.AsArray();

        Assert.Multiple(() =>
        {
            Assert.That(saved.Status, Is.EqualTo(204));
            Assert.That(bob.Select(rule => rule!["id"]!.GetValue<string>()), Is.EqualTo(new[] { "read-files" }));
            Assert.That(lucy, Is.Empty);
            Assert.That(unreadable, Is.Empty);
        });
    }

    [Test]
    public void Handle_resetForgetsSavedPermissionPolicies()
    {
        var backend = FakeServerTestComposition.Backend();
        Run(backend, Put("/api/workspaces/bob/agent/policy", """{"rules":[{"id":"read-files"}]}"""));

        backend.Reset();

        Assert.That(Json(backend, Get("/api/workspaces/bob/agent/policy"))["rules"]!.AsArray(), Is.Empty);
    }

    [Test]
    public void Handle_startBeginsTheCheckingLifecycle()
    {
        var backend = FakeServerTestComposition.Backend();

        Assert.That(Run(backend, Post("/api/workspaces/bob/stop")).Status, Is.EqualTo(204));
        Assert.That(Json(backend, Get("/api/workspaces/bob"))["state"]!.GetValue<string>(), Is.EqualTo("Stopped"));
        Assert.That(Json(backend, Get("/api/workspaces/bob"))["applications"]!.AsArray(), Has.Count.EqualTo(3));
        Assert.That(Json(backend, Get("/api/workspaces/bob"))["applications"]![0]!["state"]!.GetValue<string>(), Is.EqualTo("Stopped"));
        Assert.That(Run(backend, Post("/api/workspaces/bob/start")).Status, Is.EqualTo(204));
        Assert.That(Json(backend, Get("/api/workspaces/bob"))["state"]!.GetValue<string>(), Is.EqualTo("Starting"));
    }

    [Test]
    public void Handle_startWalksCheckingThenHealthy()
    {
        var queued = new Queue<Action>();
        var backend = FakeServerTestComposition.Backend((_, work) => queued.Enqueue(work));

        Assert.That(Run(backend, Post("/api/workspaces/bob/stop")).Status, Is.EqualTo(204));
        Assert.That(Run(backend, Post("/api/workspaces/bob/start")).Status, Is.EqualTo(204));
        queued.Dequeue()();
        var checking = Json(backend, Get("/api/workspaces/bob"));
        Assert.That(checking["healthState"]!.GetValue<string>(), Is.EqualTo("Checking"));
        queued.Dequeue()();
        var healthy = Json(backend, Get("/api/workspaces/bob"));
        Assert.That(healthy["healthState"]!.GetValue<string>(), Is.EqualTo("Healthy"));
        Assert.That(healthy["applications"]!.AsArray(), Has.Count.EqualTo(3));
    }

    [Test]
    public void Handle_gitAndConsoleReturnTheBundledDemo()
    {
        var backend = FakeServerTestComposition.Backend();
        var changes = Json(backend, Get("/api/workspaces/bob/git/changes"));
        var diff = Json(backend, Get("/api/workspaces/bob/git/file").WithQuery("?path=apps/storefront/ProductGrid.tsx"));
        var lines = Json(backend, Get("/api/workspaces/bob/applications/Storefront/output")).AsArray();

        Assert.Multiple(() =>
        {
            Assert.That(changes["fileCount"]!.GetValue<int>(), Is.EqualTo(2));
            Assert.That(diff["path"]!.GetValue<string>(), Is.EqualTo("apps/storefront/ProductGrid.tsx"));
            Assert.That(lines[3]!["text"]!.GetValue<string>(), Does.Contain("Storefront listening"));
            Assert.That(lines[2]!["stream"]!.GetValue<string>(), Is.EqualTo("stderr"));
        });
    }

    [Test]
    public void Handle_forgeAnswersWhatTheDefinitionSaysTheHostReports()
    {
        var backend = FakeServerTestComposition.Backend();
        var shop = Json(backend, Get("/api/workspaces/bob/forge"));
        var checkout = Json(backend, Get("/api/workspaces/lucy/forge"));
        var docs = Json(backend, Get("/api/workspaces/hector/forge"));

        Assert.Multiple(() =>
        {
            Assert.That(shop["availability"]!.GetValue<string>(), Is.EqualTo("ready"));
            Assert.That(shop["proposal"]!["number"]!.GetValue<string>(), Is.EqualTo("44"));
            Assert.That(shop["mergeability"]!["state"]!.GetValue<string>(), Is.EqualTo("unstable"));
            Assert.That(shop["checks"]!.AsArray(), Has.Count.EqualTo(4), "one passing, one failing, one running, one skipped");
            Assert.That(checkout["proposal"]!["number"]!.GetValue<string>(), Is.EqualTo("44"),
                "the reviewer reads the author's proposal");
            Assert.That(shop["reviews"]!.AsArray().Single()!["state"]!.GetValue<string>(),
                Is.EqualTo("CHANGES_REQUESTED"));
            Assert.That(checkout["threads"]!.AsArray().Count(thread => !thread!["isResolved"]!.GetValue<bool>()), Is.EqualTo(2));
            Assert.That(docs["availability"]!.GetValue<string>(), Is.EqualTo("unreachable"));
            Assert.That(docs["detail"]!.GetValue<string>(), Does.Contain("502"));
        });
    }

    [Test]
    public void Handle_forgeReadsAsNotInstalledWhenTheDefinitionSaysNothing()
    {
        var definition = new FakeServerDefinition(FakeServerTestComposition.Definition().Root.DeepClone());
        definition.Root.AsObject().Remove("forge");
        var hosting = Json(new FakeBackendService(definition), Get("/api/workspaces/bob/forge"));

        Assert.That(hosting["availability"]!.GetValue<string>(), Is.EqualTo("notInstalled"));
        Assert.That(hosting["detail"]!.GetValue<string>(), Does.Contain("forge capability"));
        Assert.That(hosting["remedy"]!.GetValue<string>(), Does.Contain("capabilities bootstrap"));
        Assert.That(hosting["proposal"], Is.Null);
        Assert.That(hosting["checks"]!.AsArray(), Is.Empty);
        Assert.That(hosting["threads"]!.AsArray(), Is.Empty);
    }

    [Test]
    public void Handle_agentLoopReportsTheTaskAndWhatBlocksIt()
    {
        var backend = FakeServerTestComposition.Backend();
        var shop = Json(backend, Get("/api/workspaces/bob/agent"))["loop"]!;
        var checkout = Json(backend, Get("/api/workspaces/lucy/agent"))["loop"]!;
        var docs = Json(backend, Get("/api/workspaces/hector/agent"))["loop"]!;

        Assert.Multiple(() =>
        {
            Assert.That(shop["taskNumber"]!.GetValue<int>(), Is.EqualTo(44));
            Assert.That(shop["active"]!.GetValue<bool>(), Is.True);
            Assert.That(checkout["blockReason"]!.GetValue<string>(), Does.Contain("approve the review"));
            Assert.That(checkout["permissionRuleIds"]!.AsArray()[0]!.GetValue<string>(), Is.EqualTo("forge.submit_review"));
            Assert.That(docs["stopReason"]!.GetValue<string>(), Is.EqualTo("forge.unreachable"));
            Assert.That(docs["active"]!.GetValue<bool>(), Is.False);
        });
    }

    [Test]
    public void Handle_anAuthorPlaysTheDemoAgentRunAtItsOwnPaceAndThenEndsTheTurn()
    {
        var pending = new List<(int At, Action Work)>();
        var backend = FakeServerTestComposition.Backend((at, work) => pending.Add((at, work)));
        var updates = new List<string>();
        using var subscription = backend.SubscribeAgent("bob", item =>
        {
            if (item.Payload?["sessionUpdate"]?.GetValue<string>() is { } update) updates.Add(update);
        });

        var result = Run(backend, Post("/api/workspaces/bob/agent/messages", """{"message":"add the weekly harbor special"}"""));
        var beforePlayback = updates.Count;
        var stateWhilePlaying = Json(backend, Get("/api/workspaces/bob/agent"))["state"]!.GetValue<string>();
        foreach (var (_, work) in pending.OrderBy(entry => entry.At).ToArray()) work();
        var replayed = backend.AgentEventsAfter("bob", 0).Select(item => item.Type).ToArray();

        Assert.Multiple(() =>
        {
            Assert.That(result.Status, Is.EqualTo(204));
            Assert.That(beforePlayback, Is.Zero, "nothing of the run arrives before its first delay");
            Assert.That(stateWhilePlaying, Is.EqualTo("running"));
            Assert.That(updates.Count(update => update == "tool_call"), Is.GreaterThanOrEqualTo(10), "the run reads, edits and runs tests");
            Assert.That(updates, Does.Contain("agent_thought_chunk"));
            Assert.That(replayed[^2..], Is.EqualTo(new[] { "prompt_result", "state" }));
            Assert.That(Json(backend, Get("/api/workspaces/bob/agent"))["state"]!.GetValue<string>(), Is.EqualTo("ready"));
            Assert.That(Json(backend, Get("/api/workspaces/bob/git/changes"))["fileCount"]!.GetValue<int>(), Is.EqualTo(3));
        });
    }

    [Test]
    public void Handle_aMessageSentWhileTheDemoRunPlaysSteersItInsteadOfStartingASecondRun()
    {
        var pending = new List<(int At, Action Work)>();
        var backend = FakeServerTestComposition.Backend((at, work) => pending.Add((at, work)));

        Run(backend, Post("/api/workspaces/bob/agent/messages", """{"message":"add the weekly harbor special"}"""));
        var scheduled = pending.Count;
        var steer = Run(backend, Post("/api/workspaces/bob/agent/messages", """{"message":"keep the price struck through"}"""));
        var steeredScheduledNothing = pending.Count == scheduled;
        foreach (var (_, work) in pending.OrderBy(entry => entry.At).ToArray()) work();
        var events = backend.AgentEventsAfter("bob", 0);

        Assert.Multiple(() =>
        {
            Assert.That(steer.Status, Is.EqualTo(204));
            Assert.That(steeredScheduledNothing, Is.True, "one turn, not two");
            Assert.That(events.Count(item => item.Type == "user_message"), Is.EqualTo(2));
            Assert.That(events.Count(item => item.Type == "prompt_result"), Is.EqualTo(1));
            Assert.That(events.Last(item => item.Type == "session_update").Payload.ToJsonString(),
                Does.Contain("keep the price struck through"));
        });
    }

    [Test]
    public void Handle_messagingAReviewerLeavesTheAuthorsBranchAlone()
    {
        var backend = FakeServerTestComposition.Backend();
        var before = Json(backend, Get("/api/workspaces/lucy/git/changes"))["fileCount"]!.GetValue<int>();
        var texts = new List<string>();
        using var subscription = backend.SubscribeAgent("lucy", item =>
        {
            if (item.Type == "session_update") texts.Add(item.Payload?.ToJsonString() ?? "");
        });

        var result = Run(backend, Post("/api/workspaces/lucy/agent/messages", """{"message":"how did it go?"}"""));
        var after = Json(backend, Get("/api/workspaces/lucy/git/changes"))["fileCount"]!.GetValue<int>();

        // Lucy reviews what Bob built: her tree is his branch checked out to read, so writing a
        // file into it would put her name on his work.
        Assert.Multiple(() =>
        {
            Assert.That(result.Status, Is.EqualTo(204));
            Assert.That(after, Is.EqualTo(before), "a reviewer adds nothing to the tree");
            Assert.That(string.Join("\n", texts), Does.Contain("review"),
                "she answers about the review she left");
            Assert.That(string.Join("\n", texts), Does.Not.Contain("PromoBanner"));
        });
    }

    [Test]
    public void Handle_issuesTicketsAndServesBundledHtml()
    {
        var backend = FakeServerTestComposition.Backend();
        var ticket = Json(backend, Post("/api/apps/tickets", """{"workspaceId":"bob","allocatedPort":9100}"""));
        var html = Run(backend, Get("/apps/bob/storefront"));

        Assert.Multiple(() =>
        {
            Assert.That(ticket["bootstrapPath"]!.GetValue<string>(), Is.EqualTo("/apps/bob/storefront"));
            Assert.That(html.ContentType, Does.StartWith("text/html"));
            Assert.That(html.Body, Does.Contain("Harbor Mug"));
            Assert.That(html.Body, Does.Contain("Place order"));
            Assert.That(html.Body, Does.Not.Contain("bundled with the client"));
            Assert.That(backend.ApplicationHtml(9100), Does.Contain("Harbor Shop"));
        });
    }

    [Test]
    public void Handle_cloneAddsAWorkspaceAndResetRestoresTheTemplate()
    {
        var backend = FakeServerTestComposition.Backend();
        var bundled = Json(backend, Get("/api/workspaces")).AsArray().Count;
        var cloned = Json(backend, Post("/api/source-clones", """{"repository":"https://git.example/widgets.git","branch":"main"}"""));
        Assert.That(cloned["displayName"]!.GetValue<string>(), Is.EqualTo("widgets"));
        Assert.That(Json(backend, Get("/api/workspaces")).AsArray(), Has.Count.EqualTo(bundled + 1));

        backend.Reset();

        Assert.That(Json(backend, Get("/api/workspaces")).AsArray(), Has.Count.EqualTo(bundled));
    }

    [Test]
    public void Handle_refreshUpdatesADerivedCloneAndRejectsOthers()
    {
        var backend = FakeServerTestComposition.Backend();
        var cloned = Json(backend, Post("/api/source-clones", """{"repository":"https://git.example/widgets.git","revision":"topic","derived":true}"""));
        var workspaceId = cloned["id"]!.GetValue<string>();

        var refreshed = Json(backend, Post($"/api/source-clones/{workspaceId}/refresh"));
        var rejected = Run(backend, Post("/api/source-clones/bob/refresh"));

        Assert.That(cloned["derived"]!.GetValue<bool>(), Is.True);
        Assert.That(refreshed["commit"]!.GetValue<string>(), Is.EqualTo("refreshed"));
        Assert.That(rejected.Status, Is.EqualTo(400));
    }

    [Test]
    public void Handle_refreshMovesADerivedCloneOntoAnotherRevision()
    {
        var backend = FakeServerTestComposition.Backend();
        var cloned = Json(backend, Post("/api/source-clones", """{"repository":"https://git.example/widgets.git","revision":"topic","derived":true}"""));
        var workspaceId = cloned["id"]!.GetValue<string>();

        var refreshed = Json(backend, Post($"/api/source-clones/{workspaceId}/refresh", """{"revision":"release"}"""));

        Assert.That(refreshed["id"]!.GetValue<string>(), Is.EqualTo(workspaceId));
        Assert.That(refreshed["displayName"]!.GetValue<string>(), Is.EqualTo("Review · release"));
        Assert.That(refreshed["sourceRevision"]!.GetValue<string>(), Is.EqualTo("release"));
    }

    [Test]
    public void Handle_unknownPathsReturnNotFound()
    {
        var backend = FakeServerTestComposition.Backend();
        var missing = Run(backend, Get("/api/missing"));

        Assert.That(missing.Status, Is.EqualTo(404));
        Assert.That(Run(backend, Get("/api/workspaces/missing")).Status, Is.EqualTo(404));
    }

    [Test]
    public void Catalog_matchesTheBuiltInIdentity()
    {
        var backend = FakeServerTestComposition.Backend();
        var catalog = backend.Catalog("fake");

        Assert.Multiple(() =>
        {
            Assert.That(catalog.Id, Is.EqualTo(FakeServerIdentity.Id));
            Assert.That(catalog.Url, Is.EqualTo(FakeServerIdentity.Url));
            Assert.That(catalog.DisplayName, Is.EqualTo(FakeServerIdentity.DisplayName));
            Assert.That(catalog.IsActive, Is.True);
            Assert.That(backend.Matches(FakeServerIdentity.Url), Is.True);
            Assert.That(backend.Matches("http://127.0.0.1:5000"), Is.False);
        });
    }

    [Test]
    public void Handle_gitCommitRemovesSelectedFiles()
    {
        var backend = FakeServerTestComposition.Backend();
        var commit = Json(backend, Post("/api/workspaces/bob/git/commit",
            """{"files":["apps/storefront/ProductGrid.tsx"],"message":"fix(storefront): featured grid"}"""));
        var changes = Json(backend, Get("/api/workspaces/bob/git/changes"));
        Assert.That(commit["succeeded"]!.GetValue<bool>(), Is.True);
        Assert.That(commit["head"]!["ahead"]!.GetValue<int>(), Is.EqualTo(1));
        Assert.That(commit["head"]!["behind"]!.GetValue<int>(), Is.EqualTo(1));
        Assert.That(changes["fileCount"]!.GetValue<int>(), Is.EqualTo(1));

        Assert.That(Run(backend, new FakeBackendRequestDtoBuilder().Delete("/api/workspaces/bob")).Status, Is.EqualTo(204));
        Assert.That(Run(backend, Get("/api/workspaces/bob")).Status, Is.EqualTo(404));
    }

    [Test]
    public void Handle_emptyPathAndRootFallThroughToNotFound()
    {
        var backend = FakeServerTestComposition.Backend();

        Assert.That(Run(backend, Get("")).Status, Is.EqualTo(404));
        Assert.That(Run(backend, Get("/")).Status, Is.EqualTo(404));
    }

    [Test]
    public void Handle_workspaceEventsAndTutorialCleanup()
    {
        var backend = FakeServerTestComposition.Backend();
        var events = Run(backend, Get("/api/workspaces/events"));

        Assert.That(events.Status, Is.EqualTo(200));
        Assert.That(events.ContentType, Is.EqualTo("text/event-stream"));
        Assert.That(events.Body, Does.Contain("bob"));
        Assert.That(events.KeepOpen, Is.True);
        Assert.That(Run(backend, Post("/api/workspaces/tutorial/cleanup")).Status, Is.EqualTo(204));
        Assert.That(Run(backend, Post("/api/audit/record", "{}")).Status, Is.EqualTo(204));
    }

    [Test]
    public void Handle_capabilityModulesListFirstPartyPackages()
    {
        var backend = FakeServerTestComposition.Backend();
        var listed = Json(backend, Get("/api/capabilities")).AsArray();
        var disabled = Json(backend, Post("/api/capabilities/disable/dotnet"));
        var enabled = Json(backend, Post("/api/capabilities/enable", """{"id":"dotnet"}"""));

        Assert.That(listed.Select(item => item!["id"]!.GetValue<string>()), Is.EqualTo(new[] { "dotnet", "docker", "codex", "cursor", "claude", "opencode", "github", "forgejo" }));
        Assert.That(disabled["enabled"]!.GetValue<bool>(), Is.False);
        Assert.That(enabled["enabled"]!.GetValue<bool>(), Is.True);
        Assert.That(enabled["canRun"]!.GetValue<bool>(), Is.True);
    }

    [Test]
    public void Handle_capabilitySettingsTakeOpenCodeFromNeedsSetupToReady()
    {
        var backend = FakeServerTestComposition.Backend();
        var enabled = Json(backend, Post("/api/capabilities/enable", """{"id":"opencode"}"""));
        var saved = Json(backend, Put(
            "/api/capabilities/opencode/settings",
            """{"values":{"endpoint":"http://localhost:11434","model":"qwen2.5-coder:7b","token":"sk-demo"}}"""));
        var token = saved["settings"]!.AsArray().Single(item => item!["key"]!.GetValue<string>() == "token")!;

        Assert.That(enabled["state"]!.GetValue<string>(), Is.EqualTo("needsSetup"));
        Assert.That(saved["state"]!.GetValue<string>(), Is.EqualTo("ready"));
        Assert.That(token["value"], Is.Null);
        Assert.That(token["hasValue"]!.GetValue<bool>(), Is.True);
    }

    [Test]
    public void Handle_capabilitySettingsRefuseAnUnknownCapabilityAndIgnoreAMalformedBody()
    {
        var backend = FakeServerTestComposition.Backend();
        Json(backend, Post("/api/capabilities/enable", """{"id":"opencode"}"""));

        var unknown = Run(backend, Put("/api/capabilities/missing/settings", """{"values":{}}"""));
        var malformed = Json(backend, Put("/api/capabilities/opencode/settings", "{not json"));
        var cleared = Json(backend, Put("/api/capabilities/opencode/settings", """{"values":{"endpoint":"  "}}"""));
        var endpoint = cleared["settings"]!.AsArray().Single(item => item!["key"]!.GetValue<string>() == "endpoint")!;

        Assert.That(unknown.Status, Is.EqualTo(404));
        Assert.That(malformed["state"]!.GetValue<string>(), Is.EqualTo("needsSetup"), "A body that cannot be read changes nothing.");
        Assert.That(endpoint["hasValue"]!.GetValue<bool>(), Is.False);
        Assert.That(endpoint["value"], Is.Null, "A blank value clears the setting.");
    }

    [Test]
    public void Handle_capabilityWhoseSoftwareIsMissingCannotBeEnabledAndItsAgentSaysWhy()
    {
        var backend = BackendFromJson("""
            {"id":"fake","url":"http://127.0.0.1:9","displayName":"Demo","connection":{},"authentication":{},"entitlements":{},"workspaces":[{"id":"bob","displayName":"Bob","state":"Running","applications":[]}],"agents":{"bob":{"session":{"state":"idle"}}},"capabilities":[{"id":"cursor","displayName":"Cursor","kind":"agent","enabled":false,"available":false,"missing":["cursor-agent"]}]}
            """);

        var enable = Run(backend, Post("/api/capabilities/enable", """{"id":"cursor"}"""));
        var cursor = Json(backend, Get("/api/workspaces/bob/agent"))["agents"]!.AsArray().Single()!;

        Assert.That(enable.Status, Is.EqualTo(409));
        Assert.That(enable.Body, Does.Contain("software not found"));
        Assert.That(cursor["unavailability"]!.GetValue<string>(), Is.EqualTo("softwareNotFound"));
        Assert.That(cursor["detail"]!.GetValue<string>(), Does.Contain("cursor-agent"));
        Assert.That(cursor["remedy"]!.GetValue<string>(), Does.Contain("PATH"));
    }

    [Test]
    public void Handle_agentWhoseCapabilityNeedsSettingsSaysWhereToSetThem()
    {
        var backend = FakeServerTestComposition.Backend();
        Json(backend, Post("/api/capabilities/enable", """{"id":"opencode"}"""));

        var opencode = Json(backend, Get("/api/workspaces/bob/agent"))["agents"]!.AsArray()
            .Single(item => item!["agent"]!.GetValue<string>() == "opencode")!;

        Assert.That(opencode["available"]!.GetValue<bool>(), Is.False);
        Assert.That(opencode["unavailability"]!.GetValue<string>(), Is.EqualTo("settingsRequired"));
        Assert.That(opencode["remedy"]!.GetValue<string>(), Does.Contain("Settings"));
    }

    [Test]
    public void Handle_agentListFollowsEnabledCapabilities()
    {
        var backend = FakeServerTestComposition.Backend();
        var listed = Json(backend, Get("/api/workspaces/bob/agent"));
        Json(backend, Post("/api/capabilities/disable/claude"));
        var afterDisable = Json(backend, Get("/api/workspaces/bob/agent"));
        var rejected = Run(backend, Post("/api/workspaces/bob/agent", """{"agent":"claude"}"""));
        Json(backend, Post("/api/capabilities/enable", """{"id":"claude"}"""));
        var scheduled = Json(backend, Post("/api/workspaces/bob/agent", """{"agent":"claude"}"""));

        Assert.That(listed["agents"]!.AsArray().Select(item => item!["agent"]!.GetValue<string>()), Is.EqualTo(new[] { "codex", "cursor", "claude", "opencode" }));
        var available = listed["agents"]!.AsArray().Single(item => item!["agent"]!.GetValue<string>() == "codex")!;
        Assert.That(available["available"]!.GetValue<bool>(), Is.True);
        Assert.That(available["unavailability"], Is.Null);
        var disabled = afterDisable["agents"]!.AsArray().Single(item => item!["agent"]!.GetValue<string>() == "claude")!;
        Assert.That(disabled["available"]!.GetValue<bool>(), Is.False);
        Assert.That(disabled["unavailability"]!.GetValue<string>(), Is.EqualTo("capabilityNotEnabled"));
        Assert.That(disabled["remedy"]!.GetValue<string>(), Does.Contain("claude"));
        Assert.That(rejected.Status, Is.EqualTo(409));
        Assert.That(scheduled["agent"]!.GetValue<string>(), Is.EqualTo("claude"));
    }

    [Test]
    public void Handle_agentListReportsExecutableNotFoundWhenEnabledModuleCannotRun()
    {
        var json = """
            {"id":"fake","url":"http://127.0.0.1:9","displayName":"Demo","connection":{},"authentication":{},"entitlements":{},"workspaces":[{"id":"bob","displayName":"Bob","state":"Running","applications":[]}],"agents":{"bob":{"session":{"agent":"claude","state":"ready"}}},"capabilities":[{"id":"claude","displayName":"Claude","kind":"agent","enabled":true,"canRun":false}]}
            """;
        var backend = new AgentUp.Desktop.Features.FakeServer.Services.FakeBackendService(
            new AgentUp.Desktop.Features.FakeServer.Providers.FakeServerDefinitionProvider().LoadJson(json));
        var session = Json(backend, Get("/api/workspaces/bob/agent"));
        var claude = session["agents"]!.AsArray().Single()!;
        var rejected = Run(backend, Post("/api/workspaces/bob/agent", """{"agent":"claude"}"""));

        Assert.Multiple(() =>
        {
            Assert.That(claude["available"]!.GetValue<bool>(), Is.False);
            Assert.That(claude["unavailability"]!.GetValue<string>(), Is.EqualTo("executableNotFound"));
            Assert.That(claude["detail"]!.GetValue<string>(), Does.Contain("claude"));
            Assert.That(claude["remedy"]!.GetValue<string>(), Does.Contain("PATH"));
            Assert.That(session["agent"], Is.Null);
            Assert.That(rejected.Status, Is.EqualTo(409));
            Assert.That(rejected.Body, Does.Contain("not enabled"));
        });
    }

    [Test]
    public void Handle_gitLogQueueFetchAndMissingDiff()
    {
        var backend = FakeServerTestComposition.Backend();
        var log = Run(backend, Get("/api/workspaces/bob/git/log"));
        var queue = Run(backend, Get("/api/workspaces/bob/commit-queue"));
        var fetch = Json(backend, Post("/api/workspaces/bob/git/fetch"));
        var missing = Run(backend, Get("/api/workspaces/bob/git/file"));

        Assert.That(log.Status, Is.EqualTo(200).Or.EqualTo(404));
        Assert.That(queue.Status, Is.EqualTo(200).Or.EqualTo(404));
        Assert.That(fetch["succeeded"]!.GetValue<bool>(), Is.True);
        Assert.That(missing.Status, Is.EqualTo(404));
    }

    [Test]
    public void Handle_gitPullIntegratesIncomingCommitOnce()
    {
        var backend = FakeServerTestComposition.Backend();
        Json(backend, Post("/api/workspaces/bob/git/fetch"));
        Json(backend, Post("/api/workspaces/bob/git/pull"));
        var secondFetch = Json(backend, Post("/api/workspaces/bob/git/fetch"));
        var secondPull = Json(backend, Post("/api/workspaces/bob/git/pull"));
        var log = Json(backend, Get("/api/workspaces/bob/git/log"));

        Assert.That(secondFetch["head"]!["behind"]!.GetValue<int>(), Is.EqualTo(0));
        Assert.That(secondPull["head"]!["behind"]!.GetValue<int>(), Is.EqualTo(0));
        Assert.That(
            log["commits"]!.AsArray().Count(item => item!["author"]!.GetValue<string>() == "origin"),
            Is.EqualTo(1));
    }

    [Test]
    public void Handle_bindAgentRecordsTheWorkspaceAgent()
    {
        var backend = FakeServerTestComposition.Backend();
        var bound = Json(backend, new FakeBackendRequestDtoBuilder().Put("/api/workspaces/bob/agent/binding", "{\"agent\":\"codex\"}"));

        Assert.That(bound["boundAgent"]!.GetValue<string>(), Is.EqualTo("codex"));
    }

    [Test]
    public void Handle_bindAgentUnknownWorkspaceReturnsNotFound()
    {
        var backend = FakeServerTestComposition.Backend();

        Assert.That(
            Run(backend, new FakeBackendRequestDtoBuilder().Put("/api/workspaces/missing/agent/binding", "{\"agent\":\"codex\"}")).Status,
            Is.EqualTo(404));
    }

    [Test]
    public void Handle_bindAgentEmptyKeepsTheSession()
    {
        var backend = FakeServerTestComposition.Backend();
        var session = Json(backend, new FakeBackendRequestDtoBuilder().Put("/api/workspaces/bob/agent/binding", "{\"agent\":\"\"}"));

        Assert.That(session["boundAgent"]!.GetValue<string>(), Is.EqualTo("Codex"));
    }

    [Test]
    public void Handle_autonomyRoutesReturnNoContent()
    {
        var backend = FakeServerTestComposition.Backend();

        Assert.That(
            Run(backend, new FakeBackendRequestDtoBuilder().Put("/api/workspaces/bob/agent/queue-order", "{\"order\":\"NumberAsc\"}")).Status,
            Is.EqualTo(204));
    }

    [Test]
    public void Handle_agentControlAndEmptyCollections()
    {
        var backend = FakeServerTestComposition.Backend();

        Assert.That(Run(backend, Post("/api/workspaces/bob/agent")).Status, Is.EqualTo(200));
        Assert.That(Run(backend, Post("/api/workspaces/bob/agent/permissions", "{}")).Status, Is.EqualTo(204));
        Assert.That(Run(backend, new FakeBackendRequestDtoBuilder().Delete("/api/workspaces/bob/agent")).Status, Is.EqualTo(204));
        Assert.That(Json(backend, Get("/api/workspaces/bob/applications/Storefront/metrics")).AsArray(), Is.Empty);
    }

    [Test]
    public void Handle_viewerTicketDatabaseQueryAndCloneDefaults()
    {
        var backend = FakeServerTestComposition.Backend();
        var ticket = Json(backend, Post("/api/workspaces/bob/applications/Storefront/viewer-ticket"));
        var cloned = Json(backend, Post("/api/source-clones"));

        Assert.That(ticket["viewerUrl"]!.GetValue<string>(), Does.Contain("storefront"));
        Assert.That(cloned["branch"]!.GetValue<string>(), Is.EqualTo("main"));
        Assert.That(cloned["displayName"]!.GetValue<string>(), Is.EqualTo("demo"));
    }

    [Test]
    public void Handle_rejectsIncompleteTicketsAndUnknownPages()
    {
        var backend = FakeServerTestComposition.Backend();

        Assert.That(Run(backend, Post("/api/apps/tickets", "{}")).Status, Is.EqualTo(404));
        Assert.That(Run(backend, Post("/api/apps/tickets")).Status, Is.EqualTo(404));
        Assert.That(Run(backend, Post("/api/apps/tickets", """{"workspaceId":"bob","allocatedPort":1}""")).Status, Is.EqualTo(404));
        Assert.That(Run(backend, Get("/apps/bob")).Status, Is.EqualTo(404));
        Assert.That(Run(backend, Get("/apps/bob/missing")).Status, Is.EqualTo(404));
        Assert.That(Run(backend, Post("/api/workspaces/bob/agent/messages", "not-json")).Status, Is.EqualTo(204));
    }

    [Test]
    public void Handle_gitPullPushAndConsoleShortPath()
    {
        var backend = FakeServerTestComposition.Backend();
        var pull = Json(backend, Post("/api/workspaces/bob/git/pull"));
        var push = Json(backend, Post("/api/workspaces/bob/git/push"));
        var other = Json(backend, Post("/api/workspaces/bob/git/status"));
        var emptyConsole = Json(backend, Get("/api/workspaces/bob/app/output"));

        Assert.That(pull["head"]!["branch"]!.GetValue<string>(), Is.EqualTo("feat/44-restock"));
        Assert.That(push["succeeded"]!.GetValue<bool>(), Is.True);
        Assert.That(other["succeeded"]!.GetValue<bool>(), Is.True);
        Assert.That(emptyConsole.AsArray(), Is.Empty);
    }

    [Test]
    public void Handle_agentEventsReplayAndUnknownWorkspace()
    {
        // No scheduled agent steps: a delayed event would move past the cursor read below.
        var backend = FakeServerTestComposition.Backend(schedule: (_, _) => { });
        Run(backend, Post("/api/workspaces/bob/agent/messages", """{"message":"hi"}"""));
        var stream = Run(backend, Get("/api/workspaces/bob/agent/events").WithQuery("?after=0"));
        var last = backend.AgentEventsAfter("bob", 0).Max(item => item.Sequence);
        var later = Run(backend, Get("/api/workspaces/bob/agent/events").WithQuery($"after={last}"));

        Assert.That(stream.ContentType, Is.EqualTo("text/event-stream"));
        Assert.That(stream.Body, Does.Contain("user_message"));
        Assert.That(later.Body, Is.Empty);
        Assert.That(backend.AgentEventsAfter("missing", 0), Is.Empty);
        Assert.That(Run(backend, Get("/api/workspaces/missing/overview")).Status, Is.EqualTo(404));
        Assert.That(Run(backend, Get("/api/workspaces/missing/git/changes")).Status, Is.EqualTo(404));
    }

    [Test]
    public void Subscribe_workspaceAndAgentListenersCanDisposeTwice()
    {
        var backend = FakeServerTestComposition.Backend();
        var snapshots = 0;
        var agentHits = 0;
        var workspaces = backend.SubscribeWorkspaces(_ => snapshots++);
        var agent = backend.SubscribeAgent("bob", _ => agentHits++);

        Run(backend, Post("/api/workspaces/bob/stop"));
        Run(backend, Post("/api/workspaces/bob/agent/messages", """{"message":"hi"}"""));
        workspaces.Dispose();
        workspaces.Dispose();
        agent.Dispose();
        agent.Dispose();

        Assert.That(snapshots, Is.GreaterThan(0));
        Assert.That(agentHits, Is.GreaterThan(0));
        Assert.That(Json(backend, Get("/api/workspaces/bob"))["state"]!.GetValue<string>(), Is.EqualTo("Stopped"));
    }

    [Test]
    public void Handle_queryWithoutQuestionMarkAndInvalidTicketPort()
    {
        var backend = FakeServerTestComposition.Backend();
        var diff = Json(backend, Get("/api/workspaces/bob/git/file").WithQuery("path=apps/storefront/ProductGrid.tsx"));
        var ticket = Run(backend, Post("/api/apps/tickets", """{"workspaceId":"bob","allocatedPort":"9100"}"""));

        Assert.That(diff["path"]!.GetValue<string>(), Is.EqualTo("apps/storefront/ProductGrid.tsx"));
        Assert.That(ticket.Status, Is.EqualTo(404));
        Assert.That(backend.Matches((Uri?)null), Is.False);
        Assert.That(backend.ApplicationHtml("storefront"), Does.Contain("Harbor Shop"));
        Assert.That(backend.ApplicationHtml("missing"), Is.Null);
    }

    [Test]
    public void Handle_skipsNonObjectWorkspaceEventEntries()
    {
        var json = """
            {"id":"fake","url":"http://127.0.0.1:9","displayName":"Demo","connection":{},"authentication":{},"entitlements":{},"workspaces":["skip",{"id":"bob","displayName":"Bob","state":"Running","applications":[]}]}
            """;
        var backend = new AgentUp.Desktop.Features.FakeServer.Services.FakeBackendService(
            new AgentUp.Desktop.Features.FakeServer.Providers.FakeServerDefinitionProvider().LoadJson(json));
        var events = Run(backend, Get("/api/workspaces/events"));

        Assert.That(events.Body, Does.Contain("bob"));
        Assert.That(events.Body, Does.Not.Contain("skip"));
    }

    [Test]
    public void Handle_gitHeadDiscardAndBranchMutations()
    {
        var backend = FakeServerTestComposition.Backend();
        var head = Json(backend, Get("/api/workspaces/bob/git/head"));
        var discarded = Json(backend, Post("/api/workspaces/bob/git/discard",
            """{"files":["apps/api/orders.ts"]}"""));
        var created = Json(backend, Post("/api/workspaces/bob/git/branch",
            """{"name":"topic","create":true}"""));
        var empty = Json(backend, Post("/api/workspaces/bob/git/branch", """{"name":" "}"""));

        Assert.That(head["branch"]!.GetValue<string>(), Is.EqualTo("feat/44-restock"));
        Assert.That(discarded["succeeded"]!.GetValue<bool>(), Is.True);
        Assert.That(created["head"]!["branch"]!.GetValue<string>(), Is.EqualTo("topic"));
        Assert.That(empty["succeeded"]!.GetValue<bool>(), Is.False);
    }

    [Test]
    public void Handle_gitCheckoutAndInvalidCommitBodies()
    {
        var backend = FakeServerTestComposition.Backend();
        var remote = Json(backend, Post("/api/workspaces/bob/git/checkout", """{"name":"origin/release"}"""));
        var emptyCommit = Json(backend, Post("/api/workspaces/bob/git/commit"));
        var invalidFiles = Json(backend, Post("/api/workspaces/bob/git/commit", """{"files":"nope","message":1}"""));
        var invalidCreate = Json(backend, Post("/api/workspaces/bob/git/branch", """{"name":"topic","create":"yes"}"""));

        Assert.That(remote["head"]!["branch"]!.GetValue<string>(), Is.EqualTo("release"));
        Assert.That(emptyCommit["succeeded"]!.GetValue<bool>(), Is.False);
        Assert.That(invalidFiles["succeeded"]!.GetValue<bool>(), Is.False);
        Assert.That(invalidCreate["succeeded"]!.GetValue<bool>(), Is.False);
        Assert.That(Json(backend, Post("/api/workspaces/bob/git/commit", """{"files":[1],"message":"x"}"""))["succeeded"]!.GetValue<bool>(), Is.False);
        Assert.That(Json(backend, Post("/api/workspaces/bob/git/branch"))["succeeded"]!.GetValue<bool>(), Is.False);
    }

    [Test]
    public void Handle_gitAndAgentRoutesOnClonedWorkspacesReturnNotFound()
    {
        var backend = FakeServerTestComposition.Backend();
        var cloned = Json(backend, Post("/api/source-clones"));
        var id = cloned["id"]!.GetValue<string>();

        Assert.That(Run(backend, Get($"/api/workspaces/{id}/git/head")).Status, Is.EqualTo(404));
        Assert.That(Run(backend, Get($"/api/workspaces/{id}/git/file").WithQuery("?path=README.md")).Status, Is.EqualTo(404));
        Assert.That(Run(backend, Post($"/api/workspaces/{id}/git/fetch")).Status, Is.EqualTo(404));
        Assert.That(Json(backend, Get($"/api/workspaces/{id}/overview"))["applicationCount"]!.GetValue<int>(), Is.EqualTo(0));
        Assert.That(Run(backend, Post($"/api/workspaces/{id}/agent/messages", """{"message":"hi"}""")).Status, Is.EqualTo(404));
    }

    [Test]
    public void Handle_missingWorkspaceAndCapabilityIdsReturnNotFound()
    {
        var backend = FakeServerTestComposition.Backend();

        Assert.That(Run(backend, Post("/api/workspaces/missing/start")).Status, Is.EqualTo(404));
        Assert.That(Run(backend, Post("/api/workspaces/missing/stop")).Status, Is.EqualTo(404));
        Assert.That(Run(backend, Get("/api/workspaces/missing/agent")).Status, Is.EqualTo(404));
        Assert.That(Run(backend, Post("/api/workspaces/missing/agent", """{"agent":"claude"}""")).Status, Is.EqualTo(404));
        Assert.That(Run(backend, Post("/api/workspaces/missing/git/push")).Status, Is.EqualTo(404));
        Assert.That(Run(backend, Post("/api/capabilities/enable", """{"id":"missing"}""")).Status, Is.EqualTo(404));
        Assert.That(Run(backend, Post("/api/capabilities/disable/missing")).Status, Is.EqualTo(404));
        Assert.That(Run(backend, Post("/api/capabilities/enable", "{}")).Status, Is.EqualTo(404));
    }

    [Test]
    public void Handle_startThenStopCancelsTheCheckingPhase()
    {
        var queued = new Queue<Action>();
        var backend = FakeServerTestComposition.Backend((_, work) => queued.Enqueue(work));

        Assert.That(Run(backend, Post("/api/workspaces/bob/stop")).Status, Is.EqualTo(204));
        Assert.That(Run(backend, Post("/api/workspaces/bob/start")).Status, Is.EqualTo(204));
        Assert.That(Run(backend, Post("/api/workspaces/bob/stop")).Status, Is.EqualTo(204));
        queued.Dequeue()();
        Assert.That(Json(backend, Get("/api/workspaces/bob"))["state"]!.GetValue<string>(), Is.EqualTo("Stopped"));
        Assert.That(Json(backend, Get("/api/workspaces/bob"))["healthState"], Is.Null);
    }

    [Test]
    public void Handle_deletingAStartingWorkspaceDropsTheScheduledPhase()
    {
        var queued = new Queue<Action>();
        var backend = FakeServerTestComposition.Backend((_, work) => queued.Enqueue(work));

        Assert.That(Run(backend, Post("/api/workspaces/bob/stop")).Status, Is.EqualTo(204));
        Assert.That(Run(backend, Post("/api/workspaces/bob/start")).Status, Is.EqualTo(204));
        Assert.That(Run(backend, new FakeBackendRequestDtoBuilder().Delete("/api/workspaces/bob")).Status, Is.EqualTo(204));
        queued.Dequeue()();
        Assert.That(Run(backend, Get("/api/workspaces/bob")).Status, Is.EqualTo(404));
    }

    [Test]
    public void Handle_disablingEveryAgentClearsTheSelectedAgent()
    {
        var backend = FakeServerTestComposition.Backend();
        Json(backend, Post("/api/capabilities/disable/codex"));
        Json(backend, Post("/api/capabilities/disable/cursor"));
        Json(backend, Post("/api/capabilities/disable/claude"));
        var session = Json(backend, Get("/api/workspaces/bob/agent"));

        Assert.That(session["agents"]!.AsArray().Select(item => item!["available"]!.GetValue<bool>()), Is.All.False);
        Assert.That(session["agent"], Is.Null);
    }

    [Test]
    public void Handle_exposesLoopStateOnTheAgentSession()
    {
        var backend = FakeServerTestComposition.Backend();
        var session = Json(backend, Get("/api/workspaces/bob/agent"));

        Assert.Multiple(() =>
        {
            Assert.That(session["loop"]!["phase"]!.GetValue<string>(), Is.EqualTo("running"));
            Assert.That(session["loop"]!["taskTitle"]!.GetValue<string>(), Is.EqualTo("Restock featured products"));
            Assert.That(session["loop"]!["stopReason"], Is.Null);
            Assert.That(session["boundAgent"]!.GetValue<string>(), Is.EqualTo("Codex"));
        });
    }

    [Test]
    public void Handle_autonomyChainEnableThenActivateExposesATypedTerminal()
    {
        var backend = FakeServerTestComposition.Backend((_, work) => work());
        var before = Json(backend, Get("/api/autonomy"));
        Assert.That(before["enabled"]!.GetValue<bool>(), Is.False);
        Assert.That(Run(backend, Put("/api/autonomy", """{"enabled":true}""")).Status, Is.EqualTo(204));
        var enabled = Json(backend, Get("/api/autonomy"));
        Assert.That(enabled["enabled"]!.GetValue<bool>(), Is.True);
        Assert.That(Run(backend, Put("/api/workspaces/bob/agent/autonomy", """{"active":true}""")).Status, Is.EqualTo(204));
        var loop = Json(backend, Get("/api/workspaces/bob/agent/loop"));
        Assert.That(loop["terminal"]!.GetValue<string>(), Is.EqualTo("Completed"));
        Assert.That(Run(backend, Put("/api/workspaces/bob/agent/autonomy", """{"active":true}""")).Status, Is.EqualTo(204));
        Assert.That(Run(backend, Put("/api/workspaces/bob/agent/autonomy", """{"active":false}""")).Status, Is.EqualTo(204));
        var cancelled = Json(backend, Get("/api/workspaces/bob/agent/loop"));
        Assert.That(cancelled["terminal"]!.GetValue<string>(), Is.EqualTo("Cancelled"));
    }

    [Test]
    public void Handle_ignoresAStaleLoopCompletionAfterALaterActivation()
    {
        var queued = new Queue<Action>();
        var backend = FakeServerTestComposition.Backend((_, work) => queued.Enqueue(work));
        Assert.That(Run(backend, Put("/api/autonomy", """{"enabled":true}""")).Status, Is.EqualTo(204));
        Assert.That(Run(backend, Put("/api/workspaces/bob/agent/autonomy", """{"active":true}""")).Status, Is.EqualTo(204));
        Assert.That(Run(backend, Put("/api/workspaces/bob/agent/autonomy", """{"active":true}""")).Status, Is.EqualTo(204));
        queued.Dequeue()();
        Assert.That(Json(backend, Get("/api/workspaces/bob/agent/loop"))["active"]!.GetValue<bool>(), Is.True);
        queued.Dequeue()();
        Assert.That(Json(backend, Get("/api/workspaces/bob/agent/loop"))["terminal"]!.GetValue<string>(), Is.EqualTo("Completed"));
    }

    [Test]
    public void Handle_ignoresLoopCompletionAfterCancel()
    {
        var queued = new Queue<Action>();
        var backend = FakeServerTestComposition.Backend((_, work) => queued.Enqueue(work));
        Assert.That(Run(backend, Put("/api/autonomy", """{"enabled":true}""")).Status, Is.EqualTo(204));
        Assert.That(Run(backend, Put("/api/workspaces/bob/agent/autonomy", """{"active":true}""")).Status, Is.EqualTo(204));
        Assert.That(Run(backend, Put("/api/workspaces/bob/agent/autonomy", """{"active":false}""")).Status, Is.EqualTo(204));
        queued.Dequeue()();
        Assert.That(Json(backend, Get("/api/workspaces/bob/agent/loop"))["terminal"]!.GetValue<string>(), Is.EqualTo("Cancelled"));
    }

    [Test]
    public void Handle_memberKindDefaultsToAuthorAndStoresAReviewer()
    {
        var backend = FakeServerTestComposition.Backend();

        var before = Json(backend, Get("/api/workspaces/bob/agent/member"));
        var saved = Json(backend, Put("/api/workspaces/bob/agent/member", """{"kind":"DevReviewer"}"""));
        var refused = Run(backend, Put("/api/workspaces/bob/agent/member", """{"kind":"Guest"}"""));
        var missing = Run(backend, Put("/api/workspaces/missing/agent/member", """{"kind":"Author"}"""));
        var unknown = Run(backend, Get("/api/workspaces/missing/agent/member"));

        Assert.Multiple(() =>
        {
            Assert.That(before["kind"]!.GetValue<string>(), Is.EqualTo("Author"));
            Assert.That(saved["kind"]!.GetValue<string>(), Is.EqualTo("DevReviewer"));
            Assert.That(refused.Status, Is.EqualTo(409));
            Assert.That(missing.Status, Is.EqualTo(404));
            Assert.That(unknown.Status, Is.EqualTo(404));
            Assert.That(before["systemPrompt"]!.GetValue<string>(), Does.StartWith("Edit the files"));
            Assert.That(before["defaultSystemPrompt"]!.GetValue<string>(), Is.EqualTo(before["systemPrompt"]!.GetValue<string>()));
        });
    }

    [Test]
    public void Handle_memberKindDefaultsToTheReviewItsRoleSupplies()
    {
        var backend = FakeServerTestComposition.Backend();

        Assert.Multiple(() =>
        {
            Assert.That(Json(backend, Get("/api/workspaces/hector/agent/member"))["kind"]!.GetValue<string>(), Is.EqualTo("DevReviewer"));
            Assert.That(Json(backend, Get("/api/workspaces/lucy/agent/member"))["kind"]!.GetValue<string>(), Is.EqualTo("PmReviewer"));
            Assert.That(Json(backend, Get("/api/workspaces/mia/agent/member"))["kind"]!.GetValue<string>(), Is.EqualTo("EpicManager"));
            Assert.That(Json(backend, Get("/api/workspaces/frank/agent/member"))["kind"]!.GetValue<string>(), Is.EqualTo("Author"));
        });
    }

    [Test]
    public void Handle_memberKindIsAuthorWhenTheDefinitionNamesNoReview()
    {
        var definition = FakeServerTestComposition.Definition();
        var agents = definition.Root["agents"]!.AsObject();
        agents.Remove("mia");
        agents["frank"]!.AsObject().Remove("session");
        agents["lucy"]!["session"]!.AsObject().Remove("role");
        agents["hector"]!["session"]!["role"]!.AsObject().Remove("review");
        var backend = new FakeBackendService(definition);
        var withoutAgents = FakeServerTestComposition.Definition();
        withoutAgents.Root.AsObject().Remove("agents");
        var bare = new FakeBackendService(withoutAgents);

        Assert.Multiple(() =>
        {
            foreach (var workspace in new[] { "mia", "frank", "lucy", "hector" })
                Assert.That(Json(backend, Get($"/api/workspaces/{workspace}/agent/member"))["kind"]!.GetValue<string>(), Is.EqualTo("Author"), workspace);
            Assert.That(Json(bare, Get("/api/workspaces/hector/agent/member"))["kind"]!.GetValue<string>(), Is.EqualTo("Author"));
        });
    }

    [Test]
    public void Handle_memberPromptsKeepCustomizationWhenTheKindChanges()
    {
        var backend = FakeServerTestComposition.Backend();
        Json(backend, Put("/api/workspaces/bob/agent/member", """{"kind":"Author","systemPrompt":"Ship the cards.","customizationPrompt":"Keep the comma."}"""));

        var changed = Json(backend, Put("/api/workspaces/bob/agent/member", """{"kind":"DevReviewer"}"""));

        Assert.Multiple(() =>
        {
            Assert.That(changed["kind"]!.GetValue<string>(), Is.EqualTo("DevReviewer"));
            Assert.That(changed["systemPrompt"]!.GetValue<string>(), Does.StartWith("Check that the change"));
            Assert.That(changed["customizationPrompt"]!.GetValue<string>(), Is.EqualTo("Keep the comma."));
            Assert.That(changed["defaultSystemPrompt"]!.GetValue<string>(), Is.EqualTo(changed["systemPrompt"]!.GetValue<string>()));
        });
    }

    [Test]
    public void Handle_memberPromptsRestoreTheKindDefaultAndClearEmptyCustomization()
    {
        var backend = FakeServerTestComposition.Backend();
        var saved = Json(backend, Put("/api/workspaces/bob/agent/member", """{"kind":"Author","systemPrompt":"Ship the cards.","customizationPrompt":"Keep the comma."}"""));
        var defaults = saved["defaultSystemPrompt"]!.GetValue<string>();
        Json(backend, Put("/api/workspaces/bob/agent/member", $$"""{"kind":"Author","systemPrompt":{{System.Text.Json.JsonSerializer.Serialize(defaults)}},"customizationPrompt":""}"""));

        var restored = Json(backend, Get("/api/workspaces/bob/agent/member"));
        var pm = Json(backend, Put("/api/workspaces/bob/agent/member", """{"kind":"PmReviewer"}"""));

        Assert.Multiple(() =>
        {
            Assert.That(restored["systemPrompt"]!.GetValue<string>(), Is.EqualTo(defaults));
            Assert.That(restored["customizationPrompt"]!.GetValue<string>(), Is.EqualTo(""));
            Assert.That(pm["kind"]!.GetValue<string>(), Is.EqualTo("PmReviewer"));
            Assert.That(pm["systemPrompt"]!.GetValue<string>(), Does.StartWith("You are the product reviewer"));
        });
    }

    [Test]
    public void Handle_autonomyLoopRoutesReturnNotFoundForUnknownWorkspaces()
    {
        var backend = FakeServerTestComposition.Backend();
        Assert.That(Run(backend, Get("/api/workspaces/missing/agent/loop")).Status, Is.EqualTo(404));
        Assert.That(Run(backend, Put("/api/workspaces/missing/agent/autonomy", """{"active":true}""")).Status, Is.EqualTo(404));
    }

    [Test]
    public void Handle_autonomyEnablementReadsJsonBooleansAndResets()
    {
        var backend = FakeServerTestComposition.Backend();
        Assert.That(Run(backend, Put("/api/autonomy", "")).Status, Is.EqualTo(204));
        Assert.That(Json(backend, Get("/api/autonomy"))["enabled"]!.GetValue<bool>(), Is.False);
        Assert.That(Run(backend, Put("/api/autonomy", "{not-json")).Status, Is.EqualTo(204));
        Assert.That(Run(backend, Put("/api/autonomy", """{"enabled":true}""")).Status, Is.EqualTo(204));
        Assert.That(Json(backend, Get("/api/autonomy"))["enabled"]!.GetValue<bool>(), Is.True);
        backend.Reset();
        Assert.That(Json(backend, Get("/api/autonomy"))["enabled"]!.GetValue<bool>(), Is.False);
    }

    [Test]
    public void Handle_autonomyMarksAgentAvailableFalseWhenEveryAgentIsDisabled()
    {
        var backend = FakeServerTestComposition.Backend();
        Json(backend, Post("/api/capabilities/disable/codex"));
        Json(backend, Post("/api/capabilities/disable/cursor"));
        Json(backend, Post("/api/capabilities/disable/claude"));
        var status = Json(backend, Get("/api/autonomy"));
        var agent = status["preconditions"]!.AsArray()
            .Single(item => item!["id"]!.GetValue<string>() == "agentAvailable")!;

        Assert.That(agent["satisfied"]!.GetValue<bool>(), Is.False);
        Assert.That(agent["remedy"]!.GetValue<string>(), Is.EqualTo("Enable an agent capability"));
    }

    [Test]
    public void Handle_agentSessionListsCurrentAndPriorSavedSessions()
    {
        var backend = FakeServerTestComposition.Backend();
        var sessions = Json(backend, Get("/api/workspaces/bob/agent"))["sessions"]!.AsArray();

        Assert.Multiple(() =>
        {
            Assert.That(sessions, Has.Count.EqualTo(2));
            Assert.That(sessions[0]!["sessionId"]!.GetValue<string>(), Is.EqualTo("demo-agent"));
            Assert.That(sessions[1]!["sessionId"]!.GetValue<string>(), Is.EqualTo("demo-prior"));
            Assert.That(sessions[1]!["agent"]!.GetValue<string>(), Is.EqualTo("Claude"));
        });
    }

    [Test]
    public void Handle_resumeMakesTheSavedSessionCurrent()
    {
        var backend = FakeServerTestComposition.Backend();
        var resumed = Json(backend, Post("/api/workspaces/bob/agent/sessions/demo-prior/resume"));

        Assert.Multiple(() =>
        {
            Assert.That(resumed["sessionId"]!.GetValue<string>(), Is.EqualTo("demo-prior"));
            Assert.That(resumed["agent"]!.GetValue<string>(), Is.EqualTo("claude"));
            Assert.That(resumed["state"]!.GetValue<string>(), Is.EqualTo("ready"));
            Assert.That(resumed["boundAgent"]!.GetValue<string>(), Is.EqualTo("Codex"));
            Assert.That(Run(backend, Post("/api/workspaces/bob/agent/sessions/missing/resume")).Status, Is.EqualTo(404));
        });
    }

    [Test]
    public void Handle_resumeReturnsNotFoundWhenTheWorkspaceOrPathIsInvalid()
    {
        var backend = FakeServerTestComposition.Backend();

        Assert.That(Run(backend, Post("/api/workspaces/missing/agent/sessions/demo-prior/resume")).Status, Is.EqualTo(404));
        Assert.That(Run(backend, Post("/api/workspaces/bob/agent/sessions/resume")).Status, Is.EqualTo(404));
        Assert.That(Run(backend, Post("/api/workspaces/bob/agent/sessions//resume")).Status, Is.EqualTo(404));
    }

    [Test]
    public void Handle_reviewSnapshotExportsTheBundledWorkspace()
    {
        var backend = FakeServerTestComposition.Backend();
        var response = Run(backend, Get("/api/workspaces/bob/review-snapshot"));

        Assert.Multiple(() =>
        {
            Assert.That(response.Status, Is.EqualTo(200));
            Assert.That(response.ContentType, Does.StartWith("text/html"));
            Assert.That(response.Body, Does.Contain("Bob"));
            Assert.That(response.Body, Does.Contain("Storefront"));
            Assert.That(response.Body, Does.Contain("Orders API"));
            Assert.That(response.Body, Does.Contain("<style>"));
            Assert.That(response.Body, Does.Contain("--au-color-canvas"));
            Assert.That(response.Body, Does.Contain("<h2>Screenshots</h2>"));
            Assert.That(response.Body, Does.Contain("<h2>Verification</h2>"));
            Assert.That(Run(backend, Get("/api/workspaces/missing/review-snapshot")).Status, Is.EqualTo(404));
        });
    }

    [Test]
    public void Handle_reviewSnapshotExposesAnEmptyScreenshotsSection()
    {
        var backend = FakeServerTestComposition.Backend();
        var response = Run(backend, Get("/api/workspaces/bob/review-snapshot"));

        Assert.Multiple(() =>
        {
            Assert.That(response.Body, Does.Contain("<h2>Screenshots</h2>"));
            Assert.That(response.Body, Does.Contain("No screenshots."));
        });
    }

    [Test]
    public void Handle_reviewSnapshotDefaultsKindAndProtocolWhenTheyAreOmitted()
    {
        const string json = """
            {"id":"fake","url":"http://127.0.0.1:9","displayName":"Demo","connection":{},"authentication":{},"entitlements":{},"workspaces":[{"id":"bob","displayName":"Bob","state":"Running","applications":["skip",{"name":"Storefront","state":"Running","allocatedPorts":["skip",{"variable":"WEB_PORT","allocatedPort":9100}]}]}]}
            """;
        var backend = new AgentUp.Desktop.Features.FakeServer.Services.FakeBackendService(
            new AgentUp.Desktop.Features.FakeServer.Providers.FakeServerDefinitionProvider().LoadJson(json));
        var html = Run(backend, Get("/api/workspaces/bob/review-snapshot")).Body;

        Assert.Multiple(() =>
        {
            Assert.That(html, Does.Contain("Process"));
            Assert.That(html, Does.Contain("http"));
            Assert.That(html, Does.Contain("9100"));
            Assert.That(html, Does.Contain("WEB_PORT"));
        });
    }

    [Test]
    public void Handle_cloneEmptyRepositoryAndOddQueries()
    {
        var backend = FakeServerTestComposition.Backend();
        var cloned = Json(backend, Post("/api/source-clones", """{"repository":""}"""));
        var events = Run(backend, Get("/api/workspaces/bob/agent/events").WithQuery("after=nope"));
        var file = Run(backend, Get("/api/workspaces/bob/git/file").WithQuery("path"));

        Assert.That(cloned["displayName"]!.GetValue<string>(), Is.EqualTo("cloned"));
        Assert.That(events.Body, Is.Empty);
        Assert.That(file.Status, Is.EqualTo(404));
        Assert.That(backend.ApplicationHtml(1), Is.Null);
        Assert.That(backend.ApplicationHtml(9100), Does.Contain("Harbor Shop"));
        Assert.That(Run(backend, Get("/api/workspaces/bob/unknown")).Status, Is.EqualTo(404));
        Assert.That(Run(backend, Get("/api/workspaces/tutorial/status")).Status, Is.EqualTo(404));
    }

    [Test]
    public void Handle_skipsWorkspacesWithoutIdsWhenCapturingTemplates()
    {
        var json = """
            {"id":"fake","url":"http://127.0.0.1:9","displayName":"Demo","connection":{},"authentication":{},"entitlements":{},"workspaces":[{},{"id":"bob","displayName":"Bob","state":"Stopped","applications":[]}]}
            """;
        var backend = new AgentUp.Desktop.Features.FakeServer.Services.FakeBackendService(
            new AgentUp.Desktop.Features.FakeServer.Providers.FakeServerDefinitionProvider().LoadJson(json));

        Assert.That(Run(backend, Post("/api/workspaces/bob/start")).Status, Is.EqualTo(204));
        Assert.That(Json(backend, Get("/api/workspaces/bob"))["applications"]!.AsArray(), Is.Empty);
    }

    [Test]
    public void Handle_checkingPhaseIgnoresAWorkspaceThatLeftStarting()
    {
        var queued = new Queue<Action>();
        var backend = FakeServerTestComposition.Backend((_, work) => queued.Enqueue(work));
        Assert.That(Run(backend, Post("/api/workspaces/bob/stop")).Status, Is.EqualTo(204));
        Assert.That(Run(backend, Post("/api/workspaces/bob/start")).Status, Is.EqualTo(204));
        queued.Dequeue()();
        Assert.That(Run(backend, Post("/api/workspaces/bob/stop")).Status, Is.EqualTo(204));
        queued.Dequeue()();
        Assert.That(Json(backend, Get("/api/workspaces/bob"))["state"]!.GetValue<string>(), Is.EqualTo("Stopped"));
    }

    [Test]
    public void Handle_agentPromptWithoutGitStillReplies()
    {
        var json = """
            {"id":"fake","url":"http://127.0.0.1:9","displayName":"Demo","connection":{},"authentication":{},"entitlements":{},"workspaces":[{"id":"bob","displayName":"Bob","state":"Running","applications":[]}],"agents":{"bob":{"session":{"agent":"claude","state":"ready"}}}}
            """;
        var backend = new AgentUp.Desktop.Features.FakeServer.Services.FakeBackendService(
            new AgentUp.Desktop.Features.FakeServer.Providers.FakeServerDefinitionProvider().LoadJson(json));
        var published = new List<string>();
        using var subscription = backend.SubscribeAgent("bob", item => published.Add(item.Type));

        Assert.That(Run(backend, Post("/api/workspaces/bob/agent/messages", """{"message":"hi"}""")).Status, Is.EqualTo(204));
        Assert.That(published, Does.Contain("session_update"));
        Assert.That(backend.AgentEventsAfter("bob", 0).Select(item => item.Payload.ToJsonString()),
            Has.Some.Contain("Harbor is running locally."));
    }

    [Test]
    public void Handle_servesThePickedQueueInTheOrderItWillBeWorked()
    {
        var backend = FakeServerTestComposition.Backend();

        var queue = Json(backend, Get("/api/tasks")).AsArray();

        Assert.Multiple(() =>
        {
            Assert.That(queue.Select(task => task!["number"]!.GetValue<int>()), Is.EqualTo(new[] { 44, 51, 48, 39, 36 }));
            Assert.That(queue[0]!["heldByWorkspaceId"]!.GetValue<string>(), Is.EqualTo("bob"));
            Assert.That(queue[1]!["targetWorkspaceId"]!.GetValue<string>(), Is.EqualTo("hector"));
        });
    }

    [Test]
    public void Handle_offersOnlyTheOpenIssuesThatAreNotQueuedYet()
    {
        var backend = FakeServerTestComposition.Backend();

        var offered = Json(backend, Get("/api/workspaces/bob/forge/issues")).AsArray();

        Assert.Multiple(() =>
        {
            Assert.That(offered.Select(issue => issue!["number"]!.GetValue<int>()), Is.EqualTo(new[] { 57, 58, 61 }));
            Assert.That(offered.Select(issue => issue!["id"]!.GetValue<string>()), Has.None.EqualTo("I-44"));
        });
    }

    [Test]
    public void Handle_picksATaskSourceIssueWhenNoWorkspaceIsNamed()
    {
        var backend = FakeServerTestComposition.Backend();

        Run(backend, Post("/api/tasks", """{"issueId":"I-57"}"""));

        Assert.Multiple(() =>
        {
            Assert.That(Json(backend, Get("/api/tasks")).AsArray()[^1]!["number"]!.GetValue<int>(), Is.EqualTo(57));
            Assert.That(
                Json(backend, Get("/api/task-source/issues")).AsArray().Select(issue => issue!["number"]!.GetValue<int>()),
                Is.EqualTo(new[] { 58, 61 }));
        });
    }

    [Test]
    public void Handle_picksAnIssueOntoTheBackOfTheQueueAndStopsOfferingIt()
    {
        var backend = FakeServerTestComposition.Backend();

        Run(backend, Post("/api/tasks", """{"workspaceId":"bob","issueId":"I-57"}"""));

        Assert.Multiple(() =>
        {
            Assert.That(Json(backend, Get("/api/tasks")).AsArray()[^1]!["number"]!.GetValue<int>(), Is.EqualTo(57));
            Assert.That(
                Json(backend, Get("/api/workspaces/bob/forge/issues")).AsArray()
                    .Select(issue => issue!["number"]!.GetValue<int>()),
                Is.EqualTo(new[] { 58, 61 }));
        });
    }

    [Test]
    public void Handle_movesATaskToThePositionItWasDraggedTo()
    {
        var backend = FakeServerTestComposition.Backend();

        var moved = Run(backend, new FakeBackendRequestDtoBuilder()
            .Put("/api/tasks/example/repository/I-44/position", """{"index":2}"""));

        Assert.Multiple(() =>
        {
            Assert.That(moved.Status, Is.EqualTo(204));
            Assert.That(
                Json(backend, Get("/api/tasks")).AsArray().Select(task => task!["number"]!.GetValue<int>()),
                Is.EqualTo(new[] { 51, 48, 44, 39, 36 }));
        });
    }

    [Test]
    public void Handle_parksATaskAtTheEndWhenTheDragOvershootsTheQueue()
    {
        var backend = FakeServerTestComposition.Backend();

        Run(backend, new FakeBackendRequestDtoBuilder()
            .Put("/api/tasks/example/repository/I-51/position", """{"index":99}"""));

        Assert.That(
            Json(backend, Get("/api/tasks")).AsArray().Select(task => task!["number"]!.GetValue<int>()),
            Is.EqualTo(new[] { 44, 48, 39, 36, 51 }));
    }

    [Test]
    public void Handle_refusesAMoveThatNamesNoPosition()
    {
        // Every unknown verb answered 204 once, so a reorder the Demo never applied still read as
        // a success and the queue simply did not move.
        var backend = FakeServerTestComposition.Backend();

        var refused = Run(backend, new FakeBackendRequestDtoBuilder()
            .Put("/api/tasks/example/repository/I-44/position"));

        Assert.That(refused.Status, Is.EqualTo(404));
    }

    [Test]
    public void Handle_pointsATaskAtAWorkspace()
    {
        var backend = FakeServerTestComposition.Backend();

        Run(backend, new FakeBackendRequestDtoBuilder()
            .Put("/api/tasks/example/repository/I-48/target", """{"workspaceId":"lucy"}"""));

        Assert.That(
            Json(backend, Get("/api/tasks")).AsArray()
                .First(task => task!["number"]!.GetValue<int>() == 48)!["targetWorkspaceId"]!.GetValue<string>(),
            Is.EqualTo("lucy"));
    }

    [Test]
    public void Handle_offersADequeuedTaskBackAmongTheOpenIssues()
    {
        // The Demo once listed the queued issues nowhere else, so taking one out of the queue put
        // it nowhere at all: it vanished from the screen and could never be picked again.
        var backend = FakeServerTestComposition.Backend();
        var before = Json(backend, Get("/api/workspaces/bob/forge/issues")).AsArray()
            .Select(issue => issue!["number"]!.GetValue<int>()).ToList();

        Run(backend, new FakeBackendRequestDtoBuilder().Delete("/api/tasks/example/repository/I-51"));

        var after = Json(backend, Get("/api/workspaces/bob/forge/issues")).AsArray()
            .Select(issue => issue!["number"]!.GetValue<int>()).ToList();

        Assert.Multiple(() =>
        {
            Assert.That(before, Does.Not.Contain(51));
            Assert.That(after, Does.Contain(51));
        });
    }

    [Test]
    public void Handle_picksADequeuedTaskIntoTheQueueAgain()
    {
        var backend = FakeServerTestComposition.Backend();
        Run(backend, new FakeBackendRequestDtoBuilder().Delete("/api/tasks/example/repository/I-51"));

        Run(backend, Post("/api/tasks", """{"workspaceId":"bob","issueId":"I-51"}"""));

        Assert.That(
            Json(backend, Get("/api/tasks")).AsArray().Select(task => task!["number"]!.GetValue<int>()),
            Is.EqualTo(new[] { 44, 48, 39, 36, 51 }));
    }

    [Test]
    public void Handle_refusesToRemoveATaskAWorkspaceIsCarrying()
    {
        var backend = FakeServerTestComposition.Backend();

        var refused = Run(backend, new FakeBackendRequestDtoBuilder().Delete("/api/tasks/example/repository/I-44"));

        Assert.Multiple(() =>
        {
            Assert.That(refused.Status, Is.EqualTo(409));
            Assert.That(Json(backend, Get("/api/tasks")).AsArray(), Has.Count.EqualTo(5));
        });
    }

    [Test]
    public void Handle_releasesAHeldTaskAndThenLetsItBeRemoved()
    {
        var backend = FakeServerTestComposition.Backend();

        Run(backend, Post("/api/tasks/example/repository/I-44/release"));
        var removed = Run(backend, new FakeBackendRequestDtoBuilder().Delete("/api/tasks/example/repository/I-44"));

        Assert.Multiple(() =>
        {
            Assert.That(removed.Status, Is.EqualTo(204));
            Assert.That(Json(backend, Get("/api/tasks")).AsArray(), Has.Count.EqualTo(4));
        });
    }

    [Test]
    public void Handle_refusesToPickWithoutAnIssueOrAReadableSource()
    {
        var backend = FakeServerTestComposition.Backend();
        Run(backend, new FakeBackendRequestDtoBuilder().Delete("/api/task-source"));

        Assert.Multiple(() =>
        {
            Assert.That(Run(backend, Post("/api/tasks", """{"workspaceId":"bob"}""")).Status, Is.EqualTo(404));
            Assert.That(Run(backend, Post("/api/tasks", """{"issueId":"I-57"}""")).Status, Is.EqualTo(404));
            Assert.That(Run(backend, Post("/api/tasks", null)).Status, Is.EqualTo(404));
        });
    }

    [Test]
    public void Handle_refusesToPickAnIssueTheRepositoryDoesNotHaveOpen()
    {
        var backend = FakeServerTestComposition.Backend();

        var refused = Run(backend, Post("/api/tasks", """{"workspaceId":"bob","issueId":"nope"}"""));

        Assert.That(refused.Status, Is.EqualTo(404));
    }

    [Test]
    public void Handle_reportsAChangeToATaskThatIsNotQueued()
    {
        var backend = FakeServerTestComposition.Backend();

        Assert.Multiple(() =>
        {
            Assert.That(Run(backend, new FakeBackendRequestDtoBuilder().Delete("/api/tasks/example/repository/nope")).Status,
                Is.EqualTo(404));
            Assert.That(Run(backend, Post("/api/tasks/example/repository/nope/release")).Status, Is.EqualTo(404));
            Assert.That(Run(backend, new FakeBackendRequestDtoBuilder().Delete("/api/tasks/example")).Status,
                Is.EqualTo(404));
        });
    }

    [Test]
    public void Handle_acceptsArrangingAQueuedTask()
    {
        var backend = FakeServerTestComposition.Backend();

        Assert.Multiple(() =>
        {
            Assert.That(Run(backend, Put("/api/tasks/example/repository/I-48/position", """{"index":0}""")).Status,
                Is.EqualTo(204));
            Assert.That(Run(backend, Put("/api/tasks/example/repository/I-48/target", """{"workspaceId":"lucy"}""")).Status,
                Is.EqualTo(204));
        });
    }

    [Test]
    public void Handle_offersAWorkspaceTheDefinitionSaysNothingAboutNoIssues()
    {
        var backend = FakeServerTestComposition.Backend();

        Assert.That(Json(backend, Get("/api/workspaces/stranger/forge/issues")).AsArray(), Is.Empty);
    }

    [Test]
    public void Handle_listsStorefrontValidationFlowsAndLoadsOneById()
    {
        var backend = FakeServerTestComposition.Backend();
        var listed = Json(backend, Get("/api/workspaces/bob/validation-flows").WithQuery("application=Storefront")).AsArray();
        var orders = Json(backend, Get("/api/workspaces/bob/validation-flows").WithQuery("application=Orders%20API")).AsArray();
        var flow = Json(backend, Get("/api/workspaces/bob/validation-flows/checkout-featured-goods"));

        Assert.That(listed, Has.Count.EqualTo(3));
        Assert.That(listed[0]!["name"]!.GetValue<string>(), Is.EqualTo("Checkout featured goods"));
        Assert.That(listed[1]!["name"]!.GetValue<string>(), Is.EqualTo("Checkout tote and lamp"));
        Assert.That(orders, Has.Count.EqualTo(3));
        Assert.That(orders[0]!["name"]!.GetValue<string>(), Is.EqualTo("Pack the open ticket"));
        Assert.That(flow["id"]!.GetValue<string>(), Is.EqualTo("checkout-featured-goods"));
        Assert.That(Run(backend, Get("/api/workspaces/bob/validation-flows/missing")).Status, Is.EqualTo(404));
    }

    [Test]
    public void Handle_bundledFlowsActThenAssertOnStorefrontAndOrders()
    {
        var backend = FakeServerTestComposition.Backend();
        var all = Json(backend, Get("/api/workspaces/bob/validation-flows")).AsArray();

        Assert.Multiple(() =>
        {
            Assert.That(all, Has.Count.EqualTo(6));
            Assert.That(all.Count(item => item?["application"]?.GetValue<string>() == "Storefront"), Is.EqualTo(3));
            Assert.That(all.Count(item => item?["application"]?.GetValue<string>() == "Orders API"), Is.EqualTo(3));
            Assert.That(all.All(HasActThenAssertSteps), Is.True);
            Assert.That(backend.ApplicationHtml(9100), Does.Contain("Reset catalog"));
            Assert.That(backend.ApplicationHtml(9101), Does.Contain("Pack order"));
        });
    }

    private static bool HasActThenAssertSteps(JsonNode? item)
    {
        var steps = item?["steps"]?.AsArray();
        return steps is { Count: > 0 }
            && steps.All(step =>
                step?["action"] is not null
                && (step["expectations"]?.AsArray().Count ?? 0) > 0);
    }

    [Test]
    public void Handle_servesInventoryDatabaseCatalogAndDefaultTableQuery()
    {
        var backend = FakeServerTestComposition.Backend();
        var names = Json(backend, Get("/api/workspaces/bob/applications/Inventory/database/databases"));
        var tables = Json(backend, Get("/api/workspaces/bob/applications/Inventory/database/tables").WithQuery("database=harbor"));
        var query = Json(backend, Post(
            "/api/workspaces/bob/applications/Inventory/database/query",
            """{"database":"harbor","sql":"SELECT * FROM products LIMIT 50"}"""));

        Assert.That(names["databases"]!.AsArray()[0]!.GetValue<string>(), Is.EqualTo("harbor"));
        Assert.That(tables["tables"]!.AsArray().Select(item => item!.GetValue<string>()), Does.Contain("products"));
        Assert.That(query["columns"]!.AsArray()[1]!.GetValue<string>(), Is.EqualTo("name"));
        Assert.That(query["rows"]!.AsArray(), Has.Count.EqualTo(3));
        Assert.That(Run(backend, Get("/api/workspaces/bob/applications/Storefront/database/databases")).Status, Is.EqualTo(404));
    }

    [Test]
    public void Handle_listsNestedValidationFlowsAndQuotedInventoryQueries()
    {
        var backend = FakeServerTestComposition.Backend();
        var nested = Json(backend, Get("/api/workspaces/bob/applications/Storefront/validation-flows")).AsArray();
        var all = Json(backend, Get("/api/workspaces/bob/validation-flows")).AsArray();
        var quoted = Json(backend, Post(
            "/api/workspaces/bob/applications/Inventory/database/query",
            """{"database":"harbor","sql":"SELECT * FROM \"orders\" LIMIT 50"}"""));
        var missingTable = Json(backend, Post(
            "/api/workspaces/bob/applications/Inventory/database/query",
            """{"database":"harbor","sql":"SELECT 1"}"""));

        Assert.That(nested, Has.Count.EqualTo(3));
        Assert.That(all, Has.Count.EqualTo(6));
        Assert.That(quoted["columns"]!.AsArray()[1]!.GetValue<string>(), Is.EqualTo("status"));
        Assert.That(quoted["rows"]!.AsArray(), Has.Count.EqualTo(2));
        Assert.That(missingTable["columns"]!.AsArray(), Is.Empty);
        Assert.That(Run(backend, Get("/api/workspaces/bob/applications/Inventory/database/query")).Status, Is.EqualTo(404));
        var unknownDb = Json(backend, Get("/api/workspaces/bob/applications/Inventory/database/tables").WithQuery("database=missing"));
        Assert.That(unknownDb["tables"]!.AsArray(), Is.Empty);
    }

    [Test]
    public void Handle_returnsNotFoundWhenADatabaseAppHasNoCatalog()
    {
        var backend = BackendFromJson("""
            {"id":"fake","url":"http://127.0.0.1:9","displayName":"Demo","connection":{},"authentication":{},"entitlements":{},"workspaces":[{"id":"bob","displayName":"Bob","state":"Running","applications":[{"name":"Inventory","database":true}]}]}
            """);

        Assert.That(
            Run(backend, Get("/api/workspaces/bob/applications/Inventory/database/databases")).Status,
            Is.EqualTo(404));
    }

    [Test]
    public void Handle_returnsNotFoundForUnknownDatabaseActionsAndApps()
    {
        var backend = FakeServerTestComposition.Backend();

        Assert.That(Run(backend, Get("/api/workspaces/bob/applications/Inventory/database/schema")).Status, Is.EqualTo(404));
        Assert.That(Run(backend, Get("/api/workspaces/bob/applications/Missing/database/databases")).Status, Is.EqualTo(404));
        Assert.That(Run(backend, Get("/api/workspaces/missing/applications/Inventory/database/databases")).Status, Is.EqualTo(404));
        Assert.That(Run(backend, Get("/api/workspaces/bob/other/database/databases")).Status, Is.EqualTo(404));
    }

    [Test]
    public void Handle_queryWithoutSqlOrEscapedQuotesReturnsEmptyColumns()
    {
        var backend = FakeServerTestComposition.Backend();
        var noSql = Json(backend, Post(
            "/api/workspaces/bob/applications/Inventory/database/query",
            """{"database":"harbor"}"""));
        var escaped = Json(backend, Post(
            "/api/workspaces/bob/applications/Inventory/database/query",
            """{"database":"harbor","sql":"SELECT * FROM \"ord\"\"ers\""}"""));
        var tables = Json(backend, Get("/api/workspaces/bob/applications/Inventory/database/tables"));

        Assert.That(noSql["columns"]!.AsArray(), Is.Empty);
        Assert.That(escaped["columns"]!.AsArray(), Is.Empty);
        Assert.That(tables["tables"]!.AsArray(), Is.Empty);
    }

    [Test]
    public void Handle_listsNoValidationFlowsWhenTheDefinitionOmitsThem()
    {
        var backend = BackendFromJson("""
            {"id":"fake","url":"http://127.0.0.1:9","displayName":"Demo","connection":{},"authentication":{},"entitlements":{},"workspaces":[{"id":"bob","displayName":"Bob","state":"Running","applications":[]}]}
            """);

        Assert.That(Json(backend, Get("/api/workspaces/bob/validation-flows")).AsArray(), Is.Empty);
        Assert.That(Run(backend, Get("/api/workspaces/bob/validation-flows/checkout-featured-goods")).Status, Is.EqualTo(404));
    }

    [Test]
    public void Handle_ignoresValidationFlowsForOtherWorkspacesAndBareNestedPaths()
    {
        var backend = FakeServerTestComposition.Backend();
        var bare = Json(backend, Get("/api/workspaces/bob/applications/validation-flows")).AsArray();
        var other = Json(backend, Get("/api/workspaces/bob/other/validation-flows")).AsArray();
        var encoded = Json(backend, Get("/api/workspaces/bob/applications/Orders%20API/validation-flows")).AsArray();

        Assert.That(bare, Has.Count.EqualTo(6));
        Assert.That(other, Has.Count.EqualTo(6));
        Assert.That(encoded, Has.Count.EqualTo(3));
    }

    [Test]
    public void Handle_skipsDatabaseCatalogsThatDoNotMatchTheWorkspace()
    {
        var backend = BackendFromJson("""
            {"id":"fake","url":"http://127.0.0.1:9","displayName":"Demo","connection":{},"authentication":{},"entitlements":{},"workspaces":[{"id":"bob","displayName":"Bob","state":"Running","applications":[{"name":"Inventory","database":true},{"name":"Ledger","database":true}]}],"databases":[{"workspaceId":"other","application":"Inventory","names":["harbor"]},{"workspaceId":"bob","application":"Ledger","names":["books"]}]}
            """);

        Assert.That(Run(backend, Get("/api/workspaces/bob/applications/Inventory/database/databases")).Status, Is.EqualTo(404));
        Assert.That(
            Json(backend, Get("/api/workspaces/bob/applications/Ledger/database/databases"))["databases"]!.AsArray()[0]!.GetValue<string>(),
            Is.EqualTo("books"));
    }

    [Test]
    public void Handle_treatsIncompleteDefinitionRowsAsMissing()
    {
        var backend = BackendFromJson("""
            {"id":"fake","url":"http://127.0.0.1:9","displayName":"Demo","connection":{},"authentication":{},"entitlements":{},"workspaces":[{"id":"bob","displayName":"Bob","state":"Running","applications":[{"name":"Inventory","database":true},{"name":"Bare"},{}]},{"id":"empty-apps","displayName":"Empty"}],"validationFlows":[{},{"id":"orphan","workspaceId":"other"},{"workspaceId":"bob"}],"databases":[{},{"workspaceId":"bob","application":"Inventory","names":["harbor"]}]}
            """);

        Assert.That(Run(backend, Get("/api/workspaces/bob/applications/Bare/database/databases")).Status, Is.EqualTo(404));
        Assert.That(Run(backend, Get("/api/workspaces/empty-apps/applications/Inventory/database/databases")).Status, Is.EqualTo(404));
        Assert.That(Json(backend, Get("/api/workspaces/bob/validation-flows").WithQuery("application=Storefront")).AsArray(), Is.Empty);
        Assert.That(Run(backend, Get("/api/workspaces/bob/validation-flows/orphan")).Status, Is.EqualTo(404));
        Assert.That(
            Json(backend, Get("/api/workspaces/bob/applications/Inventory/database/tables").WithQuery("database=harbor"))["tables"]!.AsArray(),
            Is.Empty);
        Assert.That(
            Json(backend, Post("/api/workspaces/bob/applications/Inventory/database/query", "{}"))["columns"]!.AsArray(),
            Is.Empty);
        Assert.That(
            Json(backend, Post(
                "/api/workspaces/bob/applications/Inventory/database/query",
                """{"database":"harbor","sql":"SELECT * FROM products"}"""))["columns"]!.AsArray(),
            Is.Empty);
    }

    [Test]
    public void Handle_filesServeTheRepositoryAFolderAtATimeAndSaveIntoGit()
    {
        var backend = FakeServerTestComposition.Backend();
        var top = Json(backend, Get("/api/workspaces/bob/files/directory"));
        var opened = Json(backend, Get("/api/workspaces/bob/files/file").WithQuery("?path=README.md"));

        var saved = Run(backend, Put("/api/workspaces/bob/files/file", new JsonObject
        {
            ["path"] = "README.md",
            ["content"] = opened["content"]!.GetValue<string>() + "Edited in the Demo.\n",
            ["version"] = opened["version"]!.GetValue<string>(),
        }.ToJsonString()));

        var apps = top["entries"]!.AsArray().Single(entry => entry!["name"]!.GetValue<string>() == "apps")!;
        Assert.That(apps["changedFiles"]!.GetValue<int>(), Is.EqualTo(2));
        Assert.That(saved.Status, Is.EqualTo(200));
        Assert.That(Json(backend, Get("/api/workspaces/bob/git/changes"))["fileCount"]!.GetValue<int>(), Is.EqualTo(3));
    }

    [Test]
    public void Handle_filesRefuseAStaleSave()
    {
        var backend = FakeServerTestComposition.Backend();

        var saved = Run(backend, Put("/api/workspaces/bob/files/file", """{"path":"README.md","content":"mine","version":"demo-stale"}"""));

        Assert.That(saved.Status, Is.EqualTo(409));
        Assert.That(JsonNode.Parse(saved.Body!)!["title"]!.GetValue<string>(), Is.EqualTo("File changed on the Server"));
    }

    [TestCase("GET", "/api/workspaces/missing/files/directory")]
    [TestCase("GET", "/api/workspaces/missing/files/file")]
    [TestCase("PUT", "/api/workspaces/missing/files/file")]
    public void Handle_filesAreNotFoundForAnUnknownWorkspace(string method, string path)
    {
        var request = method == "PUT" ? Put(path, "{}") : Get(path).WithQuery("?path=README.md");

        Assert.That(Run(FakeServerTestComposition.Backend(), request).Status, Is.EqualTo(404));
    }

    private static AgentUp.Desktop.Features.FakeServer.Services.FakeBackendService BackendFromJson(string json)
        => new(new AgentUp.Desktop.Features.FakeServer.Providers.FakeServerDefinitionProvider().LoadJson(json));

    private static FakeBackendRequestDtoBuilder Get(string path) => new FakeBackendRequestDtoBuilder().Get(path);

    private static FakeBackendRequestDtoBuilder Post(string path, string? body = null)
        => new FakeBackendRequestDtoBuilder().Post(path, body);

    private static FakeBackendRequestDtoBuilder Put(string path, string? body = null)
        => new FakeBackendRequestDtoBuilder().Put(path, body);

    private static AgentUp.Desktop.Features.FakeServer.DTOs.FakeBackendResponseDto Run(
        AgentUp.Desktop.Features.FakeServer.Services.FakeBackendService backend,
        FakeBackendRequestDtoBuilder request)
        => backend.Handle(request.Build());

    private static JsonNode Json(
        AgentUp.Desktop.Features.FakeServer.Services.FakeBackendService backend,
        FakeBackendRequestDtoBuilder request)
        => JsonNode.Parse(Run(backend, request).Body!)!;
}
