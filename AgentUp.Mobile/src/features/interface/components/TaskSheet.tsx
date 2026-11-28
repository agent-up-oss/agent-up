import { Pressable, ScrollView, StyleSheet, Text, View } from 'react-native';
import { agentUpTheme, auBox, auText } from '@agent-up/design-system/native';
import { MarkdownView } from '@agent-up/chat';
import { SheetHead } from '@/features/shell/components/SheetHead';
import type { TaskComment } from '../models/TaskQueue';
import { memberInitials } from '../models/TaskSource';
import { avatarHue, commentAge, conversationView, labelPaint, type CommentRead, type TaskDetail } from '../providers/TaskRepositoryProvider';

type TaskSheetProps = {
  detail: TaskDetail;
  /** The conversation, a read that failed, or null while it is still being read. */
  comments: CommentRead;
  mode: 'sheet' | 'page';
  onClose: () => void;
  /** Reads the conversation again after a failed read. */
  onRetry: () => void;
};

/**
 * One task opened from a repository: its title and where it stands, its labels, who opened it, its
 * description rendered as markdown - plain text included, since plain text is markdown too - and
 * its conversation. In a sheet the head is the grabber; in a page a back chevron leads it.
 */
export function TaskSheet({ detail, comments, mode, onClose, onRetry }: TaskSheetProps) {
  const conversation = conversationView(comments, detail.commentCount);
  return (
    <View testID="task-sheet" style={styles.view}>
      {mode === 'sheet' ? (
        <SheetHead testID="task-sheet-head" title={detail.title} subtitle={detail.meta} onClose={onClose} closeLabel="Back to the repository" />
      ) : (
        <View style={styles.pageHead}>
          <Pressable accessibilityRole="button" accessibilityLabel="Back to the repository" onPress={onClose} style={styles.back}>
            <Text style={styles.backGlyph}>‹</Text>
          </Pressable>
          <View style={styles.heading}>
            <Text accessibilityRole="header" numberOfLines={1} style={styles.title}>{detail.title}</Text>
            <Text numberOfLines={1} style={styles.meta}>{detail.meta}</Text>
          </View>
        </View>
      )}
      <ScrollView style={styles.body} contentContainerStyle={styles.bodyContent}>
        {detail.author || detail.labels.length ? (
          <View style={styles.facts}>
            {detail.author ? (
              <View testID="task-sheet-author" style={styles.person}>
                <Avatar name={detail.author} />
                <Text style={styles.personName}>{detail.author}</Text>
              </View>
            ) : null}
            {detail.labels.map(label => <Label key={label.name} name={label.name} color={label.color} />)}
          </View>
        ) : null}
        <View testID="task-sheet-description" style={styles.description}>
          <MarkdownView markdown={detail.markdown} />
        </View>
        {conversation.shown ? (
          <View testID="task-sheet-comments" style={styles.thread}>
            <View style={styles.sectionRow}>
              <Text style={styles.section}>{`Comments · ${conversation.count}`}</Text>
              {conversation.failed ? (
                <Pressable testID="task-sheet-comments-retry" accessibilityRole="button" accessibilityLabel="Retry comments" onPress={onRetry} style={styles.retry}>
                  <Text style={styles.retryText}>Retry</Text>
                </Pressable>
              ) : null}
            </View>
            {conversation.comments.map(comment => <Comment key={comment.id} comment={comment} />)}
          </View>
        ) : null}
      </ScrollView>
    </View>
  );
}

/** A person's round banner, on the fill their initials pick - the same one the scenes draw. */
function Avatar({ name }: { name: string }) {
  const initials = memberInitials(name);
  const fill = agentUpTheme.colors[`avatar${avatarHue(initials)}` as keyof typeof agentUpTheme.colors];
  return (
    <View style={[styles.avatar, { backgroundColor: fill }]}>
      <Text style={styles.avatarText}>{initials}</Text>
    </View>
  );
}

/** A host label: a tint of the host's colour, or the neutral chip when the host gives none. */
function Label({ name, color }: { name: string; color?: string | null }) {
  const paint = labelPaint(color);
  return (
    <View testID="task-sheet-label" style={[styles.label, paint ? { backgroundColor: paint.background, borderColor: paint.border } : null]}>
      <Text style={[styles.labelText, paint ? { color: paint.text } : null]}>{name}</Text>
    </View>
  );
}

function Comment({ comment }: { comment: TaskComment }) {
  return (
    <View testID="task-sheet-comment" style={styles.comment}>
      <View style={styles.commentHead}>
        <Avatar name={comment.author || '?'} />
        <Text style={styles.personName}>{comment.author}</Text>
        <Text style={styles.age}>{commentAge(comment.createdAt, new Date())}</Text>
      </View>
      <MarkdownView markdown={comment.body || '_No text._'} />
    </View>
  );
}

const styles = StyleSheet.create({
  view: { flex: 1, backgroundColor: agentUpTheme.colors.canvas },
  pageHead: { ...auBox('sheetHeader'), flexDirection: 'row', alignItems: 'center', gap: 10 },
  back: { width: 24, height: 32, alignItems: 'center', justifyContent: 'center', marginLeft: -4 },
  backGlyph: { color: agentUpTheme.colors.textSecondary, fontSize: 26, lineHeight: 28 },
  heading: { ...auBox('sheetHeading'), flex: 1, minWidth: 0, gap: 2 },
  title: auText('sheetTitle'),
  meta: auText('sheetStatus'),
  body: { flex: 1 },
  // A long description reads as a column, not across a whole desktop window.
  bodyContent: { ...auBox('sheetContent'), paddingBottom: 40, width: '100%', maxWidth: 760, alignSelf: 'center', gap: 16 },
  facts: { flexDirection: 'row', flexWrap: 'wrap', alignItems: 'center', gap: 8 },
  person: { flexDirection: 'row', alignItems: 'center', gap: 8, marginRight: 4 },
  personName: { ...auText('sheetSectionTitle'), color: agentUpTheme.colors.textPrimary },
  avatar: { width: 24, height: 24, borderRadius: 12, alignItems: 'center', justifyContent: 'center' },
  avatarText: { color: agentUpTheme.colors.onAvatar, fontSize: 11, fontWeight: '600' },
  label: { ...auBox('badge'), minHeight: 24, paddingVertical: 2, justifyContent: 'center' },
  labelText: auText('badge'),
  description: { gap: 8 },
  thread: { gap: 12, paddingTop: 8 },
  sectionRow: { flexDirection: 'row', alignItems: 'center', justifyContent: 'space-between', marginTop: 8 },
  section: auText('fieldLabel'),
  retry: { ...auBox('chip'), justifyContent: 'center' },
  retryText: auText('chip'),
  comment: { ...auBox('quiet'), borderWidth: 1, borderRadius: agentUpTheme.radii.xl, padding: 14, gap: 8 },
  commentHead: { flexDirection: 'row', alignItems: 'center', gap: 8 },
  age: { ...auText('muted'), marginLeft: 'auto' },
});
