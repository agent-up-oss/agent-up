---
title: Design System
sidebar_position: 12
---

# Design system

<DocWhat>
`AgentUp.DesignSystem/` is the single source of truth for Agent-Up product UI, documentation, and marketing. Canonical HTML and CSS compile to the bindings Desktop and Mobile consume.
</DocWhat>

The public showcase is available at [/design-system](/design-system). It is linked
from the site navbar and footer. The page opens with the contract intro beside a
live collage of catalog product-control examples in a two-column view that crops
overflow so the hero stays filled. The right-hand view is taller than the
visible area on purpose: extra catalog controls, including a Git history
timeline, pack the columns and clip at the bottom rather than leaving empty
canvas. Those examples are the same
`component.html` definitions as the catalog below, parameterised with
`data-au-props`, so the intro stays in sync when the catalog changes. Assembled Desktop and Mobile screens follow, selected
by a horizontal chip strip. The showcase shows only the New UI, with no tabs between spaces: it selects screens from `src/new-ui/screens.html`, and each chip is one screen, and that screen's desktop and mobile scenes are the two frames in the pair. A screen that exists on only one surface still uses that one chip. Old UI mounts assembled screen HTML: `src/screens.html` layouts that
`data-au-use` catalog component ids. The heading, chip selection, and Desktop
and Mobile pair share one centered max-content block so page zoom recedes them
together. Each scene lays out at native pixels, then scales into one shared
display height so Desktop and Mobile stay matched and the whole window stays
visible. They do not embed persisted PNGs and they
do not restate component markup. Under the selected screen's pair, the page lists
the components that screen is built from: every component its scenes name, the
components those name in turn, and any component whose class the scene draws. A
component two screens share is listed under both; it is still one definition.
Below the screens, Foundations shows the colour tokens and brand voice.

## Ownership and sources

- `src/agent-up.css` owns semantic colors, typography, spacing, shape,
  accessibility defaults, layout primitives, and reusable interface components.
- `src/product.css` owns Agent-Up product surfaces such as chrome, workspaces,
  application tabs, browser, console, Git, diagnostics, metrics, validation,
  sign-in, and Mobile.
- `src/catalog.html` owns the shared HTML structure Desktop, Mobile, docs, and the
  showcase infer from. A component is authored once and parameterised rather than
  copied: `data-au-states` declares a selection group or a flag, `data-au-parts`
  and `data-au-text` declare an optional control and a piece of copy, and
  `data-au-state-examples` / `data-au-props-examples` generate the catalog's
  documented variations from that one piece of markup. A scene sets them with
  `data-au-state` and `data-au-props`. Before this a state was a second component
  with its own copy of the markup, which is how four tab strips differing only in
  which button carried `--selected` cost four copies of the same five buttons.
  `data-au-modifier-classes` names the Desktop class a modifier maps to, so
  naming one no longer needs a component of its own. Surface-specific fragments such as
  `src/catalog-git-log.html` and `src/catalog-file-viewer.html` are concatenated
  at build time so Git history and file inspection can evolve without colliding
  with the working-tree catalog. Avalonia control types and Desktop class aliases
  are declared on each catalog example.
- `src/git-log.css` owns the Git history graph, pinned timestamp column, sticky selected detail, and ref chips.
  Lane colors are the `--au-color-git-lane-*` tokens in `src/agent-up.css`.
- `src/file-viewer.css` owns the readonly inspection window: header, hunk
  navigation, gutter, line kinds, and syntax token colors. Grammars live in
  `src/syntax/highlight.mjs` and compile to Mobile and Desktop.
- `src/docs.css` owns documentation structure (kicker, focus, what-it-is,
  numbered spine, contract, fork, facts, surface rows, steps, callout, next).
  It is not compiled into Desktop or Mobile bindings.
- `src/marketing.css` owns campaign and product-frame compositions.
- `src/screenshots/shell.css` owns the showcase embed: a centered heading,
  selection, and pair that lays each scene out at native pixels then scales
  both frames to one display height. It must not
  stretch to the viewport or scale with container-query units, because those
  leave the frame behind when the page zooms. Screen chrome layout lives in
  `src/product.css` as `.au-screen*` so Desktop can apply the same classes.
- `src/icons.html` owns every product icon, as stroked path geometry on a 24x24
  grid. `scripts/lib/icons.mjs` inlines it wherever the catalog or a screen writes
  `data-au-icon`, and emits the same geometry as `dist/web/icons.json`,
  `dist/native/icons.js` for react-native-svg, and
  `dist/dotnet/AgentUpIcons.g.cs` for Avalonia `StreamGeometry`. Desktop draws
  Unicode glyphs and Mobile hosts the same drawings as public SVGs today; those two surfaces adopting the
  emitted geometry is what makes a documented screen match a real one at the icon
  level.
- Git and Files are black, not grey. `.au-git-change-list` (the change tree and the file tree) is `--au-color-canvas` with one `--au-color-border-subtle` hairline and an `xl` radius on Desktop and both Mobile shells. On Mobile, a field, card or secondary button in Git and Files adds `.au-quiet` over its own class: canvas fill, the same faint hairline, `state-hover` on hover. That covers the branch field, the new-branch and reload buttons, Fetch, Pull and History, the hosting row, the proposal queue and the commit message. Push and Commit keep the accent fill, and the changed-file count sits on a faint white layer rather than a raised chip. Desktop's Git toolbar and commit box keep their own controls for now.
- Tasks, Settings, a member's Settings, the Mobile file page and sign-in are black too. In the New UI, `.aun-card`, `.aun-task-row`, `.aun-settings__list` and `.aun-row` are canvas with one faint hairline and an `xl` radius, setting rows have no divider between them, `.aun-btn` and `.aun-input` carry no grey fill, `.aun-btn--danger` is an outline rather than a red fill, and `.aun-avatar` is a filled circle whose initials are centred with a length `line-height` (the New UI native compiler keeps length line heights and `text-align`, and drops unitless ones). On classic Mobile, `.au-sign-in`, `.au-file-editor`, its footer and `.au-file-viewer-header` are canvas, and the sign-in field, saved servers, Add server and Revert take `.au-quiet`.
- Mobile Git puts the commit box under the toolbar and the change list in `git-change-sheet`: the catalog sheet resting on the bottom edge at a quarter of the page, dragged up to the whole page and back. It has no half detent, no scrim, and no close, and its rows sit on the sheet with no pane of their own. Wider than a phone there is no sheet: the change list is the `git-change-list` pane under the commit box, with its own scrollbar. The Agent · Git scene uses the `mobile-agent-page` layout, whose body has no padding, so the sheet reaches the screen edges. Inside a team member's sheet the change sheet rests above the member's app bar and, drawn up, covers the whole member sheet, its head and app bar included; while it is open the member sheet takes no drag.
- The New UI is black, not grey. The rail, the Team graph's root and lanes, and its connectors sit on `--au-color-canvas`. A card reads as a container through one `--au-color-border-subtle` hairline and an `xl` radius, never a raised grey fill, and holds no divider lines: spacing separates the state, the agent, and its messages. Connectors and the idle ring are `--au-color-border-strong` hairlines. The phone tab bar has no selected pill; the selected tab is the bright one. A team member's own tabs are the `mobile-tabs-*` app bar on its bottom edge, drawn like the phone bar. The member, application, and file heads carry both a sheet grabber (`data-au-when="sheeted"`) and a back chevron (`data-au-when="stacked"`): a phone opens each as a sheet, wider than a phone each is a page. The showcase draws the phone. `sheet-dock` is a mark with no height under each of those heads; it marks how far the head, and so the sheet's drag handle, reaches. A page sheet opened inside a sheet, and the Git change list drawn up, cover that whole sheet, head included, so one full sheet shows at a time. Mobile reads a file's changes through the `diff-view` catalog (`src/diff-view.css`): code in place on the canvas, `--au-color-diff-*` washes for lines, gutters, and changed words, and fold rows instead of hunk headers. Desktop still draws `file-viewer`.
- The Old UI and the New UI have separate component sets and separate renderers. `src/catalog.html` (with `src/catalog-*.html`) is the Old UI's components and `scripts/lib/{css,avalonia,native}.mjs` render them into `AgentUpStyles.axaml` and `dist/native/index.js`. `src/new-ui/catalog.html` is the New UI's own components, including its copies of the product parts it draws as they are (the title bar, a workspace row, the Git pane, the chat), and `scripts/lib/new-ui/{css,avalonia,native}.mjs` render them into `AgentUpNewUiStyles.axaml` and `dist/native/new-ui.js`. The New UI build never reads the Old UI catalog, so changing either UI's components or renderer cannot change the other UI. Desktop loads the New UI styles inside the command-center view only.
- `src/new-ui/catalog.html` and `src/new-ui/screens.html` own the New UI space. The catalog is the components, and each scene fills regions with `data-au-use` of those component ids, assembled by the same `assembleScreens` path as `src/screens.html`. Workspace names, the fleet, and the task queue are filled from `AgentUp.FakeServer/definition.json`, the document the Demo server serves, so the showcase does not keep a second copy of that sample. The Team scene is that fleet graph and nothing under it. An error stands in Error, an approval stands in Wait for approval, an active agent stands in Working, and anyone else stands idle. A lane with nobody in it is omitted. The phone Team page is `mobile-team-list` instead: one `team-member-card` per member, drawn like a `task-repo-card`, with initials, name, kind, a status pill, and a pill linking the held task (`open-member-task`). An open member's `mobile-agent-head` repeats the same card as `member-identity` (slot `memberHead`), and the Apps page (`app-list`) is a Workspace card plus one card per application. Sidebar rows show that branch, or no branch line when none is assigned, and the row LED is the agent state. A host message sits in its own field under the host, at most three, each cut at 100 characters. Agent · Application keeps the validation rail on the right when that application has recorded checks, and omits the rail when it has none. The rail starts collapsed; its toggle expands it while an application is open. Each recorded flow is the catalog card: the name, the wrapping description, Play, and that flow's stages and checks. The open application tab is the one carrying the accent. Instance Settings is Interface and Capabilities. Each team member's Settings tab is type, autonomous loop, which agent they run (OpenCode and the in-process PM agent keep endpoint and model fields), and that member's own host URL and personal access token. Locked agent properties stay off the page. The chat page keeps the transcript. The address bar is the catalog address field: back, forward, reload, and the live URL, and it stays while the browser surface is showing. Console, Diagnostics, Metrics, and Database select the existing panes when that application has them, and a validation row runs that recorded check. The title bar mark is the product logo. The phone application page has no tab bar: back is the chevron, and a 50px dock under the app plays from nothing selected, through the dropup, into the second flow, through each of that flow's checks, and then opens the overview. That playback demonstrates the catalog states. The command center reports a run through those states rather than playing the showcase timer. The build emits a slot manifest and a generated Avalonia and React Native scene from that assembly. The command center mounts that scene and binds standing, the task queue, settings, and the open workspace into its slots. A `data-au-screen` row pairs one desktop scene and one mobile scene under a single showcase chip. The `sidebar` component is the Desktop rail: Team, Tasks, and Settings, with workspace rows under Team. The phone bar is those same three tabs. Page titles use the catalog page title. Settings and Tasks share the same small section label for Interface, Capabilities, Type, Agent, Forge, and the task groups. Each task row has at most one assignee, shown as a round initials circle. The phone Tasks page is `task-repo-card` rows with issue and review counts; `mobile-repo` is one repository with `mobile-repo-tabs` as its bottom bar. `data-au-open` gives a repeated row a fixed action of its own, so a task row opens the task while the buttons inside it keep the row's `item.action`. `data-au-hue` names the text an element's fill is picked from: both renderers hash it (`hash * 31 + code unit`, modulo 8) into `aun-hue-0` to `aun-hue-7`, the `--au-color-avatar-*` fills, so one person keeps one colour on Desktop, Mobile and in the showcase. Initials are the first letter of each of two words, or the first letter of one word. Only people wear avatars; a repository has none. The Tasks page carries no prose under its cards, and its empty state is `No repositories`. The `rail-session` component, the connected Server and Logout, closes the desktop rail and sits above the phone tab bar on Team, Tasks, and Settings, for the Demo and a real Server alike; Settings has no Login section. The desktop layout includes that rail plus the `chrome` title bar on every desktop scene. While the command center scene is the page, Desktop hides the host window chrome so that title bar is the only one, and its minimize, restore, and close actions drive the window. Sign-in keeps the host bar, because the scene is not on screen until a Server is chosen. Scene documents stay one file per surface under `dist/web/new-ui/`. This catalog stays out of the Old UI stylesheet, so it does not move the classic Avalonia or React Native bindings.
- `src/screens.html` owns the Old UI's assembled screens, which the docs pages and `au-debug` still use but the showcase no longer shows: Desktop's classic shell and Mobile's connect page. Mobile's other classic scenes were removed with its classic shell. It holds named layouts plus scenes that
  fill regions with `data-au-use` of catalog component ids, including the
  `screen*` layout shells. `scripts/lib/screens.mjs` inserts leaf catalog HTML
  and applies empty layout shells as wrappers. Persist writes the result into
  `media/`. The `screen*` shells and the Demo fixtures stay out of the classic
  bindings (`webOnly` in `scripts/lib/css.mjs`). The New UI scene opts the
  screen shells back in and lays them out with the generated page, because a
  Border carries no flex model.
- Scene documents link `../screenshots.css` rather than inlining it. Twenty-two
  copies of the same stylesheet made the committed output almost entirely one
  repeated file; Chromium resolves the sibling over `file://` exactly as it
  resolves the document.
- `brand/voice.json` owns product naming, positioning, capability lifecycle
  language, and editorial principles.
- `scripts/build.mjs` deterministically copies web assets and compiles the CSS
  custom properties **and class rules** into React Native objects and Avalonia
  resources plus styles under `dist/`.

Files under `AgentUp.DesignSystem/dist/` are generated definition artifacts. Do
not edit them directly. Change the canonical CSS or HTML catalog, run
`./au-debug build design-system`, and review every consumer.

## Consumer boundaries

The documentation site imports the CSS package directly. Mobile imports
`agentUpTheme`, `auBox`, and `auText` from `@agent-up/design-system/native`
and applies those compiled component styles to chrome, rows, cards, buttons,
and fields. Mobile must not invent a second look from color tokens. Desktop
includes the generated `AgentUpTheme.axaml` resource dictionary **and**
`AgentUpStyles.axaml` style sheet. Desktop applies catalog classes such as
`wsEntry`, `au-sign-in`, and `au-button` instead of restating fill, radius, and
border as local XAML. It keeps only ControlTemplates or optical adjustments
that CSS cannot express.

These are hard dependencies rather than examples copied into each project. A
change to the canonical CSS or catalog is incomplete until all generated
bindings are current and the Desktop, Mobile, docs, design showcase, and
marketing-template checks pass.

## Visual rules

Desktop is the reference rendering:

- Near-black (`#0a0b0c`) is the canvas. Desktop rails and the Mobile drawer stay
  on that canvas. Surfaces step up through `surface` / `surface-raised` /
  `surface-overlay` so cards, fields, and overlays read as containers rather
  than vanishing into the page.
- A tappable card, such as an agent picker row, is `.au-choice`. It is a
  catalog Button that already paints as a card, including hover and disabled
  opacity. Do not wrap `.au-card` in a platform Button.
- Agent replies are `.au-card`. Tools and other in-run steps are `.au-chat-work`
  on the quieter surface. The human prompt is `.au-chat-user`: a right-aligned
  selected surface sized to the text. Finished work between questions collapses
  to `.au-chat-run`; the trailing agent reply stays visible. Nested thoughts stay
  `.au-chat-thought`. Do not put thoughts or tool rows in a result card.
- Borders are **alpha hairlines**, not fixed grays. An opaque border reads about
  2.4x stronger on the canvas than on a raised surface; alpha composites, so one
  token keeps an even weight across the whole ramp. A product drawn mostly in
  borders reads as a wireframe grid of rectangles.
- **Interaction is neutral.** Hover and pressed use `state-hover` and
  `state-active` — white at 6% and 10%. Painting the brand colour into every
  interaction state is the Material signature and is forbidden; a test enforces
  it. An element that already rests on the accent may brighten it on hover.
- **Selection is meaning.** A selected row takes the accent tint plus a 2px
  accent rule on its leading edge. Saturated accent fills behind text are
  retired: muted text on the old fill measured 1.83:1.
- **Emphasis follows the information hierarchy.** The primary selection on a
  screen carries the accent — choosing an application is a 2px accent underline.
  Secondary selections, and many-of-many filter sets, stay neutral.
- The Git change list is `.au-git-change-list` with `.au-git-row` rows.
  Filenames are `.au-git-change-name` (directories use `--directory`). Status
  glyphs are `.au-git-status` with `--added`, `--untracked`, `--deleted`,
  `--modified`, `--renamed`, `--conflicted`, and `--directory`. Directory depth
  uses `.au-git-tree-guide` hairlines and `.au-git-tree-toggle` chevrons
  (`--expanded` / `--collapsed`). Checkbox selection stays on the checkbox; the
  open file uses `--selected`. Do not color the filename with the change kind.
  Review counts use `.au-git-insertions` and `.au-git-deletions`. Counts on a primary Commit button use `--on-primary` so they take on-accent instead of accent-on-accent.
- Workspace files reuse the Git change list: `.au-git-change-list`, `.au-git-row`,
  guides, toggles, and status glyphs. Only `.au-files-count` (a folder's changed-file
  count), `.au-files-size`, `.au-files-toolbar`, and the `.au-file-editor` page are new.
  The page reuses the viewer header and is a page in the pane, not an overlay; the
  editor is `.au-file-editor-input` beside a `.au-file-editor-gutter`.
- Git history is `.au-git-log` with `.au-git-log-row` entries, a pinned
  `.au-git-log-time` column, `.au-git-log-graph` lanes in
  `.au-git-log-graph-scroll`, and a sticky `.au-git-log-detail` header for the
  selected commit. Ref chips stay in that header. Lanes use `--au-color-git-lane-*`.
  Do not render ASCII `| * |` glyphs.
- Validation is `.au-validation-sidebar`, a right rail on the selected
  Desktop application, not a full-screen pane. Mobile uses `.au-validation-dock`,
  a 50px strip under the HTTP application webview. `.au-validation-flow` cards nest
  `.au-validation-stage` greater steps and `.au-validation-check` micro-checks.
  Glyphs use `.au-validation-glyph` with `--passed`, `--running`, and
  `--failed`; pending stays muted. Play is `.au-validation-play`, a
  selected-strong pill. Collapse uses `.au-workspace-add`. Do not paint a
  stage as a fat status card. The default rail is
  `.au-validation-sidebar--collapsed`.
- File inspection is `.au-file-viewer`: a readonly overlay with
  `.au-file-viewer-header` (path + status), `.au-file-viewer-nav` hunk jumps,
  `.au-file-viewer-line` rows, and `.au-syntax-*` tokens. Added lines use the
  selected-soft fill; deleted lines use the danger surface; the current line uses
  the selected tint plus a 2px accent rule. Code is preformatted so leading
  spaces and tabs stay visible. Do not dump a file into one text
  node, and do not paint syntax with accent green.
- A Mobile bottom sheet is `.au-sheet`: canvas black with a 28px top radius
  and one strong white hairline along its edge, never a tinted grey. That
  hairline is the only line in a sheet. The header is one unit: a round
  `.au-sheet-close`, the `.au-sheet-title` sentence and its `.au-sheet-status`
  (danger only when failed). Content sits on the sheet with no borders of its
  own: `.au-sheet-facts` label and value lines, and `.au-sheet-section`s whose
  quiet heading and action sit above one soft borderless `.au-sheet-block` for
  output or a diff. The assembled `mobile-agent-sheet` scene shows it over the
  agent chat.
- Radius scales with the object: `xs`/`sm` for controls, `md` for rows, buttons
  and inputs, `lg` for panels and cards, `xl` for panes and dialogs. An 8px
  corner reads rounded on a chip and square on a 900px pane.
- Working regions are `.au-pane` — inset on the canvas with a container radius
  and one elevation step — not full-bleed panels butted together at 1px lines.
  Dialogs and menus use `.au-overlay-panel` above a scrim. The sign-in screen is
  a compact pane on the canvas (`.au-sign-in`), not an overlay. Saved-server URLs
  ellipsize (`.au-choice-label`) with the full URL in the tooltip, and the saved
  list (`.au-sign-in-list`) scrolls. Rows do not display credential state;
  selecting a saved server applies a stored sign-in.
- Product chrome uses the **UI type tier** (`--au-font-size-ui-*`, 11-22px) and
  the **UI weight roles** (`--au-weight-ui` 500, `--au-weight-ui-strong` 600).
  The content tier and 700+ weights belong to docs and marketing; uniform 700 on
  11-13px labels is what reads as a template. Product screens use
  `.au-page-title` and `.au-field-label`, not marketing display type.
- Any surface made of digits — logs, tables, ports, timestamps, metrics — sets
  `font-variant-numeric: tabular-nums` so columns align.
- Off-white and muted gray-green establish text hierarchy. Every text role must
  clear WCAG AA on every fill the catalog puts it on; a test enforces it.
- Blue focus remains distinct from green success.
- Red identifies errors, failures, and destructive actions.
- Ambient neon glow, decorative green grids, green borders around every surface,
  and accent-tinted hover states are retired.
- Product UI and design-system product screenshots are preferred to speculative
  illustrations. Persist those shots with `au-debug screenshots persist`; do not
  reconstruct Desktop or Mobile chrome in docs HTML. The marketing homepage
  is a left lockup plus `.au-feature-card` tiles on the right. The lockup
  title stays on one line and sits beside a 3x3 grid that fits a 1440x900
  viewport at 100% zoom, vertically centered with that grid. Feature tiles
  center the relevant catalog component, with
  preview sample data, in a fixed inset viewport instead of stretching a
  screenshot crop, and use one short `.au-muted` line instead of a subtitle. A click opens Desktop
  and Mobile shots together in `.au-feature-modal`, portaled to
  `document.body` so it stays a viewport overlay. The connect pane is the
  Multi-server tile. File viewer and other tooling overlays stay out of that
  grid.

Mobile uses the same sign-in pane, workspace row, and type scale as Desktop.
Primary actions stay 44px; chrome stays compact. Documentation prioritizes
reading. Marketing gets one focal point, one outcome, and a visible
`Available`, `Preview`, `Experimental`, or `Planned` label when it describes a
capability.

## Commands

```bash
npm --prefix AgentUp.DesignSystem run build
npm --prefix AgentUp.DesignSystem run check
npm --prefix AgentUp.DesignSystem test
```

The `check` command fails when a generated web, React Native, or Avalonia binding
does not exactly match the canonical HTML and CSS. Native `font-style` compiles to
React Native `italic` or `normal`; CSS `oblique` maps to `italic` because React
Native does not accept `oblique`. Native `font-family` is omitted: CSS stacks are
not React Native font names, and a linked Expo Font module treats an unknown
family as a production fatal instead of falling back to the system face. A catalog
class whose remaining declarations are all omitted, such as `.au-mono`, still
registers an empty native style so `auText('mono')` does not throw. Multi-value
`border-radius`, `white-space`, and `ch` lengths are also omitted or reduced to a
single pixel radius so Fabric does not abort on a string where it expects a number.
Screenshot HTML is generated in the same build from `src/screens.html`;
refresh `media/` with `au-debug screenshots persist` and prove the shots still
compose catalog component HTML with `au-debug screenshots validate`.
