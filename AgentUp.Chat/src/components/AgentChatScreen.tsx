import { useCallback, useEffect, useMemo, useRef, useState, type ReactNode } from 'react';
import { ActivityIndicator, Pressable, ScrollView, StyleSheet, Text, TextInput, View, useWindowDimensions, type ScrollViewInstance } from 'react-native';
import * as Clipboard from 'expo-clipboard';
import { useSafeAreaInsets } from 'react-native-safe-area-context';
import type { ServerSession } from '@agent-up/server-client';
import { agentUpTheme, auBox, auText } from '@agent-up/design-system/native';
import type { AgentActivityKind, AgentEvent, AgentId, AgentPermission, AgentSession, ServerAutonomy, SessionContext, TranscriptItem } from '../models/AgentSession';
import { authenticateAgent, bindAgent, cancelAgent, decideAgentPermission, enableAgentCapability, getAgent, getAutonomy, getLoop, putAutonomy, putLoopActivation, scheduleAgent, sendAgentMessage, stopAgent, streamAgentEvents, submitAgentLoginCallback, submitAgentLoginCode } from '../providers/AgentApiProvider';
import { AgentLoopControls } from './AgentLoopControls';
import { presentAgentRow } from '../providers/AgentAvailabilityProvider';
import { shouldShowLoopControls } from '../providers/LoopSurfaceProvider';
import { composerState } from '../providers/ComposerProvider';
import { AgentSignIn } from './AgentSignIn';
import { MarkdownView } from './MarkdownView';
import { Arrive, Reveal, useReducedMotion } from './Motion';
import { followAfterScroll } from '../providers/MotionProvider';
import { presentToolItem, ToolCallRow, WorkFoldRow } from './ToolCallRow';
import { TranscriptItemSheet } from './TranscriptItemSheet';
import { opensInSheet, usesSheet } from '../providers/SheetProvider';
import {
  activityHint,
  afterPermissionDecision,
  agentEventText,
  userMessageItem,
  applyPresentedUpdate,
  groupTranscript,
  foldWork,
  activeEntryId,
  workSectionIdForItem,
  endTurn,
  thoughtLabel,
  liveWorkId,
  isFollowing,
  mergeAgentSession,
  mergeContext, contextForState,
  parsePermission,
  permissionOptionLabel,
  permissionOptionTone,
  presentSessionUpdate,
  resolveActivity,
  workSummary,
  unwrapSessionUpdate,
  visibleText,
} from '../providers/AgentEventPresentationProvider';

type AgentTab = 'chat' | 'changes';

/** All this screen needs of a workspace: which one to talk about, and what to call it. */
export type ChatWorkspace = { id: string; displayName: string };

export type AgentChatScreenProps = {
  workspace: ChatWorkspace;
  /** The Server this workspace lives on, or null while the host is still connecting. */
  server: ServerSession | null;
  /**
   * Rendered behind the Changes tab. A host that has nothing to show there omits it and the tab
   * bar goes with it, which is what lets this screen stand alone in a harness app.
   */
  changesPanel?: ReactNode;
  /** Lets a host title its own chrome while this screen is mounted. */
  onPresent?: (presentation: { title: string }) => void;
  /** Opens the host's workspace permission-policy editor when autonomy needs one. */
  onConfigurePolicy?: () => void;
  /**
   * Whether the unattended-loop checklist sits above the transcript. A host that keeps it in its
   * own settings turns it off, so the chat is only the conversation.
   */
  loopControls?: boolean;
};

export function AgentChatScreen({ workspace, server, changesPanel, onPresent, onConfigurePolicy, loopControls = true }: AgentChatScreenProps) {
  const insets = useSafeAreaInsets();
  const window = useWindowDimensions();
  const sheetLayout = usesSheet(window.width);
  const [tab, setTab] = useState<AgentTab>('chat');
  const [session, setSession] = useState<AgentSession | null>(null);
  const [autonomy, setAutonomy] = useState<ServerAutonomy | null>(null);
  const [items, setItems] = useState<TranscriptItem[]>([]);
  const [context, setContext] = useState<SessionContext>({});
  const [permission, setPermission] = useState<AgentPermission | null>(null);
  const [hint, setHint] = useState<{ kind: AgentActivityKind; toolTitle?: string } | null>(null);
  // The one transcript item open in a sheet, by id, so the sheet follows its streamed updates.
  const [sheetItemId, setSheetItemId] = useState<string | null>(null);
  // Finished items the reader unfolded in place on a surface wider than a phone.
  const [openedIds, setOpenedIds] = useState<Record<string, boolean>>({});
  const [expandedRuns, setExpandedRuns] = useState<Record<string, boolean>>({});
  const [message, setMessage] = useState('');
  const [error, setError] = useState<string | null>(null);
  const [busy, setBusy] = useState(false);
  const lastSequence = useRef(0);
  useEffect(() => { onPresent?.({ title: 'Workspace agent' }); }, [onPresent]);

  const applyEvent = useCallback((event: AgentEvent) => {
    if (typeof event.sequence === 'number') lastSequence.current = Math.max(lastSequence.current, event.sequence);
    if (event.type === 'state') {
      const next = event.payload as AgentSession;
      setSession(current => mergeAgentSession(current, next));
      if (next.state !== 'running') setHint(null);
      setContext(current => contextForState(current, next.state));
      return;
    }
    if (event.type === 'prompt_result') { setItems(current => endTurn(current, event.timestamp)); return; }
    if (event.type === 'permission_request') { setPermission(parsePermission(event.payload)); return; }
    if (event.type === 'permission_decision') { setPermission(current => afterPermissionDecision(current, event.payload)); return; }
    if (event.type === 'user_message') {
      setItems(current => [...current, userMessageItem(event.sequence, event.payload, event.timestamp)]);
      return;
    }
    if (event.type !== 'session_update') return;
    const presented = presentSessionUpdate(unwrapSessionUpdate(event.payload));
    if (presented.kind === 'context') { setContext(current => mergeContext(current, presented.context)); return; }
    if (presented.kind === 'ignore') return;
    const nextHint = activityHint(presented);
    if (nextHint) setHint(current => nextHint.kind === 'tool' && !nextHint.toolTitle ? { ...nextHint, toolTitle: current?.toolTitle } : nextHint);
    setItems(current => applyPresentedUpdate(current, `${event.sequence}`, presented, event.timestamp));
  }, []);

  useEffect(() => {
    if (!server) return;
    lastSequence.current = 0;
    const controller = new AbortController();
    const load = async () => {
      while (!controller.signal.aborted) {
        try {
          const value = await getAgent(server, workspace.id);
          let status: ServerAutonomy | null = null;
          try { status = await getAutonomy(server, workspace.id); }
          catch { status = null; }
          if (!controller.signal.aborted) {
            setSession(current => mergeAgentSession(current, value));
            setAutonomy(status);
          }
          return;
        }
        catch (cause) {
          if (!controller.signal.aborted) { setError(readError(cause)); await delay(1500); }
        }
      }
    };
    const connect = async () => {
      while (!controller.signal.aborted) {
        try { await streamAgentEvents(server, workspace.id, lastSequence.current, applyEvent, controller.signal); if (!controller.signal.aborted) await delay(500); }
        catch (cause) { if (!controller.signal.aborted) { setError(readError(cause)); await delay(1500); } }
      }
    };
    void load();
    void connect();
    return () => { controller.abort(); };
  }, [server, workspace.id, applyEvent]);

  // Adapts this client's own authenticated transport into the shared module's interface, so the
  // sign-in module never has to know how mobile reaches its Server.
  const loginApi = useMemo(
    () => server
      ? {
          submitCode: async (code: string) => { await submitAgentLoginCode(server, workspace.id, code); },
          submitCallback: async (url: string) => { await submitAgentLoginCallback(server, workspace.id, url); },
        }
      : null,
    [server, workspace.id],
  );
  const copyToClipboard = useCallback((value: string) => Clipboard.setStringAsync(value), []);

  useEffect(() => {
    if (!server || !session?.loop?.active) return;
    let cancelled = false;
    const timer = setInterval(() => {
      void getLoop(server, workspace.id)
        .then(loop => { if (!cancelled) setSession(current => current ? { ...current, loop } : current); })
        .catch(cause => { if (!cancelled) setError(readError(cause)); });
    }, 500);
    return () => { cancelled = true; clearInterval(timer); };
  }, [server, workspace.id, session?.loop?.active]);

  const runLoop = async (work: () => Promise<void>) => {
    if (!server || busy) return;
    setBusy(true); setError(null);
    try { await work(); }
    catch (cause) { setError(readError(cause)); }
    finally { setBusy(false); }
  };
  const enableAutonomy = () => void runLoop(async () => {
    if (!server) return;
    await putAutonomy(server, true);
    setAutonomy(await getAutonomy(server, workspace.id));
  });
  const activateLoop = () => void runLoop(async () => {
    if (!server) return;
    await putLoopActivation(server, workspace.id, true);
    const loop = await getLoop(server, workspace.id);
    setSession(current => current ? { ...current, loop } : current);
    setAutonomy(await getAutonomy(server, workspace.id));
  });
  const cancelLoop = () => void runLoop(async () => {
    if (!server) return;
    await putLoopActivation(server, workspace.id, false);
    const loop = await getLoop(server, workspace.id);
    setSession(current => current ? { ...current, loop } : current);
  });

  const activity = resolveActivity({ state: session?.state, error: session?.error, hasPermission: Boolean(permission), hint });
  const selectedAgentName = session?.agents.find(agent => agent.agent === session.agent)?.displayName ?? session?.agent ?? 'Agent';
  const waiting = busy || session?.state === 'running' || Boolean(permission) || session?.state === 'authentication_required' || session?.state === 'authenticating';
  const blocks = useMemo(() => groupTranscript(items), [items]);
  const openWorkId = liveWorkId(blocks, session?.state === 'running' || Boolean(permission));
  const liveBlock = blocks.find(block => block.type === 'work' && block.id === openWorkId);
  const liveEntryId = liveBlock?.type === 'work' ? activeEntryId(liveBlock.items, true, activity.kind === 'thinking') : undefined;
  const sheetItem = sheetLayout && sheetItemId ? items.find(item => item.id === sheetItemId) : undefined;
  const openItem = useCallback((item: TranscriptItem) => {
    if (!opensInSheet(item)) return;
    if (sheetLayout) {
      setSheetItemId(item.id);
      return;
    }
    setOpenedIds(current => ({ ...current, [item.id]: !current[item.id] }));
  }, [sheetLayout]);
  const closeSheet = useCallback(() => setSheetItemId(null), []);
  // A sheet already open when the window grows past phone width becomes an in-place expansion.
  useEffect(() => {
    if (sheetLayout || sheetItemId === null) return;
    const id = sheetItemId;
    setOpenedIds(current => ({ ...current, [id]: true }));
    const sectionId = workSectionIdForItem(blocks, id);
    if (sectionId) setExpandedRuns(current => ({ ...current, [sectionId]: true }));
    setSheetItemId(null);
  }, [sheetLayout, sheetItemId, blocks]);
  // The transcript follows new output while the reader is at the end, and stays put once they scroll up.
  const scroll = useRef<ScrollViewInstance>(null);
  const following = useRef(true);
  const lastOffset = useRef(0);
  const reducedMotion = useReducedMotion();
  const choose = async (agent: AgentId) => {
    if (!server) return; setBusy(true); setError(null);
    try {
      await bindAgent(server, workspace.id, agent);
      const next = await scheduleAgent(server, workspace.id, agent);
      setSession(current => mergeAgentSession(current, next));
    }
    catch (cause) { setError(readError(cause)); }
    finally { setBusy(false); }
  };
  const enable = async (agent: AgentId) => {
    if (!server) return; setBusy(true); setError(null);
    try {
      await enableAgentCapability(server, agent);
      const next = await getAgent(server, workspace.id);
      setSession(current => mergeAgentSession(current, next));
    }
    catch (cause) { setError(readError(cause)); }
    finally { setBusy(false); }
  };
  const authenticate = async (methodId: string) => {
    if (!server) return;
    setError(null);
    try {
      const next = await authenticateAgent(server, workspace.id, methodId);
      setSession(current => mergeAgentSession(current, next));
    }
    catch (cause) { setError(readError(cause)); }
  };
  // A running turn does not block sending: the Server queues the message as steering for the next turn.
  const composer = composerState({ state: session?.state, permission: Boolean(permission), busy });
  const steering = composer.steering;
  const sendBlocked = composer.blocked;
  const send = async () => {
    const text = message.trim(); if (!server || !text || sendBlocked) return;
    setMessage(''); setBusy(true); setError(null);
    try { await sendAgentMessage(server, workspace.id, text); }
    catch (cause) { setMessage(text); setError(readError(cause)); }
    finally { setBusy(false); }
  };
  const decide = async (optionId: string) => {
    if (!server || !permission) return;
    try { await decideAgentPermission(server, workspace.id, permission.requestId, optionId); setPermission(null); }
    catch (cause) { setError(readError(cause)); }
  };

  return <View style={styles.screen}>
    <View style={styles.content}>{tab === 'changes' && changesPanel
      ? <View style={styles.changesPane}>{changesPanel}</View>
      : <View style={styles.chat}>
          <View style={styles.heading}>
            <View style={styles.headingCopy}>
              <Text style={styles.chatTitle}>{workspace.displayName}</Text>
              <View style={styles.statusRow}>
                <View style={[styles.dot, activityDot[activity.kind]]} />
                <Text style={styles.status}>{session?.agent ? selectedAgentName : session?.boundAgent ? `${session.boundAgent} · bound` : 'No agent'} · {activity.label}</Text>
              </View>
            </View>
            <View style={styles.headingActions}>
              {session?.state === 'running' && <Pressable accessibilityRole="button" style={styles.cancel} onPress={() => { if (!server) return; void cancelAgent(server, workspace.id).then(() => { setPermission(null); setHint(null); }).catch(cause => setError(readError(cause))); }}><Text style={styles.cancelText}>Cancel</Text></Pressable>}
              {session?.agent && <Pressable accessibilityRole="button" style={styles.stop} onPress={() => { if (!server) return; void stopAgent(server, workspace.id).then(() => { setSession(current => mergeAgentSession(current, null)); setItems([]); setContext({}); setPermission(null); setHint(null); }).catch(cause => setError(readError(cause))); }}><Text style={styles.stopText}>Stop</Text></Pressable>}
            </View>
          </View>
          {loopControls && shouldShowLoopControls(session?.state) && <AgentLoopControls
            autonomy={autonomy}
            loop={session?.loop}
            busy={busy}
            onEnable={enableAutonomy}
            onActivate={activateLoop}
            onCancel={cancelLoop}
            onConfigurePolicy={onConfigurePolicy}
          />}
          {hasContext(context) && <View style={styles.chips}>
            {context.title ? <Text style={styles.chip}>{context.title}</Text> : null}
            {context.mode ? <Text style={styles.chip}>Mode · {context.mode}</Text> : null}
            {context.usage ? <Text style={styles.chip}>{context.usage}</Text> : null}
            {context.retrying ? <Text style={styles.chip}>{`Model error, retrying (attempt ${context.retrying})`}</Text> : null}
            {context.compacting ? <Text style={styles.chip}>Compacting context</Text> : null}
          </View>}
          {session?.boundAgent && !session.agent && <Pressable testID="agent-start-bound" accessibilityRole="button" disabled={waiting} onPress={() => void choose(session.boundAgent!)} style={styles.agentButton}><Text style={styles.agentText}>Start {session.boundAgent}</Text></Pressable>}
          {!session?.boundAgent && <View style={styles.picker}><Text testID="agent-picker-prompt" style={styles.prompt}>Choose an ACP agent</Text>{session?.agents?.map(agent => {
            const row = presentAgentRow(agent);
            if (row.canSelect) {
              return <Pressable key={agent.agent} testID={`agent-picker-${agent.agent}`} disabled={waiting} onPress={() => void choose(agent.agent)} style={styles.agentButton}><Text style={styles.agentText}>{agent.displayName}</Text><Text style={styles.available}>{row.status}</Text></Pressable>;
            }
            return (
              <View key={agent.agent} style={[styles.agentUnavailable, row.isBlocked && auBox('choiceDisabled')]}>
                <View style={styles.agentHeading}>
                  <Text style={styles.agentText}>{agent.displayName}</Text>
                  <Text style={styles.unavailable}>{row.status}</Text>
                </View>
                {row.detail ? <Text style={styles.unavailable}>{row.detail}</Text> : null}
                {row.remedy ? <Text style={styles.unavailable}>{row.remedy}</Text> : null}
                {row.canEnable ? <Pressable testID={`agent-enable-${agent.agent}`} accessibilityRole="button" disabled={waiting} onPress={() => void enable(agent.agent)}><Text style={styles.available}>Enable</Text></Pressable> : null}
              </View>
            );
          })}</View>}
          {(session?.state === 'authentication_required' || session?.state === 'authenticating') && <View style={styles.auth}>
            <Text style={styles.permissionTitle}>Sign in to {session.agent}</Text>
            {session.state === 'authenticating' && loginApi && <AgentSignIn challenge={session.loginChallenge} api={loginApi} copy={copyToClipboard} onError={setError} />}
            {session.state === 'authentication_required' && session.authMethods?.map(method => <Pressable key={method.id} testID={`agent-auth-method-${method.id}`} style={styles.option} onPress={() => void authenticate(method.id)}><Text style={styles.optionText}>{method.name}</Text>{method.description && <Text style={styles.meta}>{method.description}</Text>}</Pressable>)}
          </View>}
          <ScrollView
            ref={scroll}
            style={styles.messages}
            contentContainerStyle={styles.messageContent}
            scrollEventThrottle={100}
            onScroll={event => {
              const { contentOffset, layoutMeasurement, contentSize } = event.nativeEvent;
              following.current = followAfterScroll(following.current, lastOffset.current, contentOffset.y, layoutMeasurement.height, contentSize.height);
              lastOffset.current = contentOffset.y;
            }}
            onContentSizeChange={() => { if (following.current) scroll.current?.scrollToEnd({ animated: !reducedMotion }); }}>
            {blocks.map(block => {
              if (block.type === 'user') {
                return <Arrive key={block.item.id}><View style={styles.userBlock}>
                  {block.item.status ? <Text style={styles.steering}>{block.item.status}</Text> : null}
                  <View style={styles.userBubble}><Text style={styles.userText}>{visibleText(block.item.text)}</Text></View>
                </View></Arrive>;
              }
              // What the agent says - midway or at the end - is prose on the canvas and never folds.
              if (block.type === 'summary') {
                return <Arrive key={block.item.id}><View style={styles.reply} testID={block.final ? 'agent-reply' : 'agent-summary'}>
                  {block.final ? <Text style={styles.replyAgent}>{selectedAgentName}</Text> : null}
                  <MarkdownView markdown={block.item.text} />
                </View></Arrive>;
              }
              const live = block.id === openWorkId;
              const open = expandedRuns[block.id] ?? live;
              const activeId = live ? liveEntryId : undefined;
              // Sections unfold in place; the items inside them open in a sheet on a phone, in place when wider.
              const renderItem = (item: TranscriptItem) => {
                const itemLive = item.id === activeId;
                return <Arrive key={item.id}><TranscriptRow item={item} live={itemLive} expanded={itemLive || Boolean(openedIds[item.id])} onOpen={openItem} /></Arrive>;
              };
              return <Arrive key={block.id}><View style={styles.run} testID="agent-work">
                {!live && <Pressable accessibilityRole="button" onPress={() => setExpandedRuns(current => ({ ...current, [block.id]: !open }))} style={styles.runHeader}><Text style={styles.runSummary}>{workSummary(block.items, block.duration)}</Text><Text style={styles.runSummary}>{open ? '▾' : '▸'}</Text></Pressable>}
                <Reveal open={open}><View style={styles.runEntries}>{foldWork(block.items, item => presentToolItem(item).summary, activeId).map(entry =>
                  entry.type === 'fold'
                    ? <WorkFoldRow key={entry.id} entry={entry} renderItem={renderItem} keepOpen={entry.items.some(item => openedIds[item.id])} />
                    : renderItem(entry.item))}</View></Reveal>
              </View></Arrive>;
            })}
          </ScrollView>
          {permission && <View style={styles.permission}>
            <Text style={styles.permissionKicker}>Decision needed</Text>
            <Text style={styles.permissionTitle}>{permission.title}</Text>
            {permission.detail ? <Text style={styles.permissionDetail}>{permission.detail}</Text> : null}
            {permission.locations.map(path => <Text key={path} style={styles.location}>{path}</Text>)}
            <View style={styles.options}>{permission.options.map(option => {
              const tone = permissionOptionTone(option.kind);
              return <Pressable key={option.optionId} accessibilityRole="button" accessibilityLabel={permissionOptionLabel(option)} style={[styles.option, tone === 'allow' && styles.allow, tone === 'reject' && styles.reject]} onPress={() => void decide(option.optionId)}><Text style={[styles.optionText, tone === 'allow' && styles.allowText, tone === 'reject' && styles.rejectText]}>{permissionOptionLabel(option)}</Text></Pressable>;
            })}</View>
          </View>}
          {error && <Text style={styles.error}>{error}</Text>}
          {sheetItem && <TranscriptItemSheet item={sheetItem} live={sheetItem.id === liveEntryId} onClose={closeSheet} />}
          {session?.sessionId && <View style={styles.composer}>
            <TextInput accessibilityLabel="Message the agent" multiline value={message} onChangeText={setMessage} editable={composer.editable} placeholder={permission ? 'Choose an option to continue…' : 'Ask the agent…'} placeholderTextColor={agentUpTheme.colors.textFaint} style={styles.input}/>
            <Pressable accessibilityRole="button" accessibilityLabel={steering ? 'Steer' : 'Send'} disabled={sendBlocked || busy || !message.trim()} onPress={() => void send()} style={[styles.send, (sendBlocked || busy || !message.trim()) && styles.disabled]}>{busy ? <ActivityIndicator color={agentUpTheme.colors.onAccent} /> : <Text style={styles.sendText}>{steering ? 'Steer' : 'Send'}</Text>}</Pressable>
          </View>}
        </View>}
    </View>
    {changesPanel ? <View style={[styles.bottomBar, { paddingBottom: insets.bottom + 8 }]}><TabButton label="Chat" active={tab === 'chat'} onPress={() => setTab('chat')} /><TabButton label="Changes" active={tab === 'changes'} onPress={() => setTab('changes')} /></View> : null}
  </View>;
}

function TranscriptRow({ item, live, expanded, onOpen }: { item: TranscriptItem; live: boolean; expanded: boolean; onOpen: (item: TranscriptItem) => void }) {
  if (item.role === 'thought') {
    // A thought is one line, streaming in place while the agent is still thinking; tapping it opens the whole thought.
    return <Pressable testID={`agent-thought-${item.id}`} accessibilityRole="button" accessibilityHint="Opens the whole thought" onPress={() => onOpen(item)} style={styles.thought}>
      <Text style={styles.thoughtLabel}>{thoughtLabel(item, live)}</Text>
      <Reveal open={expanded}><Text style={styles.thoughtBody}>{visibleText(item.text)}</Text></Reveal>
    </Pressable>;
  }
  if (item.role === 'tool') return <ToolCallRow item={item} active={expanded} onOpen={onOpen} />;
  if (item.role === 'plan') {
    return <View style={styles.work}><Text style={styles.role}>Plan</Text>{item.entries?.map(entry => <Text key={entry.content} style={styles.planEntry}>{statusMark(entry.status)} {entry.content}</Text>) ?? <Text style={styles.workBody}>{item.text}</Text>}</View>;
  }
  // What the agent says between steps reads as prose, like the reply.
  return <MarkdownView markdown={item.text} />;
}

function hasContext(context: SessionContext) { return Boolean(context.title || context.mode || context.usage || context.compacting || context.retrying); }
function statusMark(status: string) { return status === 'completed' ? '✓' : status === 'in_progress' ? '●' : '○'; }
function readError(value: unknown) { return value instanceof Error ? value.message : String(value); }
function delay(ms: number) { return new Promise(resolve => setTimeout(resolve, ms)); }
const activityDot: Record<AgentActivityKind, { backgroundColor: string }> = {
  idle: { backgroundColor: agentUpTheme.colors.textMuted },
  ready: { backgroundColor: agentUpTheme.colors.accentSoft },
  thinking: { backgroundColor: agentUpTheme.colors.textInfo },
  writing: { backgroundColor: agentUpTheme.colors.accentSoft },
  tool: { backgroundColor: agentUpTheme.colors.textWarning },
  plan: { backgroundColor: agentUpTheme.colors.textWarning },
  permission: { backgroundColor: agentUpTheme.colors.textWarning },
  auth: { backgroundColor: agentUpTheme.colors.textWarning },
  running: { backgroundColor: agentUpTheme.colors.accentSoft },
  compacting: { backgroundColor: agentUpTheme.colors.textInfo },
  stopped: { backgroundColor: agentUpTheme.colors.textMuted },
  error: { backgroundColor: agentUpTheme.colors.statusDanger },
};

function TabButton({ label, active, onPress }: { label: string; active: boolean; onPress: () => void }) {
  return <Pressable accessibilityRole="button" accessibilityState={{ selected: active }} onPress={onPress} style={[styles.tabButton, active && styles.tabButtonActive]}><Text style={[styles.tabLabel, active && styles.tabLabelActive]}>{label}</Text></Pressable>;
}

const styles = StyleSheet.create({
  screen: { flex: 1, backgroundColor: agentUpTheme.colors.canvas },
  content: { flex: 1 },
  chat: { flex: 1, width: '100%', padding: agentUpTheme.spacing[4], gap: 10 },
  changesPane: { flex: 1, paddingHorizontal: agentUpTheme.spacing[5], paddingTop: agentUpTheme.spacing[4], paddingBottom: 8 },
  heading: { flexDirection: 'row', justifyContent: 'space-between', alignItems: 'flex-start', gap: 12 },
  headingCopy: { flex: 1, minWidth: 0 },
  headingActions: { flexDirection: 'row', gap: 8 },
  chatTitle: auText('pageTitle'),
  statusRow: { flexDirection: 'row', alignItems: 'center', gap: 8, marginTop: 4 },
  status: auText('muted'),
  dot: { width: 8, height: 8, borderRadius: 4, backgroundColor: agentUpTheme.colors.textMuted },
  cancel: { ...auBox('button', 'buttonSecondary', 'buttonCompact'), paddingHorizontal: 10 },
  cancelText: auText('buttonSecondary', 'buttonCompact'),
  stop: { ...auBox('button', 'buttonDanger', 'buttonCompact'), paddingHorizontal: 10 },
  stopText: auText('button', 'buttonCompact'),
  chips: { flexDirection: 'row', flexWrap: 'wrap', gap: 6 },
  chip: { ...auBox('badge'), ...auText('badge'), overflow: 'hidden' },
  picker: { gap: 8, marginTop: 8 },
  prompt: { ...auText('fieldLabel') },
  agentButton: { ...auBox('choice'), flexDirection: 'row', justifyContent: 'space-between', alignItems: 'center' },
  agentUnavailable: { ...auBox('choice'), gap: 6 },
  agentHeading: { flexDirection: 'row', justifyContent: 'space-between', alignItems: 'center', gap: 16 },
  agentText: auText('workspaceName'),
  available: auText('accent'),
  unavailable: auText('muted'),
  disabled: { opacity: 0.4 },
  messages: { flex: 1 },
  messageContent: { gap: 10, paddingVertical: 10 },
  reply: { ...auBox('chatReply'), gap: 6 },
  replyAgent: auText('chatReplyAgent'),
  // The row spans the transcript and pushes the bubble right: shrinking the row instead made the
  // bubble's 80% a fraction of its own text, so short messages wrapped word by word.
  userBlock: { alignSelf: 'stretch', alignItems: 'flex-end', gap: 4 },
  steering: auText('muted'),
  userBubble: { ...auBox('chatUser'), alignSelf: 'flex-end' },
  userText: { ...auText('workspaceName'), lineHeight: 20 },
  run: { gap: 8 },
  runEntries: { gap: 8 },
  runHeader: { ...auBox('chatRun'), flexDirection: 'row', justifyContent: 'space-between', alignItems: 'center' },
  runSummary: auText('muted'),
  thought: auBox('chatThought'),
  thoughtBody: auText('chatThoughtBody'),
  work: { ...auBox('chatWork'), gap: 2 },
  planEntry: { ...auText('muted'), lineHeight: 20 },
  workBody: { ...auText('muted'), lineHeight: 20 },
  role: { ...auText('fieldLabel') },
  thoughtLabel: auText('toolCallSummary'),
  meta: { ...auText('muted'), marginTop: 4 },
  permission: { ...auBox('card'), borderColor: agentUpTheme.colors.borderDanger, gap: 8 },
  auth: { ...auBox('card'), gap: 8 },
  permissionKicker: { ...auText('fieldLabel'), color: agentUpTheme.colors.textWarning },
  permissionTitle: { ...auText('pageTitle'), fontSize: agentUpTheme.typography.sizeSm },
  permissionDetail: auText('workspaceName'),
  location: { ...auText('muted'), fontSize: agentUpTheme.typography.sizeXs },
  options: { flexDirection: 'row', flexWrap: 'wrap', gap: 7 },
  option: { ...auBox('button', 'buttonSecondary', 'buttonCompact') },
  allow: auBox('button', 'buttonCompact'),
  reject: auBox('button', 'buttonDanger', 'buttonCompact'),
  optionText: auText('buttonSecondary', 'buttonCompact'),
  allowText: auText('button', 'buttonCompact'),
  rejectText: auText('button', 'buttonCompact'),
  error: auText('badgeDanger'),
  composer: { flexDirection: 'row', alignItems: 'flex-end', gap: 8 },
  input: { flex: 1, maxHeight: 130, ...auBox('input'), ...auText('input') },
  send: { ...auBox('button'), minWidth: 64, alignItems: 'center', justifyContent: 'center' },
  sendText: auText('button'),
  bottomBar: { ...auBox('mobileTabBar'), flexDirection: 'row', gap: 10, paddingHorizontal: 14, paddingTop: 10 },
  tabButton: { ...auBox('subtab'), flex: 1, alignItems: 'center', justifyContent: 'center' },
  tabButtonActive: auBox('subtabSelected'),
  tabLabel: auText('subtab'),
  tabLabelActive: auText('subtabSelected'),
  loginUrl: { ...auText('muted'), color: agentUpTheme.colors.textInfo, textDecorationLine: 'underline' },
  loginCode: { ...auText('mono'), color: agentUpTheme.colors.accentSoft, fontSize: agentUpTheme.typography.sizeUiXl, fontWeight: '600', letterSpacing: 1 },
});
