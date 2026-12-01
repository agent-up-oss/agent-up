/**
 * Gesture rules for a page sheet: a team member over the team, or an application or a file over
 * that member. It covers the whole sheet it opens over, and its head is the handle: dragging the head down,
 * or tapping its grabber, closes it. The page under the head keeps its own scrolling. Kept free of
 * React Native so the rules a finger runs into are tested under plain Node.
 *
 * Offsets are how far the sheet has moved down from fully open, in points.
 */

/** The head's height when it has not been measured yet. */
export const pageSheetHandleFallback = 96;
/**
 * How far below the head a drag still belongs to the sheet. A finger aiming for the head lands a
 * little short as often as on it, and the gesture should not depend on hitting it exactly.
 */
export const pageSheetHandleReach = 40;
/** How far a drag must move before it counts as one, so a tap on the grabber or Reload stays a tap. */
export const pageSheetDragSlop = 4;
/** Release speed, in points per millisecond, that reads as a flick down. */
export const pageSheetFlickVelocity = 0.45;
/** The share of the sheet a slow drag must cover before releasing it closes the sheet... */
export const pageSheetCloseShare = 0.2;
/** ...or this many points, whichever comes first, so a tall sheet does not ask for a longer pull. */
export const pageSheetCloseDistance = 96;
/** How far the sheet follows a finger that pulls it up past fully open, as a fraction of the pull. */
export const pageSheetOvershootResistance = 0.2;

/**
 * Whether a move belongs to the sheet. A downward drag that starts on its head does, and so does one
 * that starts just short of it on either side: the head reaches `handleHeight` down the sheet and
 * the grip reaches `pageSheetHandleReach` past it. A drag counts as downward while it moves more down
 * than sideways, so a slightly slanted pull still closes the sheet.
 */
export function pageSheetTakesDrag(input: { fromTop: number; handleHeight: number | null; dx: number; dy: number }): boolean {
  const { fromTop, dx, dy } = input;
  const handle = input.handleHeight && input.handleHeight > 0 ? input.handleHeight : pageSheetHandleFallback;
  if (fromTop < -pageSheetHandleReach || fromTop > handle + pageSheetHandleReach) return false;
  return dy >= pageSheetDragSlop && dy > Math.abs(dx) * 0.75;
}

/** How a page sheet first appears: a push slides up; a replace is already open. */
export type PageSheetAppear = 'animated' | 'open';

/** Where the sheet rests before its first paint. A replace must not start off-screen. */
export function pageSheetRestOffset(appear: PageSheetAppear, height: number): number {
  return appear === 'open' ? 0 : height;
}

/**
 * Whether a newly open full-screen sheet should steal screen-reader focus. Web's
 * `findNodeHandle` throws, so the PWA must not take that path.
 */
export function pageSheetFocuses(platform: string): boolean {
  return platform !== 'web';
}

/** The sheet's offset while a finger drags it by `dy` (down is positive). */
export function pageSheetDraggedOffset(dy: number): number {
  return dy >= 0 ? dy : dy * pageSheetOvershootResistance;
}

/** Where a released sheet comes to rest: a flick down or a short pull closes it, anything else reopens it. */
export function settlePageSheet(input: { offset: number; velocity: number; height: number }): 'open' | 'closed' {
  const { offset, velocity, height } = input;
  if (velocity >= pageSheetFlickVelocity) return 'closed';
  if (velocity <= -pageSheetFlickVelocity) return 'open';
  return offset > Math.min(height * pageSheetCloseShare, pageSheetCloseDistance) ? 'closed' : 'open';
}
