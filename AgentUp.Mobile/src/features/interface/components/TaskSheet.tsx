import { Pressable, ScrollView, StyleSheet, Text, View } from 'react-native';
import { agentUpTheme, auBox, auText } from '@agent-up/design-system/native';
import { MarkdownView } from '@agent-up/chat';
import { SheetHead } from '@/features/shell/components/SheetHead';
import type { TaskDetail } from '../providers/TaskRepositoryProvider';

/**
 * One task opened from a repository: its title, where it lives and stands, and its description
 * rendered as markdown - plain text included, since plain text is markdown too. In a sheet the head
 * is the grabber; in a page a back chevron leads it.
 */
export function TaskSheet({ detail, mode, onClose }: { detail: TaskDetail; mode: 'sheet' | 'page'; onClose: () => void }) {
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
        <View testID="task-sheet-description">
          <MarkdownView markdown={detail.markdown} />
        </View>
      </ScrollView>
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
  bodyContent: { ...auBox('sheetContent'), paddingBottom: 40, width: '100%', maxWidth: 760, alignSelf: 'center' },
});
