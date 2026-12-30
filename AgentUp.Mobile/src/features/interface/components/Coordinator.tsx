import { useEffect, useRef, useState } from 'react';
import { Pressable, ScrollView, StyleSheet, Text, TextInput, View } from 'react-native';
import { agentUpTheme, auBox, auText } from '@agent-up/design-system/native';
import { ServerRequestError, type ServerSession } from '@/features/servers/providers/ServerRequestProvider';
import { coordination, type Coordination } from '../providers/CoordinationProvider';

export function Coordinator({ server, open, width }: { width?: number; server: ServerSession; open: (id: string) => void }) {
  const [goal, setGoal] = useState('');
  const [run, setRun] = useState<Coordination | null>(null);
  const [available, setAvailable] = useState(false);
  const [error, setError] = useState('');
  const [failure, setFailure] = useState('');
  const [sending, setSending] = useState(false);
  const version = useRef(0);
  const active = run && !['Complete', 'Blocked', 'Stopped'].includes(run.phase);
  const done = run?.steps.filter(step => step.reply).length ?? 0;
  useEffect(() => {
    const current = ++version.current;
    let timer: ReturnType<typeof setTimeout>;
    async function refresh() {
      try {
        const data = await coordination(server);
        if (current !== version.current || !data) return;
        setAvailable(true);
        setRun(data.run);
        setError('');
        if (!data.run || ['Complete', 'Blocked', 'Stopped'].includes(data.run.phase)) return;
      } catch (e) {
        if (current !== version.current) return;
        if (e instanceof ServerRequestError && [401, 403, 404].includes(e.status)) {
          setAvailable(false);
          return;
        }
        setError('Reconnecting to coordinator…');
      }
      timer = setTimeout(refresh, 2500);
    }
    if (!sending) void refresh();
    return () => { version.current++; clearTimeout(timer); };
  }, [server, sending]);

  async function submit() {
    if (sending) return;
    setFailure('');
    setSending(true);
    try {
      const data = await coordination(server, active ? { cancel: run.id } : { goal: goal.trim() });
      setRun(data?.run ?? null);
      if (!active) setGoal('');
    } catch (e) {
      setFailure(e instanceof Error ? e.message : 'Could not reach coordinator.');
    } finally { setSending(false); }
  }

  if (!available) return null;
  const disabled = sending || run?.phase === 'Stopping' || (!active && !goal.trim());
  return (
    <View style={[styles.card, width ? { width: width - 32, alignSelf: 'center' } : null]}>
      <View style={styles.row}>
        <Text style={styles.title}>Coordinator</Text>
        <Text style={styles.meta}>{run ? run.phase + (run.steps.length ? ' · ' + done + '/' + run.steps.length : '') : 'Local work only'}</Text>
      </View>
      {run && run.steps.length > 0 && <View style={styles.track}>
        <View style={{ backgroundColor: agentUpTheme.colors.accent, width: `${100 * done / run.steps.length}%`, height: 3 }} />
      </View>}
      {run && <ScrollView style={{ maxHeight: 145 }}>
        <Text selectable style={styles.title}>{run.goal}</Text>
        {!!run.detail && <Text selectable style={styles.meta}>{run.detail}</Text>}
        {run.steps.map((step, index) => (
          <Pressable key={step.workspaceId} accessibilityRole="button" onPress={() => open(step.workspaceId)}>
            <Text style={styles.task}>{step.reply ? '✓' : index + 1 + '.'} {step.name} · {step.task} ↗</Text>
          </Pressable>
        ))}
      </ScrollView>}
      {!!(failure || error) && <Text style={styles.meta}>{failure || error}</Text>}
      <View style={styles.row}>
        {!active && <TextInput accessibilityLabel="Team goal" style={styles.field} value={goal}
          placeholder="What should the team accomplish?" placeholderTextColor={agentUpTheme.colors.textSecondary}
          maxLength={4000} onChangeText={setGoal} editable={!sending} />}
        <Pressable accessibilityRole="button" disabled={disabled} onPress={submit}
          style={[styles.button, !active && !disabled && styles.start, disabled && { opacity: 0.5 }]}>
          <Text style={[styles.title, !active && !disabled && { color: agentUpTheme.colors.onAccent }]}>{active ? 'Cancel run' : 'Start'}</Text>
        </Pressable>
      </View>
    </View>
  );
}

const styles = StyleSheet.create({
  track: { height: 3, backgroundColor: agentUpTheme.colors.borderSubtle },
  start: { backgroundColor: agentUpTheme.colors.accent },
  card: { ...auBox('quiet'), borderWidth: 1, borderRadius: agentUpTheme.radii.xl, margin: 12, padding: 14, gap: 8 },
  row: { flexDirection: 'row', alignItems: 'center', justifyContent: 'space-between', gap: 8 },
  title: { ...auText('sheetSectionTitle'), color: agentUpTheme.colors.textPrimary },
  meta: auText('muted'),
  task: { ...auText('muted'), paddingVertical: 6 },
  field: { ...auBox('quiet'), ...auText('muted'), color: agentUpTheme.colors.textPrimary, borderWidth: 1, borderRadius: agentUpTheme.radii.lg, flex: 1, minWidth: 0, padding: 10 },
  button: { ...auBox('quiet'), borderWidth: 1, borderRadius: agentUpTheme.radii.xl, paddingVertical: 10, paddingHorizontal: 18 },
});
