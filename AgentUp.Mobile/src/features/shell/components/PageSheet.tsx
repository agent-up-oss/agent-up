import { useEffect, useLayoutEffect, useMemo, useRef, useState, type ReactNode } from 'react';
import {
  AccessibilityInfo,
  Animated,
  BackHandler,
  PanResponder,
  Platform,
  StyleSheet,
  View,
  findNodeHandle,
  type ViewInstance,
  useWindowDimensions,
} from 'react-native';
import { useSafeAreaInsets } from 'react-native-safe-area-context';
import { auBox } from '@agent-up/design-system/native';
import { SheetLayer, useSheetLayer } from './SheetLayer';
import {
  pageSheetDraggedOffset,
  pageSheetFocuses,
  pageSheetRestOffset,
  pageSheetTakesDrag,
  settlePageSheet,
  type PageSheetAppear,
} from '../providers/PageSheetProvider';

const nativeDriver = Platform.OS !== 'web';
let sheetKeys = 0;
const spring = { damping: 30, stiffness: 320, mass: 1, overshootClamping: true, useNativeDriver: nativeDriver } as const;

/**
 * A page opened as a sheet: on a phone, a team member over the team, and an application or a file
 * over that member. It slides up and its head is the handle - drag the head down, or tap its
 * grabber, to close it. The page under the head keeps its own scrolling.
 *
 * `screen` covers the whole screen below the phone's chrome. `docked` is drawn in the nearest sheet
 * layer, wherever in that layer's page it was opened - a file list, the Git page, the chat - and
 * covers the whole sheet that layer belongs to, head included, so only one full sheet shows at a
 * time. Dragging it down reveals the sheet below. Each sheet is a sheet layer of its own.
 *
 * `onDismiss` answers a drag down, the Android back button and the grabber's own request: return
 * true to close now, or false to stay open (a file with an unsaved edit asks first, and changes
 * `closeRequest` once it may go). A changed `closeRequest` slides the sheet down; `onClosed` follows.
 *
 * `appear` is how the sheet first arrives. A push slides up from off-screen. A replace — switching
 * this covering sheet to another page, or inserting the stack under it — is already open.
 */
export function PageSheet({ placement, closeRequest, onDismiss, onClosed, appear = 'animated', testID, children }: {
  placement: 'screen' | 'docked';
  closeRequest: number;
  onDismiss: () => boolean;
  onClosed: () => void;
  appear?: PageSheetAppear;
  testID?: string;
  children: ReactNode;
}) {
  const window = useWindowDimensions();
  const insets = useSafeAreaInsets();
  const parent = useSheetLayer();
  const topInset = placement === 'screen' ? insets.top : 0;
  const [height, setHeight] = useState(window.height);
  const [key] = useState(() => `page-sheet-${++sheetKeys}`);
  const offset = useRef(new Animated.Value(pageSheetRestOffset(appear, window.height))).current;
  const sheet = useRef<ViewInstance>(null);
  const live = useRef({
    height,
    top: 0,
    handle: null as number | null,
    closing: false,
    start: 0,
    onClosed,
    onDismiss,
    topInset,
    covered: false,
  });
  live.current.height = height;
  live.current.onClosed = onClosed;
  live.current.onDismiss = onDismiss;
  live.current.topInset = topInset;

  const measure = () => sheet.current?.measureInWindow((_x, y) => { live.current.top = y; });
  const focusSheet = () => {
    if (!pageSheetFocuses(Platform.OS)) return;
    const node = sheet.current ? findNodeHandle(sheet.current) : null;
    if (node) AccessibilityInfo.setAccessibilityFocus(node);
  };

  const settle = (target: 'open' | 'closed', velocity = 0) => {
    // A release that settles open after a dismissal started must clear it, or the sheet would
    // refuse every later drag and back press.
    live.current.closing = target === 'closed';
    Animated.spring(offset, { ...spring, toValue: target === 'open' ? 0 : live.current.height, velocity })
      .start(({ finished }) => {
        if (!finished) return;
        if (target === 'closed') live.current.onClosed();
        else {
          measure();
          // A full-screen sheet takes screen-reader focus once it is open.
          if (placement === 'screen') focusSheet();
        }
      });
  };
  const dismiss = (velocity = 0) => {
    if (live.current.closing) return;
    settle(live.current.onDismiss() ? 'closed' : 'open', velocity);
  };

  const opened = useRef(false);
  useEffect(() => {
    if (opened.current) return;
    opened.current = true;
    if (appear === 'open') {
      measure();
      if (placement === 'screen') focusSheet();
      return;
    }
    settle('open');
  });

  const firstRequest = useRef(closeRequest);
  useEffect(() => {
    if (closeRequest === firstRequest.current || live.current.closing) return;
    settle('closed');
  }, [closeRequest]);

  // The newest sheet hears the back button first; it answers as a drag down would.
  useEffect(() => {
    const subscription = BackHandler.addEventListener('hardwareBackPress', () => {
      dismiss();
      return true;
    });
    return () => subscription.remove();
  }, []);

  const responder = useMemo(() => {
    // PanResponder sets `y0` only once a responder is granted; before that, where the finger went
    // down is where it is now less how far it has moved.
    const takes = (moveY: number, dx: number, dy: number) =>
      !live.current.closing && !live.current.covered && pageSheetTakesDrag({
        fromTop: moveY - dy - live.current.top - live.current.topInset,
        handleHeight: live.current.handle,
        dx,
        dy,
      });
    return PanResponder.create({
      onMoveShouldSetPanResponderCapture: (_, gesture) => takes(gesture.moveY, gesture.dx, gesture.dy),
      onMoveShouldSetPanResponder: (_, gesture) => takes(gesture.moveY, gesture.dx, gesture.dy),
      onPanResponderGrant: () => {
        offset.stopAnimation(value => { live.current.start = value; });
      },
      onPanResponderMove: (_, gesture) => {
        offset.setValue(pageSheetDraggedOffset(live.current.start + gesture.dy));
      },
      onPanResponderRelease: (_, gesture) => {
        const moved = pageSheetDraggedOffset(live.current.start + gesture.dy);
        if (settlePageSheet({ offset: moved, velocity: gesture.vy, height: live.current.height }) === 'closed') dismiss(gesture.vy);
        else settle('open', gesture.vy);
      },
      onPanResponderTerminate: () => settle('open'),
      onPanResponderTerminationRequest: () => false,
    });
    // The handlers read everything that changes through `live`.
  }, [offset]);

  // What the sheet covers stays in view behind it, dimmed while the sheet covers it.
  const dim = useMemo(
    () => offset.interpolate({ inputRange: [0, Math.max(1, height)], outputRange: [1, 0], extrapolate: 'clamp' }),
    [offset, height],
  );

  const drawn = (
    <View
      pointerEvents="box-none"
      style={[StyleSheet.absoluteFill, placement === 'docked' ? styles.covering : null]}
      onLayout={event => setHeight(event.nativeEvent.layout.height)}>
      <Animated.View pointerEvents="none" style={[StyleSheet.absoluteFill, styles.scrim, { opacity: dim }]} />
      <Animated.View
        ref={sheet}
        testID={testID}
        onLayout={measure}
        // A full-screen sheet covers the page behind it for assistive technology too; a docked one
        // leaves the head above it usable, so it is not modal.
        accessibilityViewIsModal={placement === 'screen'}
        aria-modal={placement === 'screen' ? true : undefined}
        style={[
          styles.sheet,
          { paddingTop: topInset, transform: [{ translateY: offset }] },
        ]}
        {...responder.panHandlers}>
        <SheetLayer
          topInset={topInset}
          onDockChange={dock => { live.current.handle = dock; }}
          onCoverChange={covered => { live.current.covered = covered; }}>
          {children}
        </SheetLayer>
      </Animated.View>
    </View>
  );

  // A docked sheet is drawn in the layer it docks in, above whatever page opened it. The layer
  // draws what it is on every render, so its content stays as live as it is here.
  const portal = placement === 'docked' && parent !== null;
  useLayoutEffect(() => {
    if (portal && drawn) parent.mount(key, drawn);
  });
  // A layout effect, so when the layer hands out a new handle the old registration is removed
  // before the mount above registers the sheet again in the same commit.
  useLayoutEffect(() => {
    if (!portal) return;
    parent.cover(key, true);
    return () => {
      parent.cover(key, false);
      parent.unmount(key);
    };
  }, [portal, parent, key]);
  return portal ? null : drawn;
}

const styles = StyleSheet.create({
  scrim: auBox('scrim'),
  sheet: {
    ...auBox('sheet'),
    ...StyleSheet.absoluteFill,
    // Open, the sheet fills its space; its rounded top and hairline show while it is dragged away.
    borderBottomWidth: 0,
    borderBottomLeftRadius: 0,
    borderBottomRightRadius: 0,
    overflow: 'hidden',
  },
  // A sheet opened over a sheet covers all of it, head included: one full sheet shows at a time.
  covering: { overflow: 'hidden' },
});
