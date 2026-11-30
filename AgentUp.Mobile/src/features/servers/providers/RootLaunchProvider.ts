export type RootLaunchDestination = 'pending' | 'connect' | 'workspace';
export type RootIndexView = 'pending' | 'connect' | 'workspace-handoff';

export function rootLaunchDestination(ready: boolean, hasValidLogin: boolean): RootLaunchDestination {
  if (!ready) return 'pending';
  return hasValidLogin ? 'workspace' : 'connect';
}

export function rootIndexView(ready: boolean, hasValidLogin: boolean): RootIndexView {
  const destination = rootLaunchDestination(ready, hasValidLogin);
  return destination === 'workspace' ? 'workspace-handoff' : destination;
}
