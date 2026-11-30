import { type ReactNode } from 'react';
import { StyleSheet, View } from 'react-native';
import { agentUpTheme } from '@agent-up/design-system/native';
import { ReadingContent } from './ReadingContent';

/** A workspace page inside a team member: the body in the reading column. */
export function WorkspacePage({ children }: { children: ReactNode }) {
  return (
    <View style={styles.screen}>
      <ReadingContent>{children}</ReadingContent>
    </View>
  );
}

const styles = StyleSheet.create({
  screen: { flex: 1, backgroundColor: agentUpTheme.colors.canvas },
});
