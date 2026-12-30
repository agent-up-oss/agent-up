import { Coordinator } from './Coordinator';
import { useLocalSearchParams } from 'expo-router';
import React, { useCallback, useEffect, useLayoutEffect, useMemo, useRef, useState } from 'react';
import { Pressable, ScrollView, Text, TextInput, View, useWindowDimensions } from 'react-native';
import { usesSheet } from '@agent-up/chat/providers/SheetProvider';
import { createNewUiScene } from '@agent-up/design-system/new-ui-scene';
import { WorkspaceAgentChatScreen } from '@/features/agents/components/WorkspaceAgentChatScreen';
import { ApplicationSpaceScreen } from '@/features/applications/components/ApplicationSpaceScreen';
import { FileEditorScreen } from '@/features/files/components/FileEditorScreen';
import { FilesScreen } from '@/features/files/components/FilesScreen';
import { GitOverviewScreen } from '@/features/git/components/GitOverviewScreen';
import { useServers } from '@/features/servers/controllers/ServersContext';
import { PageSheet } from '@/features/shell/components/PageSheet';
import { useReadingFrame } from '@/features/shell/components/ReadingFrame';
import { SheetDockMark } from '@/features/shell/components/SheetLayer';
import { AppShellProvider } from '@/features/shell/controllers/AppShellContext';
import { WorkspaceDashboardScreen } from '@/features/workspaces/components/WorkspaceDashboardScreen';
import { WorkspaceHostProvider, type WorkspaceHost, type WorkspacePlace } from '@/features/workspaces/controllers/WorkspaceHostContext';
import { useWorkspaces } from '@/features/workspaces/controllers/WorkspacesContext';
import { useTaskQueue } from '../controllers/TaskQueueContext';
import { useTeamStanding } from '../controllers/TeamStandingContext';
import { useTaskSource } from '../controllers/TaskSourceContext';
import type { CapabilityModule } from '@/features/capabilities/models/CapabilityModule';
import {
  disableCapabilityModule,
  enableCapabilityModule,
  listCapabilityModules,
  updateCapabilitySettings,
} from '@/features/capabilities/providers/CapabilityModulesApiProvider';
import { DockedChatSheet } from './DockedChatSheet';
import { SceneIcon } from './SceneIcon';
import { runTaskAction } from '../providers/TaskActionProvider';
import { epicManagers, repositoryCounts, taskDetail, type RepositoryWork } from '../providers/TaskRepositoryProvider';
import { heldWorkChip, memberTaskTarget } from '../providers/TeamMemberCardProvider';
import { TaskSheet } from './TaskSheet';
import { pickIssue } from '../providers/TaskQueueProvider';
import { readEpicTickets, readRepositoryEpics, readRepositoryIssues, readRepositoryPulls, readTaskComments } from '../providers/TaskSourceProvider';
import { forgeHostLabel, repositoryId } from '../models/TaskSource';
import type { TaskComment } from '../models/TaskQueue';
import {
  bindAgent,
  ChatSheetHostContext,
  enableAgentCapability,
  getAgent,
  getAutonomy,
  getMember,
  putLoopActivation,
  putMember,
  putAutonomy,
  scheduleAgent,
  type AgentSession,
  type ServerAutonomy,
  type TeamMember,
} from '@agent-up/chat';
import { chatSettingsFields, settingsWorkspaces } from '../providers/ChatSettingsProvider';
import {
  agentSettingSave,
  applyMemberIfCurrent,
  memberSheetLayers,
  memberMayClose,
  commandCenterScene,
  commandCenterServerLabel,
  memberKindChange,
  prefillEndpoint,
  promptSave,
  TASK_SOURCE_REFRESH_MS,
  tasksTabFor,
  tokenSave,
  type TasksTab,
} from '../providers/CommandCenterSceneProvider';
import { phoneSheetStack, sheetSlotAppear } from '../providers/PhoneSheetStackProvider';

const Scene = createNewUiScene(React, { View, Text, Pressable, ScrollView, Icon: SceneIcon, TextInput });
// The team stays drawn under an open member's sheet. It is a scene of its own, so the drafts a
// member's fields keep are never shared with the page underneath.
const TeamScene = createNewUiScene(React, { View, Text, Pressable, ScrollView, Icon: SceneIcon, TextInput });
// The application or file sheet over a member is a scene of its own for the same reason.
const InnerScene = createNewUiScene(React, { View, Text, Pressable, ScrollView, Icon: SceneIcon, TextInput });

type Section = 'overview' | 'chat' | 'git' | 'files' | 'file' | 'settings' | 'application';

/**
 * The command center is the generated New UI scene. This host selects that scene and
 * fills its slots. It does not draw a second page.
 */
export function CommandCenterShell() {
  return (
    <AppShellProvider>
      <CommandCenterBinder />
    </AppShellProvider>
  );
}

function CommandCenterBinder() {
  const standing = useTeamStanding();
  const tasks = useTaskQueue();
  const reading = useReadingFrame();
  const { activeServer, logout } = useServers();
  const { workspaces, refresh } = useWorkspaces();
  const [nav, setNav] = useState<0 | 1 | 2>(0);
  const [tasksTab, setTasksTab] = useState<TasksTab>('issues');
  const [authTab, setAuthTab] = useState<string | null>(null);
  const [forgeTab, setForgeTab] = useState('github');
  const [openRepo, setOpenRepo] = useState<{ moduleId: string; owner: string; name: string } | null>(null);
  // Every repository's issues and pull requests, by repository id: the cards count them, and the
  // open repository's queues read them.
  const [repoWork, setRepoWork] = useState<Record<string, RepositoryWork>>({});
  // The task opened from the open repository, stacked so an epic can jump to a ticket and back.
  const [taskStack, setTaskStack] = useState<string[]>([]);
  const openTask = taskStack[taskStack.length - 1] ?? null;
  // The open task's conversation, by repository and number, read when the task opens.
  const [taskComments, setTaskComments] = useState<Record<string, TaskComment[] | 'failed'>>({});
  const [commentsNonce, setCommentsNonce] = useState(0);
  const [closeCover, setCloseCover] = useState(0);
  const [closeBase, setCloseBase] = useState(0);
  const [repoNonce, setRepoNonce] = useState(0);
  const [section, setSection] = useState<Section>('overview');
  const [openAgent, setOpenAgent] = useState<string | null>(null);
  // A link that named a workspace opens that team member once the team knows it.
  const linked = useLocalSearchParams<{ open?: string | string[] }>().open;
  const linkedMember = Array.isArray(linked) ? linked[0] : linked;
  const followedLink = useRef<string | null>(null);
  // Requests for the covering base sheet, and the file, application, or task sheet over it, to slide down.
  const [openApplication, setOpenApplication] = useState<string | null>(null);
  // On a phone a member, an application and a file open as sheets; wider than a phone nothing
  // overlaps, and each is a page with a back button instead.
  const phone = usesSheet(useWindowDimensions().width);
  const phoneRef = useRef(phone);
  phoneRef.current = phone;
  // The file opened from Files, and a request for its page to leave, which it answers by asking
  // before it discards an edit.
  const [openFile, setOpenFile] = useState<string | null>(null);
  const [leaveFile, setLeaveFile] = useState(0);
  const [modules, setModules] = useState<CapabilityModule[]>([]);
  const [modulesNonce, setModulesNonce] = useState(0);
  const source = useTaskSource();
  const [settingsWorkspace, setSettingsWorkspace] = useState<string | null>(null);
  const [chatSession, setChatSession] = useState<AgentSession | null>(null);
  const [chatAutonomy, setChatAutonomy] = useState<ServerAutonomy | null>(null);
  const [memberKind, setMemberKind] = useState('Author');
  const [systemPrompt, setSystemPrompt] = useState('');
  const [customizationPrompt, setCustomizationPrompt] = useState('');
  const [defaultSystemPrompt, setDefaultSystemPrompt] = useState('');
  const [promptOverwrite, setPromptOverwrite] = useState(false);
  const [pendingMemberKind, setPendingMemberKind] = useState<string | null>(null);
  const [memberLoadedFor, setMemberLoadedFor] = useState<string | null>(null);
  const [chatNonce, setChatNonce] = useState(0);
  const chatWorkspace = openAgent ?? settingsWorkspace ?? standing.team[0]?.workspaceId ?? null;
  const chatWorkspaceRef = useRef(chatWorkspace);
  chatWorkspaceRef.current = chatWorkspace;
  const authMember = openAgent
    ?? authTab
    ?? source.source?.identities?.find(item => item.connected)?.workspaceId
    ?? standing.team[0]?.workspaceId
    ?? null;
  const identity = source.source?.identities?.find(item => item.workspaceId === authMember) ?? null;
  const memberSettingsOpen = openAgent !== null && section === 'settings';

  const applyMember = (member: TeamMember | null) => {
    setMemberKind(member?.kind ?? 'Author');
    setSystemPrompt(member?.systemPrompt ?? '');
    setCustomizationPrompt(member?.customizationPrompt ?? '');
    setDefaultSystemPrompt(member?.defaultSystemPrompt ?? '');
    setPromptOverwrite(false);
    setPendingMemberKind(null);
  };

  // Member Settings reads this workspace's agent, loop, and kind.
  useEffect(() => {
    if (!activeServer || !chatWorkspace || !memberSettingsOpen) return;
    setMemberLoadedFor(null);
    setSystemPrompt('');
    setCustomizationPrompt('');
    setDefaultSystemPrompt('');
    setPromptOverwrite(false);
    setPendingMemberKind(null);
    let live = true;
    Promise.all([
      getAgent(activeServer, chatWorkspace),
      getAutonomy(activeServer, chatWorkspace),
      getMember(activeServer, chatWorkspace).catch(() => null),
    ])
      .then(([session, autonomy, member]) => {
        if (!live) return;
        setChatSession(session);
        setChatAutonomy(autonomy);
        applyMember(member);
        setMemberLoadedFor(chatWorkspace);
      })
      .catch(() => {
        if (!live) return;
        setChatSession(null);
        setChatAutonomy(null);
        applyMember(null);
        setMemberLoadedFor(chatWorkspace);
      });
    return () => { live = false; };
  }, [activeServer, chatWorkspace, chatNonce, memberSettingsOpen]);

  const refreshSource = source.refresh;
  useEffect(() => {
    const timer = setInterval(() => {
      refreshSource();
      setRepoNonce(current => current + 1);
    }, TASK_SOURCE_REFRESH_MS);
    return () => clearInterval(timer);
  }, [refreshSource]);

  const changeChat = (change: Promise<unknown>) => {
    void change.catch(() => undefined).finally(() => setChatNonce(current => current + 1));
  };

  // Instance Settings and member Settings both need the Server's modules.
  useEffect(() => {
    if (!activeServer || (nav !== 2 && !memberSettingsOpen)) return;
    let live = true;
    listCapabilityModules(activeServer)
      .then(listed => { if (live) setModules(listed); })
      .catch(() => { if (live) setModules([]); });
    return () => { live = false; };
  }, [activeServer, nav, memberSettingsOpen, modulesNonce]);

  const changeModule = (id: string | null, enable: boolean) => {
    const module = modules.find(item => item.id === id);
    if (!activeServer || !module) return;
    const change = enable
      ? enableCapabilityModule(activeServer, module.id)
      : disableCapabilityModule(activeServer, module.id);
    void change.catch(() => undefined).finally(() => setModulesNonce(current => current + 1));
  };

  const repositoryList = source.repositories;
  useEffect(() => {
    if (!activeServer || nav !== 1) return;
    let live = true;
    for (const repository of repositoryList) {
      const id = repositoryId(repository);
      Promise.all([
        readRepositoryIssues(activeServer, repository.moduleId, repository.owner, repository.name),
        readRepositoryPulls(activeServer, repository.moduleId, repository.owner, repository.name),
        readRepositoryEpics(activeServer, repository.moduleId, repository.owner, repository.name),
      ])
        .then(async ([issues, pulls, epics]) => {
          const tickets = await Promise.all(epics.map(epic =>
            readEpicTickets(activeServer, repository.moduleId, repository.owner, repository.name, epic.number)));
          if (live) {
            setRepoWork(current => ({
              ...current,
              [id]: { issues, pulls, epics: epics.map((epic, index) => ({ ...epic, tickets: tickets[index] ?? [] })) },
            }));
          }
        })
        .catch(() => undefined);
    }
    return () => { live = false; };
  }, [activeServer, nav, repositoryList, repoNonce]);
  const openRepoId = openRepo ? `${openRepo.moduleId}/${openRepo.owner}/${openRepo.name}` : null;
  const openWork = openRepoId ? repoWork[openRepoId] : undefined;
  const repoIssues = openWork?.issues ?? [];
  const pulls = openWork?.pulls ?? [];

  useEffect(() => {
    if (!linkedMember || followedLink.current === linkedMember) return;
    if (!standing.team.some(item => item.workspaceId === linkedMember)) return;
    followedLink.current = linkedMember;
    setNav(0);
    setOpenAgent(linkedMember);
  }, [linkedMember, standing.team]);
  const agent = openAgent === null ? null : standing.team.find(item => item.workspaceId === openAgent) ?? null;
  const workspace = agent ? workspaces.find(item => item.id === agent.workspaceId) ?? null : null;
  const applicationName = workspace?.applications?.find(item => item.name === openApplication)?.name
    ?? workspace?.applications?.[0]?.name
    ?? '';
  const boundAgent = chatSession?.boundAgent ?? null;
  const boundModule = modules.find(module => module.id === boundAgent);
  const agentSetting = (key: string) => boundModule?.settings?.find(setting => setting.key === key)?.value ?? '';

  const sceneInput: Parameters<typeof commandCenterScene>[0] = {
    surface: 'mobile',
    nav,
    section,
    agentOpen: agent !== null,
    serverLabel: commandCenterServerLabel(activeServer),
    openWorkspaceId: agent?.workspaceId ?? null,
    openBranch: workspace?.branch ?? '',
    openFile: openFile ?? undefined,
    applicationName,
    team: standing.team,
    queue: tasks.queue,
    working: tasks.working,
    offered: openRepo ? repoIssues : tasks.offered,
    names: tasks.names,
    tasksTab,
    repository: openRepo ? `${openRepo.owner}/${openRepo.name}` : null,
    repositoryId: openRepo ? repositoryId(openRepo) : null,
    repositories: source.repositories.map(repository => ({
      id: repositoryId(repository),
      name: `${repository.owner}/${repository.name}`,
      host: forgeHostLabel(repository.moduleId),
      members: (repository.members ?? []).map(member => ({
        id: member.workspaceId,
        name: member.displayName,
        initials: member.initials,
      })),
    })),
    pulls: openRepo ? pulls : undefined,
    epics: openRepo ? openWork?.epics : undefined,
    repoCounts: Object.fromEntries(source.repositories.map(repository => {
      const id = repositoryId(repository);
      return [id, repositoryCounts({
        repository: `${repository.owner}/${repository.name}`,
        queue: tasks.queue,
        working: tasks.working,
        work: repoWork[id],
      })];
    })),
    authTab: authMember ?? '',
    forgeTab,
    forgeDetail: identity && identity.moduleId === forgeTab
      ? identity.detail
      : identity
        ? `Paste the host URL and a personal access token for ${identity.displayName}. It needs access to repositories and pull requests.`
        : source.error ?? 'Add a workspace to give a team member their own access token.',
    forgeEndpoint: prefillEndpoint(
      forgeTab,
      identity?.moduleId === forgeTab ? identity.endpointUrl : null,
    ),
    forgeConnected: identity?.connected === true && identity.moduleId === forgeTab,
    memberKind,
    boundAgent,
    agentEndpoint: agentSetting('endpoint'),
    agentModel: agentSetting('model'),
    systemPrompt,
    defaultSystemPrompt,
    customizationPrompt,
    promptOverwrite,
    // The application page carries the client's own dock, which replays a flow for real.
    flows: [],
    modules,
    chat: {
      workspaces: settingsWorkspaces(standing.team, chatWorkspace),
      fields: chatSettingsFields({
        autonomy: chatAutonomy,
        loop: chatSession?.loop,
        agents: chatSession?.agents ?? [],
        boundAgent: chatSession?.boundAgent,
      }),
    },
    validationsOpen: false,
    validationRunning: false,
    validationPassed: false,
    validationSummary: '',
  };
  const model = commandCenterScene(sceneInput);
  // One sheet per stack depth on a phone. A first presentation slides the covering sheet up;
  // switching it to another page loads that page in the same sheet and replaces the stack under it.
  const stack = phoneSheetStack({
    phone,
    nav,
    openWorkspaceId: agent?.workspaceId ?? null,
    openRepoId,
    openTask,
    section,
    openFile,
    applicationName,
  });
  const previousStack = useRef(stack);
  const baseAppear = sheetSlotAppear(previousStack.current, stack, 'base');
  const coverAppear = sheetSlotAppear(previousStack.current, stack, 'cover');
  useLayoutEffect(() => { previousStack.current = stack; });
  const team = stack.base && phone
    ? commandCenterScene({ ...sceneInput, agentOpen: false, openWorkspaceId: null, repository: null })
    : model;
  // The task opened from the open repository, read from what its board already holds.
  const openRepoMembers = openRepo
    ? source.repositories.find(item => item.moduleId === openRepo.moduleId && item.owner === openRepo.owner && item.name === openRepo.name)?.members
    : undefined;
  const detail = openRepo && openTask
    ? taskDetail(openTask, {
      repository: `${openRepo.owner}/${openRepo.name}`,
      queue: tasks.queue,
      working: tasks.working,
      work: openWork,
      names: tasks.names,
      managers: epicManagers(standing.team, openRepoMembers),
    })
    : null;
  const commentsKey = openRepoId && detail && detail.kind !== 'epic' ? `${openRepoId}#${detail.number}` : null;
  const detailNumber = detail?.kind === 'epic' ? null : detail?.number ?? null;
  useEffect(() => {
    if (!activeServer || !openRepo || detailNumber === null || !commentsKey) return;
    let live = true;
    readTaskComments(activeServer, openRepo.moduleId, openRepo.owner, openRepo.name, detailNumber)
      .then(thread => { if (live) setTaskComments(current => ({ ...current, [commentsKey]: thread })); })
      .catch(() => { if (live) setTaskComments(current => ({ ...current, [commentsKey]: 'failed' })); });
    return () => { live = false; };
  }, [activeServer, openRepo, detailNumber, commentsKey, commentsNonce]);
  const comments = commentsKey ? taskComments[commentsKey] ?? null : null;
  const retryComments = () => {
    if (commentsKey) setTaskComments(current => { const next = { ...current }; delete next[commentsKey]; return next; });
    setCommentsNonce(current => current + 1);
  };
  // On a phone an open application or file is a sheet over the member page it was opened from.
  const layers = memberSheetLayers(section, phone);
  const memberModel = layers.inner ? commandCenterScene({ ...sceneInput, section: layers.base }) : model;
  const innerModel = layers.inner ? model : null;
  const sectionRef = useRef(section);
  sectionRef.current = section;

  const host = useCallback((): WorkspaceHost => ({
    open: (place: WorkspacePlace) => {
      if (place.kind === 'git' || place.kind === 'gitHistory' || place.kind === 'gitReview') setSection('git');
      else if (place.kind === 'files') setSection('files');
      else if (place.kind === 'file') { setOpenFile(place.path); setSection('file'); }
      else if (place.kind === 'agent' || place.kind === 'agentPolicy' || place.kind === 'agentCreate') setSection('chat');
      else if (place.kind === 'application') { setOpenApplication(place.name); setSection('application'); }
      else setSection('overview');
    },
    // On a phone a file or an application is a sheet, which slides down before it goes.
    back: fallback => {
      if (phoneRef.current && sectionRef.current === 'file') { setCloseCover(current => current + 1); return; }
      setSection(fallback.kind === 'files' ? 'files' : 'overview');
    },
  }), []);
  const provide = useMemo(() => () => host(), [host]);

  const contentFor = (scene: string): Record<string, React.ReactNode> => {
  const content: Record<string, React.ReactNode> = { sheetDock: phone ? <SheetDockMark /> : null };
  if (scene === 'mobile-application' && workspace && applicationName) {
    content.application = (
      <ApplicationSpaceScreen workspace={workspace} applicationName={applicationName} />
    );
    content.dock = <View />;
  }
  if (scene === 'mobile-chat' && agent && activeServer) {
    // On a phone a transcript item opens as one more sheet in the member's stack.
    content.transcript = (
      <ChatSheetHostContext.Provider value={phone ? DockedChatSheet : null}>
        <WorkspaceAgentChatScreen workspaceId={agent.workspaceId} displayName={agent.displayName} server={activeServer} loopControls={false} />
      </ChatSheetHostContext.Provider>
    );
  }
  if (scene === 'mobile-agent-git' && agent) {
    content.changes = <GitOverviewScreen workspaceId={agent.workspaceId} />;
  }
  if (scene === 'mobile-agent-files' && agent) {
    content.files = <FilesScreen workspaceId={agent.workspaceId} />;
  }
  if (scene === 'mobile-agent-file' && agent && openFile) {
    content.file = <FileEditorScreen workspaceId={agent.workspaceId} path={openFile} leaveRequest={leaveFile} />;
  }
  if (scene === 'mobile-agent-overview' && workspace && agent) {
    content.overview = (
      <WorkspaceDashboardScreen
        workspace={workspace}
        heldWork={heldWorkChip(agent, [...tasks.working, ...tasks.queue])}
        onOpenHeldWork={() => onAction('open-member-task', agent.workspaceId)}
      />
    );
  }
  return content;
  };

  const onAction = (name: string, id: string | null, text?: string, fields?: Record<string, string>) => {
    if (name === 'nav-team') { setOpenAgent(null); setNav(0); return; }
    if (name === 'nav-tasks') { setOpenAgent(null); setNav(1); return; }
    if (name === 'nav-settings') { setOpenAgent(null); setNav(2); return; }
    const tab = tasksTabFor(name);
    if (tab) { setTasksTab(tab); return; }
    // An application is an inner page of its agent: back returns to Apps, not to the team.
    if (name === 'back' && section === 'application') {
      if (phone) setCloseCover(current => current + 1);
      else setSection('overview');
      return;
    }
    // A file is an inner page of Files; its own page decides whether leaving needs a word first.
    if (name === 'back' && section === 'file') { setLeaveFile(current => current + 1); return; }
    // The member's own pages return to the team; on a phone the member's sheet slides down first.
    if (name === 'back') {
      if (phone) setCloseBase(current => current + 1);
      else { setOpenAgent(null); setSection('overview'); }
      return;
    }
    if (name === 'tab-overview' || name === 'tab-apps') { setSection('overview'); return; }
    if (name === 'tab-chat') { setSection('chat'); return; }
    if (name === 'tab-git') { setSection('git'); return; }
    if (name === 'tab-files') { setSection('files'); return; }
    if (name === 'tab-settings') { setSection('settings'); return; }
    if (name === 'tab-application') { setSection('application'); return; }
    if (name === 'open-workspace' && id) { setOpenAgent(id); setSection('overview'); return; }
    // A member card's task link opens that task on its repository's board, under Tasks.
    if (name === 'open-member-task' && id) {
      const member = standing.team.find(item => item.workspaceId === id);
      const epics = Object.entries(repoWork).flatMap(([key, work]) => {
        const [, owner, name] = key.split('/');
        return (work.epics ?? []).map(epic => ({ ...epic, owner, repository: name }));
      });
      const target = member
        ? memberTaskTarget(member, [...tasks.working, ...tasks.queue], source.repositories, epics)
        : null;
      if (!target) { setOpenAgent(id); setSection('overview'); return; }
      // From an open member's head the task replaces that covering sheet and the stack under it.
      setOpenAgent(null);
      setSection('overview');
      setNav(1);
      setTasksTab(target.tab);
      setOpenRepo(target.repository);
      setTaskStack([target.taskId]);
      return;
    }
    if (name === 'logout') { logout(); return; }
    if (name === 'reload') { refresh(); return; }
    if (name === 'auth-member' && id) { setAuthTab(id); return; }
    if (name === 'forge-tab' && id) { setForgeTab(id); return; }
    if (name === 'save-token') {
      const saved = tokenSave(fields, text);
      if (saved.token && authMember) void source.save(authMember, forgeTab, saved.endpointUrl, saved.token);
      return;
    }
    if (name === 'forget-token') {
      if (authMember) void source.forget(authMember);
      return;
    }
    if (name === 'open-repo' && id) {
      const [moduleId, owner, name] = id.split('/');
      if (moduleId && owner && name) setOpenRepo({ moduleId, owner, name });
      return;
    }
    // On a phone the repository is a sheet, which slides down before it goes.
    if (name === 'tasks-back') {
      if (phone) setCloseBase(current => current + 1);
      else { setOpenRepo(null); setTasksTab('issues'); setTaskStack([]); }
      return;
    }
    if (name === 'open-task' && id) { setTaskStack([id]); return; }
    if (name === 'queue' && openRepo && id && activeServer) {
      void pickIssue(activeServer, null, id, null, fetch, openRepo).then(() => {
        tasks.refresh();
        setRepoNonce(current => current + 1);
      });
      return;
    }
    if (name === 'enable-module') { changeModule(id, true); return; }
    if (name === 'disable-module') { changeModule(id, false); return; }
    if (runTaskAction(name, id, tasks)) return;
    if (name === 'settings-workspace' && id) { setSettingsWorkspace(id); return; }
    if (activeServer && chatWorkspace) {
      if (name === 'enable-autonomy' || name === 'toggle-autonomy') {
        changeChat((async () => {
          if (chatSession?.loop?.active) {
            await putLoopActivation(activeServer, chatWorkspace, false);
            return;
          }
          await putAutonomy(activeServer, true);
          await putLoopActivation(activeServer, chatWorkspace, true);
        })());
        return;
      }
      if (name === 'activate-loop') { changeChat(putLoopActivation(activeServer, chatWorkspace, true)); return; }
      if (name === 'cancel-loop') { changeChat(putLoopActivation(activeServer, chatWorkspace, false)); return; }
      if (name === 'select-agent' && id) { changeChat(bindAgent(activeServer, chatWorkspace, id)); return; }
      if (name === 'enable-agent' && id) { changeChat(enableAgentCapability(activeServer, id)); return; }
      if (name === 'start-bound' && chatSession?.boundAgent) { changeChat(scheduleAgent(activeServer, chatWorkspace, chatSession.boundAgent)); return; }
      if (name === 'member-kind' && id) {
        if (memberLoadedFor !== chatWorkspace) return;
        const drafts = promptSave(fields, systemPrompt, customizationPrompt);
        const change = memberKindChange(id, memberKind, promptOverwrite, drafts.systemPrompt, defaultSystemPrompt);
        if (change === 'none') return;
        if (change === 'confirm') {
          setPendingMemberKind(id);
          setPromptOverwrite(true);
          return;
        }
        const requested = chatWorkspace;
        changeChat(putMember(activeServer, chatWorkspace, id, fetch, {
          customizationPrompt: drafts.customizationPrompt,
        }).then(member => {
          if (member && applyMemberIfCurrent(requested, chatWorkspaceRef.current)) applyMember(member);
        }));
        return;
      }
      if (name === 'save-prompts') {
        if (memberLoadedFor !== chatWorkspace) return;
        const requested = chatWorkspace;
        const drafts = promptSave(fields, systemPrompt, customizationPrompt);
        changeChat(putMember(activeServer, chatWorkspace, memberKind, fetch, {
          systemPrompt: drafts.systemPrompt,
          customizationPrompt: drafts.customizationPrompt,
        }).then(member => {
          if (member && applyMemberIfCurrent(requested, chatWorkspaceRef.current)) applyMember(member);
        }));
        return;
      }
      if (name === 'confirm-overwrite' && pendingMemberKind) {
        if (memberLoadedFor !== chatWorkspace) return;
        const kind = pendingMemberKind;
        const requested = chatWorkspace;
        const drafts = promptSave(fields, systemPrompt, customizationPrompt);
        setPromptOverwrite(false);
        setPendingMemberKind(null);
        changeChat(putMember(activeServer, chatWorkspace, kind, fetch, {
          customizationPrompt: drafts.customizationPrompt,
        }).then(member => {
          if (member && applyMemberIfCurrent(requested, chatWorkspaceRef.current)) applyMember(member);
        }));
        return;
      }
      if (name === 'cancel-overwrite') {
        setPromptOverwrite(false);
        setPendingMemberKind(null);
        return;
      }
      if (name === 'save-agent-settings' && boundAgent) {
        const saved = agentSettingSave(fields, text);
        const values: Record<string, string> = {};
        if (saved.endpoint) values.endpoint = saved.endpoint;
        if (saved.model) values.model = saved.model;
        if (saved.token) values.token = saved.token;
        if (Object.keys(values).length > 0) {
          void updateCapabilitySettings(activeServer, boundAgent, values)
            .catch(() => undefined)
            .finally(() => setModulesNonce(current => current + 1));
        }
        return;
      }
    }
  };

  const contentWidth = reading.layout.kind === 'column' ? reading.layout.width : undefined;
  // Which head the scenes draw: a sheet's grabber on a phone, a back chevron in a page.
  const shape: Record<string, string> = phone ? { sheeted: '1' } : { stacked: '1' };
  const popTask = () => setTaskStack(stack => stack.slice(0, -1));
  const pushTask = (id: string) => setTaskStack(stack => {
    const at = stack.lastIndexOf(id);
    return at >= 0 ? stack.slice(0, at + 1) : [...stack, id];
  });
  const openManager = (workspaceId: string) => {
    setTaskStack([]);
    setOpenRepo(null);
    setTasksTab('issues');
    setNav(0);
    setOpenAgent(workspaceId);
    setSection('overview');
  };
  const sheet = detail ? {
    detail,
    comments,
    onRetry: retryComments,
    onOpenTicket: pushTask,
    onOpenEpic: pushTask,
    onOpenMember: openManager,
  } : null;

  return (
    <WorkspaceHostProvider host={provide}>
      <View style={{ flex: 1 }}>
        {activeServer && team.scene === "mobile-team" && !stack.base && !sheet && (
          <Coordinator width={contentWidth} key={activeServer.url} server={activeServer} open={id => { setOpenAgent(id); setSection("chat"); }} />
        )}
        {!phone && sheet ? (
          <TaskSheet {...sheet} mode="page" onClose={popTask} />
        ) : (
          <TeamScene
            scene={team.scene}
            text={team.text}
            items={team.items}
            state={{ ...team.state, ...shape }}
            content={stack.base?.kind === 'member' ? {} : contentFor(team.scene)}
            contentWidth={contentWidth}
            onAction={onAction}
          />
        )}
        {stack.base ? (
          <PageSheet
            placement="screen"
            appear={baseAppear}
            testID={stack.base.kind === 'member' ? 'member-sheet' : 'repo-sheet'}
            closeRequest={closeBase}
            onDismiss={() => stack.base?.kind === 'member'
              ? memberMayClose(stack.cover?.kind === 'file' || stack.cover?.kind === 'application' ? stack.cover.kind : null, {
                leaveFile: () => setLeaveFile(current => current + 1),
                closeInner: () => setCloseCover(current => current + 1),
              })
              : true}
            onClosed={() => {
              if (stack.base?.kind === 'member') {
                setOpenAgent(null);
                setSection('overview');
              } else {
                setOpenRepo(null);
                setTasksTab('issues');
                setTaskStack([]);
              }
            }}>
            {stack.base.kind === 'member' ? (
              <Scene
                key="member"
                scene={memberModel.scene}
                text={memberModel.text}
                items={memberModel.items}
                state={{ ...memberModel.state, ...shape }}
                content={contentFor(memberModel.scene)}
                contentWidth={contentWidth}
                onAction={onAction}
              />
            ) : (
              <Scene
                key="repo"
                scene={model.scene}
                text={model.text}
                items={model.items}
                state={{ ...model.state, ...shape }}
                content={{ sheetDock: <SheetDockMark /> }}
                contentWidth={contentWidth}
                onAction={onAction}
              />
            )}
            {stack.cover ? (
              <PageSheet
                placement="docked"
                appear={coverAppear}
                testID={stack.cover.kind === 'file' ? 'file-sheet' : stack.cover.kind === 'application' ? 'application-sheet' : 'task-sheet-host'}
                closeRequest={closeCover}
                onDismiss={() => {
                  // A file with an unsaved edit asks before it goes; once it may, it goes back.
                  if (stack.cover?.kind === 'file') { setLeaveFile(current => current + 1); return false; }
                  return true;
                }}
                onClosed={() => {
                  if (stack.cover?.kind === 'task') popTask();
                  else setSection(layers.base);
                }}>
                {stack.cover.kind === 'task' && sheet ? (
                  <TaskSheet key="task" {...sheet} mode="sheet" onClose={() => setCloseCover(current => current + 1)} />
                ) : innerModel ? (
                  <InnerScene
                    key={stack.cover.kind}
                    scene={innerModel.scene}
                    text={innerModel.text}
                    items={innerModel.items}
                    state={{ ...innerModel.state, ...shape }}
                    content={contentFor(innerModel.scene)}
                    contentWidth={contentWidth}
                    onAction={onAction}
                  />
                ) : null}
              </PageSheet>
            ) : null}
          </PageSheet>
        ) : null}
      </View>
    </WorkspaceHostProvider>
  );
}
