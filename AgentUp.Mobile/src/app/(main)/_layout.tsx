import { Redirect } from 'expo-router';
import { CommandCenterShell } from '@/features/interface/components/CommandCenterShell';
import { useServers } from '@/features/servers/controllers/ServersContext';

/**
 * Signed in, the client is the command center: Team, Tasks and Settings, with every workspace
 * opened from the team. It draws its own navigation, so the routes under this group only give
 * a signed-in client somewhere to land.
 */
export default function MainLayout() {
  const { hasValidLogin } = useServers();
  if (!hasValidLogin) return <Redirect href="/connect" />;
  return <CommandCenterShell />;
}
