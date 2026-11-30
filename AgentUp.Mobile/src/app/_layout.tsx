import { useEffect } from 'react';
import { Stack } from 'expo-router';
import Constants from 'expo-constants';
import { StatusBar } from 'expo-status-bar';
import { Platform, StyleSheet } from 'react-native';
import { SafeAreaProvider } from 'react-native-safe-area-context';
import { ServersProvider } from '@/features/servers/controllers/ServersContext';
import { WorkspacesProvider } from '@/features/workspaces/controllers/WorkspacesContext';
import { InterfaceProvider } from '@/features/interface/controllers/InterfaceContext';
import { ReadingFrame } from '@/features/shell/components/ReadingFrame';
import { initializeSentry } from '@/features/telemetry/providers/SentryTelemetryInit';
import { agentUpTheme } from '@agent-up/design-system/native';

export default function RootLayout() {
  useEffect(() => {
    initializeSentry({
      appVersion: Constants.expoConfig?.version,
      platform: Platform.OS,
    });
  }, []);

  return (
    <SafeAreaProvider style={styles.safeArea}>
      <StatusBar style="light" />
      <ReadingFrame>
        <ServersProvider>
          <WorkspacesProvider>
            <InterfaceProvider>
              <Stack screenOptions={{ headerShown: false, contentStyle: { backgroundColor: agentUpTheme.colors.canvas } }}>
                <Stack.Screen name="index" options={{ animation: 'none' }} />
                <Stack.Screen name="connect" options={{ animation: 'none' }} />
                <Stack.Screen name="(main)" options={{ animation: 'none' }} />
              </Stack>
            </InterfaceProvider>
          </WorkspacesProvider>
        </ServersProvider>
      </ReadingFrame>
    </SafeAreaProvider>
  );
}

const styles = StyleSheet.create({
  safeArea: { flex: 1, backgroundColor: agentUpTheme.colors.canvas },
});
