using AgentUp.Server.Features.ExternalAccess.Controllers;
using AgentUp.Server.Features.ExternalAccess.Interfaces;
using AgentUp.Server.Features.ExternalAccess.Providers;
using AgentUp.Server.Features.ExternalAccess.Services;
using System.Text.Json.Serialization;
using AgentUp.CommitPolicy.Features.CommitPolicy.Providers;
using AgentUp.Capabilities.Common.Features.NixRuntime.Controllers;
using AgentUp.Capabilities.Common.Features.NixRuntime.Providers;
using AgentUp.Capabilities.Common.Features.NixRuntime.Services;
using AgentUp.Server.Features.Training.Controllers;
using AgentUp.Server.Features.TaskSource.Interfaces;
using AgentUp.Server.Features.TaskSource.Providers;
using AgentUp.Server.Features.TaskSource.Services;
using AgentUp.Server.Features.TaskSource.Controllers;
using AgentUp.Server.Features.Training.Interfaces;
using AgentUp.Server.Features.Training.Providers;
using AgentUp.Server.Features.Training.Services;
using AgentUp.Server.Features.ApplicationProxy.Controllers;
using AgentUp.Server.Features.ApplicationProxy.Interfaces;
using AgentUp.Server.Features.ApplicationProxy.Providers;
using AgentUp.Server.Features.ApplicationProxy.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.HttpOverrides;
using AgentUp.Server.Features.Applications.Controllers;
using AgentUp.Server.Features.Authentication.Controllers;
using AgentUp.Server.Features.Authentication.Providers;
using AgentUp.Server.Features.Authentication.Interfaces;
using AgentUp.Server.Features.Authentication.Services;
using AgentUp.Server.Features.Connection.Providers;
using AgentUp.Server.Features.Connection.Services;
using AgentUp.Server.Features.Entitlements.Providers;
using AgentUp.Server.Features.Entitlements.Services;
using AgentUp.Server.Features.Applications.Providers;
using AgentUp.Server.Features.Applications.Services;
using AgentUp.Server.Features.Agents.Controllers;
using AgentUp.Server.Features.Agents.Interfaces;
using AgentUp.Server.Features.Agents.Models;
using AgentUp.Server.Features.Agents.Providers;
using AgentUp.Server.Features.Agents.Services;
using AgentUp.Server.Features.Audit.Controllers;
using AgentUp.Server.Features.Security.Controllers;
using AgentUp.Server.Features.Security.Interfaces;
using AgentUp.Server.Features.Security.Providers;
using AgentUp.Server.Features.Security.Services;
using AgentUp.Server.Features.Audit.Interfaces;
using AgentUp.Server.Features.Audit.Providers;
using AgentUp.Server.Features.Audit.Repositories;
using AgentUp.Server.Features.Audit.Services;
using AgentUp.Server.Features.Capabilities.Controllers;
using AgentUp.Server.Features.Capabilities.Interfaces;
using AgentUp.Server.Features.Capabilities.Providers;
using AgentUp.Server.Features.Capabilities.Services;
using AgentUp.Server.Features.Browser.Controllers;
using AgentUp.Browser.Streaming.Interfaces;
using AgentUp.Server.Features.Browser.Providers;
using AgentUp.Browser.Streaming;
using AgentUp.Server.Features.Browser.Services;
using AgentUp.Server.Features.ServiceControl.Interfaces;
using AgentUp.Server.Features.TraySession.Services;
using AgentUp.Server.Features.Commits.Controllers;
using AgentUp.Server.Features.Verification.Controllers;
using AgentUp.Server.Features.Verification.Services;
using AgentUp.Verification.Features.Verification.Interfaces;
using AgentUp.Verification.Features.Verification.Providers;
using AgentUp.Verification.Features.Verification.Services;
using AgentUp.Server.Features.Commits.Interfaces;
using AgentUp.Server.Features.Commits.Providers;
using AgentUp.Server.Features.Commits.Services;
using AgentUp.Server.Features.Database.Controllers;
using AgentUp.Server.Features.Database.Interfaces;
using AgentUp.Server.Features.Database.Providers;
using AgentUp.Server.Features.Database.Services;
using AgentUp.Server.Features.DesktopApplications.Controllers;
using AgentUp.Server.Features.DesktopApplications.Interfaces;
using AgentUp.Server.Features.DesktopApplications.Providers;
using AgentUp.Server.Features.DesktopApplications.Services;
using AgentUp.Server.Features.Diagnostics.Controllers;
using AgentUp.Server.Features.Diagnostics.Providers;
using AgentUp.Server.Features.Diagnostics.Services;
using AgentUp.Server.Features.Forge.Controllers;
using AgentUp.Server.Features.Forge.Interfaces;
using AgentUp.Server.Features.Forge.Providers;
using AgentUp.Server.Features.Forge.Services;
using AgentUp.Server.Features.Files.Interfaces;
using AgentUp.Server.Features.Files.Providers;
using AgentUp.Server.Features.Files.Services;
using AgentUp.Server.Features.Git.Controllers;
using AgentUp.Server.Features.Git.Interfaces;
using AgentUp.Server.Features.Git.Providers;
using AgentUp.Server.Features.Git.Services;
using AgentUp.Server.Features.Metrics.Services;
using AgentUp.Server.Features.Orchestration.Controllers;
using AgentUp.Server.Features.Orchestration.Interfaces;
using AgentUp.Server.Features.Orchestration.Providers;
using AgentUp.Server.Features.Orchestration.Services;
using AgentUp.Server.Features.Ports.Controllers;
using AgentUp.Server.Features.Ports.Interfaces;
using AgentUp.Server.Features.Ports.Providers;
using AgentUp.Server.Features.Ports.Services;
using AgentUp.Server.Features.Processes.Controllers;
using AgentUp.Server.Features.Processes.Interfaces;
using AgentUp.Server.Features.Processes.Providers;
using AgentUp.Server.Features.Processes.Repositories;
using AgentUp.Server.Features.Processes.Services;
using AgentUp.Server.Features.SourceClones.Interfaces;
using AgentUp.Server.Features.SourceClones.Providers;
using AgentUp.Server.Features.SourceClones.Services;
using AgentUp.Server.Features.Workspaces.Controllers;
using AgentUp.Server.Features.Validation.Controllers;
using AgentUp.Server.Features.Validation.Interfaces;
using AgentUp.Server.Features.Validation.Providers;
using AgentUp.Server.Features.Validation.Repositories;
using AgentUp.Server.Features.Validation.Services;
using AgentUp.Server.Features.Workspaces.Interfaces;
using AgentUp.Server.Features.Workspaces.Models;
using AgentUp.Server.Features.Workspaces.Providers;
using AgentUp.Server.Features.Workspaces.Repositories;
using AgentUp.Server.Features.Workspaces.Services;
using AgentUp.Server.Shared.Providers;
using AgentUp.Verification.Shared.Providers;

namespace AgentUp.Server.Composition;

public static class ServiceRegistration
{
    public static bool TryRunSandboxBridge(IReadOnlyList<string> args, out int exitCode)
        => AgentSandboxLoopbackBridge.TryRun(args, out exitCode);

    public static void Configure(WebApplicationBuilder builder, string dataDir)
    {
        ExternalBearerSigningKeyProvider.ValidateConfiguration(builder.Configuration);
        builder.Services.AddControllers(options => options.Conventions.Add(new OperationPermissionConvention()))
            .AddApplicationPart(typeof(ServiceRegistration).Assembly)
            .AddJsonOptions(opts =>
                opts.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()));
        builder.Services.AddEndpointsApiExplorer();
        builder.Services.AddSwaggerGen();
        builder.Services.AddSingleton<AuthenticationProvider>();
        builder.Services.AddSingleton<AuthenticationModeProvider>();
        builder.Services.AddSingleton<LocalAdministratorCredentialValidator>();
        builder.Services.AddHttpClient<ExternalBearerSigningKeyProvider>();
        builder.Services.AddSingleton<ExternalBearerCredentialValidator>();
        builder.Services.AddSingleton<CredentialValidationService>();
        builder.Services.AddSingleton<AuthenticationService>();
        builder.Services.AddSingleton<IBoundWorkspaceCatalog, BoundWorkspaceCatalog>();
        builder.Services.AddSingleton<McpWorkspaceSchemaProvider>();
        builder.Services.AddSingleton<McpWorkspaceArgumentBinder>();
        builder.Services.AddSingleton<IMcpWorkspaceBindingFilterProvider, McpWorkspaceBindingFilterProvider>();
        builder.Services.AddSingleton<McpWorkspaceBindingService>();
        builder.Services.AddSingleton<McpWorkspaceBindingController>();
        builder.Services.AddSingleton<IMcpToolPermissionFilterProvider, McpToolPermissionFilterProvider>();
        builder.Services.AddSingleton<McpToolPermissionService>();
        builder.Services.AddSingleton<McpToolPermissionController>();
        builder.Services.AddTransient<IWorkspaceBindingMiddleware, WorkspaceBindingMiddleware>();
        builder.Services.AddSingleton<ConnectionMetadataProvider>();
        builder.Services.AddSingleton<ConnectionService>();
        builder.Services.AddSingleton<SelfHostedEntitlementsProvider>();
        builder.Services.AddSingleton<EntitlementsService>();
        builder.Services.AddTransient<IMcpNetworkRestrictionMiddleware, McpNetworkRestrictionMiddleware>();
        builder.Services.AddTransient<IAgentSocketGateMiddleware, AgentSocketGateMiddleware>();
        builder.Services.AddTransient<IAgentMcpSessionMiddleware, AgentMcpSessionMiddleware>();
        var mcpRemoteAccess = new McpRemoteAccessProvider(builder.Configuration);
        var mcpResourceMetadata = new McpProtectedResourceMetadataProvider(builder.Configuration);
        builder.Services.AddSingleton(mcpRemoteAccess);
        builder.Services.AddSingleton<IMcpRemoteAccess>(mcpRemoteAccess);
        builder.Services.AddHttpContextAccessor();
        builder.Services.AddSingleton<IAuthorizationHandler, McpEndpointAuthorizationHandler>();
        var authentication = builder.Services.AddAuthentication(AgentUpAuthenticationHandler.SchemeName)
            .AddScheme<Microsoft.AspNetCore.Authentication.AuthenticationSchemeOptions, AgentUpAuthenticationHandler>(
                AgentUpAuthenticationHandler.SchemeName, _ => { });
        // RFC 9728 metadata only makes sense once remote MCP is on and an issuer names the
        // authorization server; without both, /.well-known/oauth-protected-resource stays absent.
        if (mcpRemoteAccess.IsEnabled && mcpResourceMetadata.IsConfigured)
            authentication.AddMcp(options => options.ResourceMetadata = mcpResourceMetadata.Create());
        builder.Services.AddAuthorization(options =>
        {
            OperationAuthorization.Configure(options);
            McpEndpointAuthorization.Configure(options);
        });
        builder.Services.AddCors(options => options.AddPolicy(
            WebClientOriginProvider.PolicyName,
            policy => policy
                .SetIsOriginAllowed(WebClientOriginProvider.IsAllowed)
                .AllowAnyHeader()
                .AllowAnyMethod()));
#pragma warning disable MCP9004 // Legacy SSE is intentionally enabled for trusted local compatibility clients.
        builder.Services.AddMcpServer(options =>
        {
            options.ServerInstructions = AgentUpMcpGuidance.ServerInstructions;
        })
            .WithHttpTransport(options =>
            {
                options.Stateless = false;
                options.EnableLegacySse = true;
                options.ConfigureSessionOptions = (context, serverOptions, ct) =>
                    context.RequestServices.GetRequiredService<McpEndpointSessionProvider>()
                        .ConfigureAsync(context, serverOptions, ct);
            })
            .WithTools<OrchestrationMcpTools>()
            .WithTools<CommitQueueMcpTools>()
            .WithTools<VerificationMcpTools>()
            .WithTools<BrowserMcpTools>()
            .WithTools<SecurityMcpTools>()
            .WithTools<DesktopMcpTools>()
            .WithTools<ValidationMcpTools>()
            .WithTools<AuditMcpTools>()
            .WithTools<WorkspaceReviewSnapshotMcpTools>()
            .WithTools<DiagnosticsMcpTools>()
            .WithTools<CapabilityModulesMcpTools>()
            .WithTools<TrainingMcpTools>()
            .WithTools<TaskMcpTools>()
            .WithResources<OrchestrationMcpResources>()
            .AddAuthorizationFilters();
#pragma warning restore MCP9004

        builder.Services.AddSingleton<WorkspaceEventBus>();
        builder.Services.AddSingleton<IAgentRuntimePathProvider, AgentRuntimePathProvider>();
        builder.Services.AddSingleton<AgentCommandProvider>();
        builder.Services.AddSingleton<AgentSubscriptionAuth>();
        builder.Services.AddSingleton(provider => new AgentCliHomeProvider(dataDir));
        builder.Services.AddSingleton<IAgentClaudeCredentialStore, AgentClaudeCredentialStore>();
        builder.Services.AddSingleton<IAgentProcessEnvironmentProvider, AgentProcessEnvironmentProvider>();
        builder.Services.AddSingleton<AgentLoginCommandProvider>();
        builder.Services.AddSingleton<AgentLoginFlowProvider>();
        builder.Services.AddHttpClient("agent-login-callback");
        builder.Services.AddSingleton<AgentLoginCallbackRelay>();
        builder.Services.AddSingleton<IAgentSubscriptionLoginProvider, AgentSubscriptionLoginProvider>();
        builder.Services.AddHttpClient(OllamaChatModelProvider.HttpClientName, client => client.Timeout = TimeSpan.FromMinutes(5));
        // Security tools run inside one MCP call; a deep sqlmap pass budgets seven minutes.
        builder.Services.AddHttpClient(LoopbackMcpClientProvider.HttpClientName, client => client.Timeout = TimeSpan.FromMinutes(10));
        builder.Services.AddSingleton<IInProcessChatModel, OllamaChatModelProvider>();
        builder.Services.AddSingleton<ILoopbackMcpClient, LoopbackMcpClientProvider>();
        builder.Services.AddSingleton<InProcessToolCatalogProvider>();
        builder.Services.AddSingleton<TeamMemberService>();
        builder.Services.AddSingleton<TeamMemberController>();
        builder.Services.AddSingleton<IInProcessToolHost, InProcessAgentToolService>();
        var agentLoopback = new AgentLoopbackEndpoint(dataDir);
        builder.Services.AddSingleton(agentLoopback);
        if (OperatingSystem.IsLinux())
        {
            builder.WebHost.UseUrls(AgentLoopbackEndpoint.CombineHostingUrls(
                builder.Configuration["urls"] ?? builder.Configuration["ASPNETCORE_URLS"],
                agentLoopback.SocketPath).ToArray());
            builder.Services.AddHostedService<AgentLoopbackSocketPermissionHost>();
        }

        builder.Services.AddSingleton<AgentModelProxyAccess>();
        builder.Services.AddSingleton<IAgentModelProxyDestinations, AgentModelProxyDestinations>();
        builder.Services.AddSingleton<AgentModelProxyForwarder>();
        builder.Services.AddSingleton<AgentModelProxyService>();
        builder.Services.AddSingleton<IAgentSandbox>(provider => new BubblewrapAgentSandboxProvider(
            provider.GetRequiredService<AgentCliHomeProvider>(),
            dataDir,
            provider.GetService<IAgentRuntimePathProvider>(),
            loopback: provider.GetRequiredService<AgentLoopbackEndpoint>(),
            proxy: provider.GetRequiredService<AgentModelProxyAccess>(),
            loopbackBaseUrl: () => provider.GetRequiredService<AgentMcpServerProvider>().LoopbackBaseUrl()));
        builder.Services.AddSingleton<IInProcessTranscriptStore>(_ => new FileInProcessTranscriptStore(dataDir));
        builder.Services.AddSingleton<IAgentNixShell>(_ => new AgentNixShellProvider());
        builder.Services.AddSingleton<IAgentProcessFactory, AgentProcessFactory>();
        builder.Services.AddSingleton<AgentEventFrameProvider>();
        builder.Services.AddSingleton<AgentEventService>();
        builder.Services.AddSingleton<IAgentSessionRepository>(_ => new AgentSessionRepository(dataDir));
        builder.Services.AddSingleton<AgentMcpServerProvider>();
        builder.Services.AddSingleton<AgentMcpSessionService>();
        builder.Services.AddSingleton<AgentMcpSessionController>();
        builder.Services.AddSingleton<AgentSchedulingService>();
        builder.Services.AddSingleton<CoordinationService>();
        builder.Services.AddSingleton<AgentsController>();
        builder.Services.AddSingleton<LoopInvariantGuard>();
        builder.Services.AddSingleton<AutonomousLoopService>();
        builder.Services.AddSingleton<AutonomousLoopController>();
        builder.Services.AddSingleton<IAgentWorkspaceSettingsRepository>(_ =>
            new JsonAgentWorkspaceSettingsRepository(dataDir));
        builder.Services.AddSingleton<IHostConnectionPresence, HostConnectionPresenceProvider>();
        builder.Services.AddSingleton<IAutonomySettings, ConfiguredAutonomySettings>();
        builder.Services.AddSingleton<IForgeCredentialStore>(_ => new ForgeCredentialStore(dataDir));
        builder.Services.AddSingleton<IGithubAppConnectionStore>(_ => new GithubAppConnectionStore(dataDir));
        builder.Services.AddSingleton<GithubAppApiProvider>();
        builder.Services.AddSingleton<GithubAppConnectionService>();
        builder.Services.AddSingleton<IForgeGitRemoteResolver, ForgeGitRemoteResolver>();
        builder.Services.AddSingleton<IForgeGitTransport, ForgeGitTransportProvider>();
        builder.Services.AddSingleton<IForgeOAuthSettings, ForgeOAuthSettingsProvider>();
        builder.Services.AddSingleton<IForgeOAuthStateStore, ForgeOAuthStateStore>();
        builder.Services.AddSingleton<IForgeOAuthExchange, ForgeOAuthExchangeProvider>();
        builder.Services.AddSingleton<ForgeService>();
        builder.Services.AddSingleton<ForgeController>();
        builder.Services.AddSingleton<ITaskQueueStore>(_ => new JsonTaskQueueStore(dataDir));
        // One personal access token per team member, kept apart from per-workspace forge credentials.
        builder.Services.AddSingleton<ITaskSourceCredentialStore>(_ => new JsonTaskSourceCredentialStore(dataDir));
        builder.Services.AddSingleton<ITaskSourceIdentities, WorkspaceTaskSourceIdentities>();
        builder.Services.AddSingleton<ITaskSourceTeam, WorkspaceTaskSourceTeam>();
        builder.Services.AddSingleton<TaskSourceService>();
        builder.Services.AddSingleton<TaskSourceController>();
        builder.Services.AddSingleton<TaskQueueService>();
        builder.Services.AddSingleton<TaskPickingService>();
        builder.Services.AddSingleton<TaskQueueController>();
        // The decision backlog the product owner trains the agents from.
        builder.Services.AddSingleton<IProductDecisionStore>(_ => new JsonProductDecisionStore(dataDir));
        builder.Services.AddSingleton<ProductDecisionService>();
        builder.Services.AddSingleton<IDecisionRepositoryResolver, ForgeDecisionRepositoryResolver>();
        // The backlog keeps its own copy of every evidence picture: a decision is training
        // material and must not depend on a workspace, a branch, or an audit rollover.
        builder.Services.AddSingleton<IDecisionEvidenceStore>(_ => new FileDecisionEvidenceStore(dataDir));
        builder.Services.AddSingleton<IDecisionEvidenceSource, AuditDecisionEvidenceSource>();
        builder.Services.AddSingleton<TrainingService>();
        builder.Services.AddSingleton<TrainingController>();
        // The loop draws from the picked queue, never from whatever the host happens to have open.
        builder.Services.AddSingleton<TaskDeclineService>();
        builder.Services.AddSingleton<IAssignedIssueQueue, CuratedIssueQueue>();
        // Reviewers are offered the tasks whose open revision they have not reviewed, including
        // host pull requests adopted on the idle wait.
        builder.Services.AddSingleton<IAssignedProposalQueue, CuratedProposalQueue>();
        builder.Services.AddSingleton<IEpicWorkStore>(_ => new JsonEpicWorkStore(dataDir));
        builder.Services.AddSingleton<IAssignedEpicQueue, EpicQueueService>();
        builder.Services.AddSingleton<IHostReviewSync, HostReviewQueueService>();
        builder.Services.AddSingleton<IReviewBrowser, WorkspaceReviewBrowserProvider>();
        builder.Services.AddSingleton<IReviewApplicationHost>(sp => new WorkspaceReviewApplicationProvider(
            sp.GetRequiredService<WorkspaceLifecycleController>(),
            sp.GetRequiredService<WorkspaceQueryController>(),
            sp.GetRequiredService<IReviewBrowser>()));
        builder.Services.AddSingleton<IRoleProgress, MemoryRoleProgress>();
        builder.Services.AddSingleton<TaskReviewRequirementService>();
        builder.Services.AddSingleton<TaskPipelineService>();
        builder.Services.AddSingleton<ITaskPipeline>(provider => provider.GetRequiredService<TaskPipelineService>());
        builder.Services.AddSingleton<IReviewEvidenceSource, AuditReviewEvidenceProvider>();
        builder.Services.AddSingleton<TaskWorkService>();
        builder.Services.AddSingleton<TaskWorkController>();
        builder.Services.AddSingleton<ILoopBackoff, LoopBackoffProvider>();
        builder.Services.AddSingleton<IEnabledAgentInspector, EnabledAgentInspector>();
        builder.Services.AddSingleton<IRoleToolFilter, RoleToolFilterProvider>();
        builder.Services.AddSingleton<LoopPreconditionProvider>();
        builder.Services.AddSingleton(sp =>
            new AutonomousWorkspaceService(
                sp.GetRequiredService<IAutonomySettings>(),
                sp.GetRequiredService<IAgentWorkspaceSettingsRepository>(),
                sp.GetRequiredService<LoopPreconditionProvider>(),
                sp.GetRequiredService<IAssignedIssueQueue>(),
                sp.GetRequiredService<IAssignedProposalQueue>(),
                sp.GetRequiredService<IRoleProgress>(),
                sp.GetRequiredService<AgentSchedulingService>(),
                sp.GetRequiredService<AutonomousLoopService>(),
                sp.GetRequiredService<WorkspaceQueryController>(),
                sp.GetRequiredService<IRoleToolFilter>(),
                sp.GetService<IEnabledCapabilityPackages>(),
                sp.GetService<IHostConnectionPresence>(),
                sp.GetRequiredService<ITaskPipeline>(),
                waitForWork: null,
                hostReviews: sp.GetService<IHostReviewSync>(),
                epics: sp.GetService<IAssignedEpicQueue>()).ReconcileAfterRestart());
        builder.Services.AddSingleton<LoopScenarioCatalog>();
        builder.Services.AddSingleton<LoopOutcomeBaselineStore>();
        builder.Services.AddSingleton<WorkspaceEventFrameProvider>();
        builder.Services.AddSingleton<WorkspaceEventStreamService>();
        builder.Services.AddSingleton<IWorkspaceRepository>(_ =>
            new JsonWorkspaceRepository(Path.Join(dataDir, "workspaces.json")));
        builder.Services.AddSingleton<IOutputRepository>(_ =>
            new FileOutputRepository(dataDir));
        builder.Services.AddSingleton<IAuditEventRepository>(_ =>
            new FileAuditEventRepository(dataDir));
        builder.Services.AddSingleton<IAuditArtifactRepository>(_ =>
            new FileAuditArtifactRepository(dataDir));
        builder.Services.AddSingleton<AuditWorkdirIdProvider>();
        builder.Services.AddSingleton<AuditGitStateProvider>();
        builder.Services.AddSingleton<IAuditIdentityProvider, AuditIdentityProvider>();
        builder.Services.AddSingleton<AuditEventBus>();
        builder.Services.AddSingleton<ApplicationAuditStreamService>();
        builder.Services.AddSingleton<AuditService>();
        builder.Services.AddSingleton<AuditController>();
        builder.Services.AddSingleton<WorkspaceDiagnosticsService>();
        builder.Services.AddSingleton<WorkspaceDiagnosticsController>();
        builder.Services.AddSingleton<BrowserSessionController>();
        builder.Services.AddSingleton<ReviewSnapshotCssProvider>();
        builder.Services.AddSingleton<ReviewSnapshotHtmlProvider>();
        builder.Services.AddSingleton<WorkspaceOverviewController>();
        builder.Services.AddSingleton<WorkspaceReviewSnapshotService>();
        builder.Services.AddSingleton<WorkspaceReviewSnapshotController>();
        builder.Services.AddHostedService<WorkspaceAuditSubscriber>();
        builder.Services.AddSingleton<IPortRangeStore>(_ =>
            new FilePortRangeStore(Path.Join(dataDir, "port-ranges.json")));
        builder.Services.AddSingleton<IPortAvailabilityProvider, SocketPortAvailabilityProvider>();
        builder.Services.AddSingleton<IPortAllocationService>(sp =>
            new PortAllocationService(
                sp.GetRequiredService<IPortRangeStore>(),
                sp.GetRequiredService<IPortAvailabilityProvider>(),
                sp.GetRequiredService<Microsoft.Extensions.Logging.ILogger<PortAllocationService>>()));
        builder.Services.AddSingleton<PortsController>();
        var securityRoot = Path.Join(dataDir, "security");
        builder.Services.AddSingleton(new SecurityWordlists(securityRoot));
        builder.Services.AddSingleton<ISecurityToolRunner>(new SecuritySandboxRunner(securityRoot));
        builder.Services.AddSingleton<SecurityToolCatalog>();
        builder.Services.AddSingleton<WorkspaceTargetProvider>();
        builder.Services.AddSingleton<SecurityToolService>();
        builder.Services.AddSingleton<SecurityMcpTools>();
        builder.Services.AddHttpForwarder();
        builder.Services.AddDataProtection();
        builder.Services.AddSingleton<TimeProvider>(TimeProvider.System);
        builder.Services.AddSingleton<IApplicationProxyTicketStore, ApplicationProxyTicketStore>();
        builder.Services.AddSingleton<IApplicationProxyCookieProtector, ApplicationProxyCookieProtector>();
        builder.Services.AddSingleton<ILoopbackHttpPortProbe, LoopbackHttpPortProbe>();
        builder.Services.Configure<ForwardedHeadersOptions>(options =>
        {
            options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
            options.ForwardLimit = 1;
        });
        builder.Services.AddSingleton<IApplicationProxyCredentials, ApplicationProxyCredentials>();
        builder.Services.AddSingleton<IApplicationProxyTransportGuard, ApplicationProxyTransportGuard>();
        builder.Services.AddSingleton<IApplicationProxyBootstrapPage, ApplicationProxyBootstrapPage>();
        builder.Services.AddSingleton<IApplicationProxyOriginMapper, ApplicationProxyOriginMapper>();
        builder.Services.AddSingleton<IApplicationProxyCsrfGuard, ApplicationProxyCsrfGuard>();
        builder.Services.AddSingleton<IApplicationProxyErrorWriter, ApplicationProxyErrorWriter>();
        builder.Services.AddSingleton<Yarp.ReverseProxy.Forwarder.HttpTransformer, ApplicationProxyRequestTransformer>();
        builder.Services.AddSingleton<IApplicationHttpForwarder, ApplicationHttpForwarder>();
        builder.Services.AddSingleton<ApplicationProxyService>();
        builder.Services.AddSingleton<ApplicationProxyFallbackController>();
        builder.Services.AddSingleton<WorkspaceRegistry>();
        builder.Services.AddHostedService(sp => sp.GetRequiredService<WorkspaceRegistry>());
        var devRoot = CapabilityRuntimePathProvider.Resolve(
            builder.Configuration["AGENT_UP_DEV_ROOT"] ?? Environment.GetEnvironmentVariable("AGENT_UP_DEV_ROOT"),
            Environment.CurrentDirectory,
            AppContext.BaseDirectory);
        builder.Services.AddSingleton<NixCapabilityCommandBuilder>();
        builder.Services.AddSingleton<CapabilityIndexMergeProvider>();
        builder.Services.AddSingleton<NixCapabilityEnvironmentService>();
        builder.Services.AddSingleton<NixCapabilityEnvironmentController>();
        builder.Services.AddSingleton<ICapabilityEnabledSetStore>(_ => new CapabilityEnabledSetStore(dataDir));
        builder.Services.AddSingleton<INixPresenceProvider, NixPresenceProvider>();
        builder.Services.AddSingleton(_ => new CapabilityRuntimePathProvider(devRoot));
        builder.Services.AddSingleton<ICapabilityCatalog, FirstPartyCapabilityCatalog>();
        builder.Services.AddSingleton<ICapabilitySettingsStore>(_ => new CapabilitySettingsStore(dataDir));
        builder.Services.AddSingleton<ICapabilityNixShellProvider>(_ => new CapabilityNixShellProvider(dataDir));
        builder.Services.AddSingleton<ICapabilitySoftwareProbe>(sp => new CapabilitySoftwareProbe(
            sp.GetRequiredService<INixPresenceProvider>(),
            sp.GetRequiredService<CapabilityRuntimePathProvider>()));
        builder.Services.AddSingleton<CapabilityModuleService>();
        builder.Services.AddSingleton<IEnabledCapabilityPackages>(sp => sp.GetRequiredService<CapabilityModuleService>());
        builder.Services.AddSingleton<CapabilityModulesController>();
        builder.Services.AddSingleton<CapabilityReconciliationService>();
        builder.Services.AddSingleton<CapabilitiesController>();
        builder.Services.AddSingleton<ConsoleSecretRedactor>();
        builder.Services.AddSingleton<ApplicationAuditEndpointProvider>();
        builder.Services.AddSingleton<ILocalProcessProvider>(sp =>
            new LocalProcessProvider(
                sp.GetRequiredService<ApplicationAuditEndpointProvider>(),
                sp.GetRequiredService<CapabilityModulesController>()));
        builder.Services.AddSingleton<IDockerProcessProvider>(sp =>
            new DockerProcessProvider(
                sp.GetRequiredService<ApplicationAuditEndpointProvider>(),
                sp.GetRequiredService<CapabilityModulesController>()));
        builder.Services.AddSingleton<ProcessOutputService>();
        builder.Services.AddSingleton<ProcessesController>();
        builder.Services.AddSingleton<PngFrameProvider>();
        builder.Services.AddSingleton<IDesktopDisplayProvider, LinuxX11DesktopDisplayProvider>();
        builder.Services.AddSingleton<IHostedDesktopNativeLibraryProvider, HostedDesktopNativeLibraryProvider>();
        builder.Services.AddSingleton<DesktopInputMessageProvider>();
        builder.Services.AddSingleton<DesktopViewerTicketProvider>();
        builder.Services.AddSingleton<DesktopSessionService>();
        builder.Services.AddHostedService(sp => sp.GetRequiredService<DesktopSessionService>());
        builder.Services.AddSingleton<DesktopApplicationsController>();
        builder.Services.AddSingleton<DesktopMcpService>();
        builder.Services.AddSingleton<DesktopMcpTools>();
        builder.Services.AddSingleton<WorkspaceStateController>();
        builder.Services.AddSingleton<WorkspaceQueryController>();
        builder.Services.AddSingleton<WorkspaceTargetService>();
        builder.Services.AddSingleton<WorkspaceTargetController>();
        builder.Services.AddSingleton<IWorkspaceDiskUsageProvider, WorkspaceDiskUsageProvider>();
        builder.Services.AddSingleton<WorkspaceOverviewService>();
        builder.Services.AddSingleton<IProcessOutputPump, ProcessOutputPump>();
        builder.Services.AddSingleton<WorkspaceProcessManager>();
        builder.Services.AddSingleton<IWorkspaceProcessManager>(sp => sp.GetRequiredService<WorkspaceProcessManager>());
        builder.Services.AddHostedService(sp => sp.GetRequiredService<WorkspaceProcessManager>());
        builder.Services.AddSingleton(ApplicationReadinessOptions.Production);
        builder.Services.AddSingleton<IApplicationReadinessClock, ApplicationReadinessClock>();
        builder.Services.AddSingleton<IApplicationReadinessProbe, LoopbackApplicationReadinessProbe>();
        builder.Services.AddSingleton<WorkspaceReadinessService>();
        builder.Services.AddSingleton<WorkspaceReadinessController>();
        builder.Services.AddSingleton<WorkspaceLifecycleService>();
        builder.Services.AddSingleton<WorkspaceLifecycleController>();
        builder.Services.AddSingleton<ApplicationLifecycleService>();
        builder.Services.AddSingleton<IAgentUpConfigurationProvider, AgentUpConfigurationProvider>();
        builder.Services.AddSingleton<IWorkspaceIdentityProvider, GitWorkspaceIdentityProvider>();
        builder.Services.AddSingleton<IAgentUpContextProvider, AgentUpContextProvider>();
        builder.Services.AddSingleton<OrchestrationContextService>();
        builder.Services.AddSingleton<OrchestrationRegistrationService>();
        builder.Services.AddSingleton<OrchestrationRegistrationController>();
        builder.Services.AddSingleton<OrchestrationWorkspaceService>();
        builder.Services.AddSingleton<OrchestrationConsoleService>();
        builder.Services.AddSingleton<OrchestrationWorkspaceController>();
        builder.Services.AddSingleton<OrchestrationContextController>();
        builder.Services.AddSingleton<OrchestrationConsoleController>();
        builder.Services.AddSingleton<McpEndpointSessionProvider>();
        builder.Services.AddSingleton<CommitPolicyProvider>();
        builder.Services.AddSingleton<ICommitsGitProvider, CommitsGitProvider>();
        builder.Services.AddSingleton<IProposalStackGitProvider, ProposalStackGitProvider>();
        builder.Services.AddSingleton<ICommitQueueConfigurationProvider, CommitQueueConfigurationProvider>();
        builder.Services.AddSingleton<ICommitsQueueProvider, CommitsQueueProvider>();
        builder.Services.AddSingleton<CommitsService>();
        builder.Services.AddSingleton<CommitsController>();
        builder.Services.AddSingleton<WorkspaceCommitQueueService>();

        // Verification owns test selection and proof. It never reads the commit queue, so
        // the commit module stays optional; the queue contributes changed content only
        // through the IChangedContentSource seam below.
        builder.Services.AddSingleton<PathGlobProvider>();
        builder.Services.AddSingleton<ContentHashProvider>();
        builder.Services.AddSingleton<GitChangeOutputParser>();
        builder.Services.AddSingleton<GitDirectoryProvider>();
        builder.Services.AddSingleton<IVerificationClock, VerificationClock>();
        builder.Services.AddSingleton<IPlatformCapabilityProvider, PlatformCapabilityProvider>();
        builder.Services.AddSingleton<IVerificationConfigurationLoader, VerificationConfigurationLoader>();
        builder.Services.AddSingleton<IReceiptLedgerStore, FileReceiptLedgerStore>();
        builder.Services.AddSingleton<ICheckRunner, ProcessCheckRunner>();
        builder.Services.AddSingleton<IChangedContentSource, GitChangedContentSource>();
        builder.Services.AddSingleton<CheckPlanProvider>();
        builder.Services.AddSingleton<VerificationPlanService>();
        builder.Services.AddSingleton<VerificationRunService>();
        builder.Services.AddSingleton<VerificationGuardService>();
        builder.Services.AddSingleton<IGitRevisionProvider, GitRevisionProvider>();
        builder.Services.AddSingleton<CoveredDigestProvider>();
        builder.Services.AddSingleton<VerificationExportService>();
        builder.Services.AddSingleton<VerificationReportService>();
        builder.Services.AddSingleton<VerificationExportController>();
        builder.Services.AddSingleton<VerificationQueueGateService>();
        builder.Services.AddSingleton<VerificationController>();
        builder.Services.AddSingleton<VerificationMcpService>();
        builder.Services.AddSingleton<CommitQueueMcpService>();
        builder.Services.AddSingleton<IProcessExitCode, ProcessExitCode>();
        builder.Services.AddSingleton<IEgressProxyFactory, EgressProxyFactory>();
        builder.Services.AddSingleton<IExternalHostResolver, DnsExternalHostResolver>();
        builder.Services.AddSingleton<IServerAddressProvider, NetworkInterfaceServerAddressProvider>();
        builder.Services.AddSingleton<ExternalAccessService>();
        builder.Services.AddSingleton<ExternalAccessController>();
        builder.Services.AddSingleton<BrowserSessionStore>();
        builder.Services.AddSingleton<BrowserMcpService>();
        builder.Services.AddSingleton<BrowserMcpTools>();
        builder.Services.AddSingleton<PlaywrightFlowExporter>();
        builder.Services.AddSingleton<ValidationFlowPathProvider>();
        builder.Services.AddSingleton<IValidationFlowRepository, ProjectValidationFlowRepository>();
        builder.Services.AddSingleton<ValidationFlowService>();
        builder.Services.AddSingleton<BrowserEventBus>();
        builder.Services.AddSingleton<BrowserRemoteDisplayService>();
        builder.Services.AddSingleton<IBrowserRemoteSessionProvider, IronRdpBrowserRemoteSessionProvider>();
        builder.Services.AddSingleton<BrowserRemoteSessionService>();
        builder.Services.AddSingleton<BrowserInputParser>();
        builder.Services.AddSingleton<BrowserInputDispatcher>();
        builder.Services.AddSingleton<AppHealthCheckService>();
        builder.Services.AddSingleton<AppHealthController>();
        builder.Services.AddSingleton<AppMetricsHttpClient>();
        builder.Services.AddSingleton<AppMetricsPullService>();
        builder.Services.AddSingleton<AppMetricsController>();
        builder.Services.AddSingleton<ApplicationMetricsService>();
        builder.Services.AddSingleton<IDatabaseAdapter, PostgresDatabaseAdapter>();
        builder.Services.AddSingleton<DatabaseAdapterRegistry>();
        builder.Services.AddSingleton<DatabaseConnectionSettingsProvider>();
        builder.Services.AddSingleton<DatabaseExplorerService>();
        builder.Services.AddSingleton<DatabasePresentationService>();
        builder.Services.AddHostedService<HostMetricsService>();
        builder.Services.AddSingleton(sp => new WorkspaceStreamStateService(
            sp.GetRequiredService<BrowserEventBus>(),
            sp.GetRequiredService<AppHealthController>(),
            sp.GetRequiredService<WorkspaceQueryController>(),
            sp.GetRequiredService<AuditController>(),
            sp.GetRequiredService<Microsoft.Extensions.Logging.ILogger<WorkspaceStreamStateService>>()));
        builder.Services.AddSingleton<IStreamSessionEventSink>(sp =>
            sp.GetRequiredService<WorkspaceStreamStateService>());
        builder.Services.AddSingleton<WorkspaceStreamStateController>();
        builder.Services.AddHostedService<StreamStateWorkspaceSubscriber>();
        builder.Services.AddSingleton(sp =>
            new HeadlessBrowserSessionManager(
                chromiumDir: Path.Join(dataDir, "chromium"),
                profilesDir: Path.Join(dataDir, "browser-profiles"),
                sp.GetRequiredService<BrowserRemoteDisplayService>(),
                sp.GetRequiredService<WorkspaceStreamStateService>(),
                sp.GetRequiredService<Microsoft.Extensions.Logging.ILogger<HeadlessBrowserSessionManager>>(),
                configuredExecutablePath: sp.GetRequiredService<IConfiguration>()["Browser:ExecutablePath"],
                // Resolved per launch rather than at construction: External access reads team
                // members, which sit downstream of services that already use this manager.
                proxyServerFor: workspaceId => sp.GetRequiredService<ExternalAccessController>().BrowserProxy(workspaceId)));
        builder.Services.AddHostedService(sp =>
            sp.GetRequiredService<HeadlessBrowserSessionManager>());
        builder.Services.AddSingleton<CdpBrowserExecutor>();
        builder.Services.AddSingleton<BrowserLifecycleController>();
        builder.Services.AddSingleton<HeadlessBrowserCommandDispatcher>();
        builder.Services.AddHostedService(sp =>
            sp.GetRequiredService<HeadlessBrowserCommandDispatcher>());
        builder.Services.AddSingleton(sp =>
            new HeadlessBrowserSessionAccessor(sp.GetRequiredService<HeadlessBrowserSessionManager>()));
        builder.Services.AddSingleton<IGitWorkingTreeProvider, GitWorkingTreeProvider>();
        builder.Services.AddSingleton<IWorkspacePromptGuard, WorkspaceAgentPromptGuard>();
        builder.Services.AddSingleton<GitChangeTreeService>();
        builder.Services.AddSingleton<GitQueryController>();
        builder.Services.AddSingleton<GitWorkspaceController>();
        builder.Services.AddSingleton<IWorkspaceFileSystemProvider, WorkspaceFileSystemProvider>();
        builder.Services.AddSingleton<IWorkspaceFileChangeProvider, WorkspaceGitChangeProvider>();
        builder.Services.AddSingleton<IWorkspaceFileEditGuard, WorkspaceAgentEditGuard>();
        builder.Services.AddSingleton<WorkspaceFileTextProvider>();
        builder.Services.AddSingleton<WorkspaceFilesService>();
        builder.Services.AddSingleton<ISourceCloneRootProvider>(_ => new SourceCloneRootProvider(dataDir));
        builder.Services.AddSingleton<ISourceCloneTargetProvider, SourceCloneTargetProvider>();
        builder.Services.AddSingleton<ISourceCloneGitProvider, GitSourceCloneProvider>();
        builder.Services.AddSingleton<SourceCloneService>();
        builder.Services.AddHostedService(sp => sp.GetRequiredService<SourceCloneService>());
        builder.Services.AddSingleton<TrayHeartbeatMonitor>();
        builder.Services.AddHostedService(sp => sp.GetRequiredService<TrayHeartbeatMonitor>());
    }
}
