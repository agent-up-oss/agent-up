export type RootLaunchDestination = 'pending' | 'connect' | 'workspace';

export function rootLaunchDestination(ready: boolean, hasValidLogin: boolean): RootLaunchDestination {
  if (!ready) return 'pending';
  return hasValidLogin ? 'workspace' : 'connect';
}
