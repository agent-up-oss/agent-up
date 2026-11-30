import { useRef } from 'react';
import { StyleSheet, View } from 'react-native';
import { useRouter } from 'expo-router';
import { agentUpTheme } from '@agent-up/design-system/native';

export function WorkspaceLaunchHandoff({ replace }: { replace: boolean }) {
  const router = useRouter();
  const started = useRef(false);

  return (
    <View
      testID="ios-boot-handoff"
      style={styles.canvas}
      onLayout={() => {
        if (!replace || started.current) {
          return;
        }
        started.current = true;
        router.replace('/(main)/workspace');
      }}
    />
  );
}

const styles = StyleSheet.create({
  canvas: { flex: 1, backgroundColor: agentUpTheme.colors.canvas },
});
