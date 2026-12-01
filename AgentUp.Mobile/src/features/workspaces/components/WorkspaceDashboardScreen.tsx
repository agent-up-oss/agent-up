import { useCallback, useMemo, useState } from 'react';
import { ActivityIndicator, Pressable, ScrollView, StyleSheet, Text, View } from 'react-native';
import { WorkspacePage } from '@/features/shell/components/WorkspacePage';
import { useWorkspaceHost } from '../controllers/WorkspaceHostContext';
import { useShellConfig } from '@/features/shell/hooks/useShellConfig';
import type { Workspace, WorkspaceApplication } from '../models/Workspace';
import { useWorkspaces } from '../controllers/WorkspacesContext';
import {
  reviewReportFileName,
  saveReviewReport,
} from '../providers/ReviewReportExportProvider';
import { getReviewReportHtml } from '../providers/WorkspacesApiProvider';
import {
  statusDotStyle,
  workspaceBranchLabel,
  workspaceLedState,
  workspaceLifecycleControls,
  workspaceShowsApplications,
  workspaceStatusLabel,
} from '../providers/WorkspaceStatusProvider';
import { PublicIcon } from '@/features/shell/components/PublicIcon';
import { agentUpTheme, auBox, auText } from '@agent-up/design-system/native';
import { newUiBox, newUiText } from '@agent-up/design-system/new-ui-native';

type WorkspaceDashboardScreenProps = {
  workspace: Workspace;
  /** The issue or epic this member is on, drawn above the workspace card. */
  heldWork?: { repo: string; task: string } | null;
  onOpenHeldWork?: () => void;
};

export function WorkspaceDashboardScreen({ workspace, heldWork, onOpenHeldWork }: WorkspaceDashboardScreenProps) {
  const host = useWorkspaceHost(workspace.id);
  const { server, loading, error, refresh, start, stop } = useWorkspaces();
  const [actionPending, setActionPending] = useState(false);
  const [actionError, setActionError] = useState<string | null>(null);
  const [exporting, setExporting] = useState(false);

  const openApplication = useCallback((applicationName: string) => {
    host.open({ kind: 'application', name: applicationName });
  }, [host, workspace.id]);

  const shellConfig = useMemo(() => ({
    title: workspace.displayName,
    rightAction: {
      label: 'Reload',
      accessibilityLabel: 'Reload workspace',
      onPress: () => { void refresh(); },
    },
    sidebarContent: null,
  }), [workspace.displayName, refresh]);

  useShellConfig(shellConfig);

  const applications = workspaceShowsApplications(workspace.state) ? workspace.applications ?? [] : [];
  const showApplications = workspaceShowsApplications(workspace.state);
  const lifecycle = workspaceLifecycleControls(workspace.state);
  const statusLabel = workspaceStatusLabel(workspace.state, workspace.healthState);
  const ledState = workspaceLedState(workspace.state, workspace.healthState);
  const lifecycleDisabled = actionPending || lifecycle.busy;

  const runLifecycle = useCallback(async () => {
    if (lifecycleDisabled) return;
    setActionPending(true);
    setActionError(null);
    try {
      if (lifecycle.action === 'start') await start(workspace.id);
      else await stop(workspace.id);
    } catch (cause) {
      setActionError(cause instanceof Error ? cause.message : 'Could not update the workspace.');
    } finally {
      setActionPending(false);
    }
  }, [lifecycle.action, lifecycleDisabled, start, stop, workspace.id]);

  const exportReport = useCallback(async () => {
    if (!server || exporting) return;
    setExporting(true);
    setActionError(null);
    try {
      const html = await getReviewReportHtml(server, workspace.id);
      if (!html) throw new Error('Could not export the workspace report.');
      await saveReviewReport(html, reviewReportFileName(workspace.displayName));
    } catch (cause) {
      setActionError(cause instanceof Error ? cause.message : 'Could not export the workspace report.');
    } finally {
      setExporting(false);
    }
  }, [exporting, server, workspace.displayName, workspace.id]);

  return (
    <WorkspacePage>
      <ScrollView contentContainerStyle={styles.content} keyboardShouldPersistTaps="handled">
        {heldWork && onOpenHeldWork ? (
          <Pressable
            testID="workspace-held-work"
            accessibilityRole="button"
            accessibilityLabel={`Open ${heldWork.repo} ${heldWork.task}`}
            onPress={onOpenHeldWork}
            style={styles.heldWork}>
            <Text style={styles.heldRepo}>{heldWork.repo}</Text>
            <Text style={styles.heldTask}>{heldWork.task}</Text>
          </Pressable>
        ) : null}
        {/* The workspace is one card, in the Team card style: its controls on the head, its health as a pill. */}
        <View style={styles.card}>
          <View style={styles.cardHead}>
            <Text style={[styles.cardName, styles.grow]}>Workspace</Text>
            <Pressable
              accessibilityRole="button"
              accessibilityLabel={lifecycle.accessibilityLabel}
              accessibilityState={{ disabled: lifecycleDisabled, busy: lifecycle.busy || actionPending }}
              disabled={lifecycleDisabled}
              onPress={() => { void runLifecycle(); }}
              style={[styles.lifecycleButton, lifecycleDisabled && styles.lifecycleButtonDisabled]}>
              <Text style={styles.lifecycleIcon}>{lifecycle.glyph}</Text>
            </Pressable>
            <Pressable
              accessibilityRole="button"
              accessibilityLabel="Export Report"
              accessibilityState={{ disabled: exporting || !server, busy: exporting }}
              disabled={exporting || !server}
              onPress={() => { void exportReport(); }}
              style={[styles.lifecycleButton, (exporting || !server) && styles.lifecycleButtonDisabled]}>
              <PublicIcon name="download" size={14} />
            </Pressable>
          </View>
          <View style={styles.pills}>
            <StatusPill state={ledState} label={statusLabel} live />
            <Text testID="workspace-branch" style={styles.branch}>
              {workspaceBranchLabel(workspace.branch)}
            </Text>
          </View>
        </View>

        {loading && <ActivityIndicator color={agentUpTheme.colors.accent} />}
        {!!error && <Text accessibilityRole="alert" style={styles.error}>{error}</Text>}
        {!!actionError && <Text accessibilityRole="alert" style={styles.error}>{actionError}</Text>}

        {showApplications &&
          <View style={styles.section}>
            <Text style={styles.sectionTitle}>Applications</Text>
            {applications.length === 0
              ? <Text style={styles.empty}>No applications configured.</Text>
              : applications.map(application => (
                <ApplicationRow
                  key={application.name}
                  application={application}
                  onPress={() => openApplication(application.name)}
                />
              ))}
          </View>}
      </ScrollView>
    </WorkspacePage>
  );
}

function ApplicationRow({ application, onPress }: { application: WorkspaceApplication; onPress: () => void }) {
  return (
    <Pressable accessibilityRole="button" accessibilityLabel={`Open application ${application.name}`} onPress={onPress} style={styles.card}>
      <View style={styles.cardHead}>
        <Text style={styles.cardName}>{application.name}</Text>
      </View>
      <View style={styles.pills}>
        <StatusPill state={application.state} label={application.state} />
      </View>
      {application.capabilityStatus && !application.capabilityStatus.canRun &&
        <Text style={styles.empty}>
          {application.capabilityStatus.messages.join(' ') || `${application.capabilityStatus.capabilityId} cannot run`}
        </Text>}
    </Pressable>
  );
}

/** A state as the Team cards show one: a quiet pill with the status dot and its word. */
function StatusPill({ state, label, live = false }: { state: string; label: string; live?: boolean }) {
  return (
    <View style={styles.pill}>
      <View accessibilityElementsHidden importantForAccessibility="no" style={statusDotStyle(state)} />
      <Text accessibilityLiveRegion={live ? 'polite' : undefined} style={styles.pillText}>{label}</Text>
    </View>
  );
}

const styles = StyleSheet.create({
  content: { ...newUiBox('aunRepoList'), gap: 12, paddingVertical: agentUpTheme.spacing[4], paddingBottom: agentUpTheme.spacing[8], width: '100%' },
  card: { ...newUiBox('aunRepoCard'), gap: 12 },
  cardHead: { ...newUiBox('aunRepoCardHead'), flexDirection: 'row', alignItems: 'center', gap: 8 },
  cardName: newUiText('aunRepoCardName'),
  grow: { flex: 1, minWidth: 0 },
  pills: { ...newUiBox('aunRepoCardCounts'), flexDirection: 'row', flexWrap: 'wrap', alignItems: 'center', gap: 8 },
  pill: { ...newUiBox('aunRepoCount'), flexDirection: 'row', alignItems: 'center', alignSelf: 'flex-start', gap: 6 },
  pillText: newUiText('aunMemberStatus'),
  lifecycleButton: { ...auBox('lifecycleButton'), alignItems: 'center', justifyContent: 'center' },
  lifecycleButtonDisabled: auBox('lifecycleButtonDisabled'),
  lifecycleIcon: auText('lifecycleButton'),
  error: auText('badgeDanger'),
  section: { gap: 10 },
  sectionTitle: auText('fieldLabel'),
  empty: auText('muted'),
  heldWork: { ...newUiBox('aunRepoCount'), flexDirection: 'row', alignItems: 'center', alignSelf: 'flex-start', gap: 8 },
  heldRepo: newUiText('aunRepoCountLabel'),
  heldTask: newUiText('aunRepoCountValue'),
  branch: auText('muted'),
});
