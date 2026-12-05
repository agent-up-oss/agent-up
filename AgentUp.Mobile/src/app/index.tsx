import { useEffect } from 'react';
import { useLocalSearchParams } from 'expo-router';
import * as SplashScreen from 'expo-splash-screen';
import { ServerSetupScreen } from '@/features/servers/components/ServerSetupScreen';
import { WorkspaceLaunchHandoff } from '@/features/servers/components/WorkspaceLaunchHandoff';
import { useServers } from '@/features/servers/controllers/ServersContext';
import { emitIosBootReady } from '@/features/servers/providers/IosBootProbeProvider';
import { rootIndexView } from '@/features/servers/providers/RootLaunchProvider';

function first(value?: string | string[]): string | undefined {
  return Array.isArray(value) ? value[0] : value;
}

export default function RootIndex() {
  const { hasValidLogin, ready } = useServers();
  const { server, workspace } = useLocalSearchParams<{ server?: string | string[]; workspace?: string | string[] }>();
  const view = rootIndexView(ready, hasValidLogin);
  useEffect(() => {
    emitIosBootReady(view);
    void SplashScreen.hideAsync();
  }, [view]);
  if (view === 'connect') {
    return <ServerSetupScreen presetServerUrl={first(server)} presetWorkspaceId={first(workspace)} />;
  }
  return <WorkspaceLaunchHandoff replace={view === 'workspace-handoff'} />;
}
