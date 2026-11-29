import { Redirect, useLocalSearchParams } from 'expo-router';
import { ServerSetupScreen } from '@/features/servers/components/ServerSetupScreen';
import { useServers } from '@/features/servers/controllers/ServersContext';
import { rootLaunchDestination } from '@/features/servers/providers/RootLaunchProvider';

function first(value?: string | string[]): string | undefined {
  return Array.isArray(value) ? value[0] : value;
}

export default function RootIndex() {
  const { hasValidLogin, ready } = useServers();
  const { server, workspace } = useLocalSearchParams<{ server?: string | string[]; workspace?: string | string[] }>();
  const destination = rootLaunchDestination(ready, hasValidLogin);
  if (destination === 'pending') return null;
  if (destination === 'workspace') return <Redirect href="/(main)/workspace" />;
  return <ServerSetupScreen presetServerUrl={first(server)} presetWorkspaceId={first(workspace)} />;
}
