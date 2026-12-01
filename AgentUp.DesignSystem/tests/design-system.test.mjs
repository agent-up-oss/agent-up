import assert from 'node:assert/strict';
import { readFile, readdir } from 'node:fs/promises';
import { extname, resolve } from 'node:path';
import test from 'node:test';
import { fileURLToPath } from 'node:url';
import { agentUpTheme, auBox, auText } from '../dist/native/index.js';
import catalog from '../dist/web/catalog.json' with { type: 'json' };
import {
  camel,
  layoutOnly, webOnly,
  parseCustomProperties,
  parseRules,
  parseSelector,
  toPx,
  tokenKey,
  varName,
} from '../scripts/lib/css.mjs';
import { emitNative } from '../scripts/lib/native.mjs';
import { expandIcons, parseIcons } from '../scripts/lib/icons.mjs';
import { parseCatalog } from '../scripts/lib/catalog.mjs';
import { applyDemo, loadDemo } from '../scripts/lib/demo.mjs';
import { applyNewUiSceneFiles, newUiFromAssembled, newUiManifest, parseNewUi, wrapNewUiScene } from '../scripts/lib/new-ui.mjs';
import { assembleScreens } from '../scripts/lib/screens.mjs';
import { applyDefaultParts, applyProps, hasContentSlots } from '../scripts/lib/slots.mjs';

const root = new URL('..', import.meta.url);
const repository = fileURLToPath(new URL('../..', import.meta.url));
const visualProperties = new Set([
  'Background', 'Foreground', 'BorderBrush', 'BorderThickness', 'CornerRadius',
  'FontSize', 'FontWeight', 'FontFamily', 'MinHeight',
]);
const layoutCssProperties = new Set([
  'display', 'grid-template-columns', 'grid-template-rows', 'gap', 'row-gap', 'column-gap',
  'align-items', 'align-self', 'align-content', 'justify-content', 'justify-items', 'justify-self', 'place-items',
  'padding', 'padding-block', 'padding-inline', 'padding-top', 'padding-right', 'padding-bottom', 'padding-left',
  'margin', 'margin-block', 'margin-inline', 'width', 'min-width', 'max-width', 'height', 'min-height', 'max-height',
  'overflow', 'overflow-x', 'overflow-y', 'cursor', 'text-align', 'font',
  '-webkit-box-orient', '-webkit-line-clamp', 'flex-direction', 'flex-wrap', 'flex',
  'columns', 'column-fill', 'break-inside',
]);

const primitives = await readFile(new URL('src/agent-up.css', root), 'utf8');
const product = await readProductCss(root);
const marketing = await readFile(new URL('src/marketing.css', root), 'utf8');
const tokens = parseCustomProperties(primitives);
const rules = parseRules(`${primitives}\n${product}\n${marketing}`);
const theme = await readFile(new URL('dist/avalonia/AgentUpTheme.axaml', root), 'utf8');
const avaloniaStyles = await readFile(new URL('dist/avalonia/AgentUpStyles.axaml', root), 'utf8');

test('native and Avalonia bindings round-trip every compileable token from canonical CSS', () => {
  const missingNative = [];
  const missingAvalonia = [];
  for (const [name, value] of Object.entries(tokens)) {
    if (name.startsWith('color-')) {
      const key = camel(name.slice('color-'.length));
      if (agentUpTheme.colors[key] !== value) missingNative.push(`${name} native=${agentUpTheme.colors[key]} css=${value}`);
      if (!theme.includes(`x:Key="${tokenKey(name)}"`)) missingAvalonia.push(name);
      continue;
    }
    const px = toPx(value);
    if (name.startsWith('space-') && px != null && agentUpTheme.spacing[name.slice('space-'.length)] !== px) {
      missingNative.push(name);
    }
    if (name.startsWith('radius-') && px != null && !value.includes('999') && agentUpTheme.radii[camel(name.slice('radius-'.length))] !== px) {
      missingNative.push(name);
    }
    if (name.startsWith('font-size-') && px != null && agentUpTheme.typography[camel(`size-${name.slice('font-size-'.length)}`)] !== px) {
      missingNative.push(name);
    }
    if (name.startsWith('control-height') && px != null && agentUpTheme.controls[camel(name.replace(/^control-/, ''))] !== px) {
      missingNative.push(name);
    }
    if (avaloniaEmits(name, value) && !theme.includes(`x:Key="${tokenKey(name)}"`)) missingAvalonia.push(name);
  }
  assert.deepEqual(missingNative, [], 'compiled native tokens drifted from canonical CSS');
  assert.deepEqual(missingAvalonia, [], 'Avalonia resources omitted compileable CSS tokens');
});

test('compileable class rules become native components and Avalonia selectors', () => {
  const missingNative = [];
  const missingAvalonia = [];
  for (const rule of rules) {
    for (const selector of rule.selectors) {
      const parsed = parseSelector(selector);
      if (!parsed || layoutOnly.has(parsed.baseClass) || webOnly.has(parsed.baseClass)) continue;
      if (parsed.pseudo && parsed.pseudo !== 'disabled') continue;
      const className = parsed.modifierClass ?? parsed.baseClass;
      const visual = rule.declarations.some(([property]) =>
        /^(color|background|background-color|border|border-color|font-size|font-weight|opacity|min-height|padding)$/.test(property));
      if (!visual) continue;
      const baseName = className.replace(/^au-/, '').replaceAll('--', '-');
      const nativeName = camel(parsed.pseudo === 'disabled' ? `${baseName}-disabled` : baseName);
      if (!agentUpTheme.components[nativeName]) missingNative.push(selector);
      if (!avaloniaStyles.includes(`.${className}`)) missingAvalonia.push(selector);
    }
  }
  assert.deepEqual(missingNative, [], 'native bindings dropped compileable class rules');
  assert.deepEqual(missingAvalonia, [], 'Avalonia styles dropped compileable class rules');
});

test('native font-style stays on the React Native italic/normal union', () => {
  assert.equal(auText('chatThoughtBody').fontStyle, 'italic');
  assert.notEqual(auText('chatThoughtBody').fontStyle, 'oblique');
});

test('native component styles omit CSS values that abort a production Expo Font host', () => {
  const css = [
    ':root { --au-font-sans: Inter, sans-serif; --au-font-mono: "JetBrains Mono", monospace; --au-radius-xl: 1rem; --au-color-text-primary: #f5fbf7; }',
    '.au-button { color: var(--au-color-text-primary); font-family: var(--au-font-sans); border-radius: var(--au-radius-xl) var(--au-radius-xl) 0 0; }',
    '.au-label { color: var(--au-color-text-primary); white-space: nowrap; }',
    '.au-display { max-width: 19ch; color: var(--au-color-text-primary); }',
    '.au-mono { font-family: var(--au-font-mono); }',
  ].join('\n');
  const { js } = emitNative(parseCustomProperties(css), parseRules(css));
  assert.match(js, /borderRadius: 16/);
  assert.match(js, /    mono: Object\.freeze\(\{\s*\}\)/);
  assert.doesNotMatch(js, /fontFamily:/);
  assert.doesNotMatch(js, /whiteSpace:/);
  assert.doesNotMatch(js, /19ch/);
  assert.doesNotMatch(js, /var\(--au-/);
});

test('compiled native component styles stay on React Native length and color types', () => {
  const lengthKeys = new Set([
    'borderWidth', 'borderRadius', 'borderTopWidth', 'borderRightWidth', 'borderBottomWidth', 'borderLeftWidth',
    'width', 'height', 'minHeight', 'minWidth', 'maxWidth', 'marginLeft', 'paddingHorizontal', 'paddingVertical',
    'opacity', 'fontSize', 'letterSpacing',
  ]);
  const colorKeys = new Set([
    'color', 'backgroundColor', 'borderColor', 'borderTopColor', 'borderRightColor', 'borderBottomColor', 'borderLeftColor',
  ]);
  for (const [name, style] of Object.entries(agentUpTheme.components)) {
    for (const [key, value] of Object.entries(style)) {
      if (lengthKeys.has(key)) {
        const ok = typeof value === 'number' || (typeof value === 'string' && /^\d+(\.\d+)?%$/.test(value));
        assert.ok(ok, `${name}.${key}=${JSON.stringify(value)} is not a React Native length`);
      } else if (colorKeys.has(key)) {
        assert.equal(typeof value, 'string', `${name}.${key} is not a color string`);
        assert.doesNotMatch(String(value), /var\(--au-/, `${name}.${key} leaked a CSS variable`);
      } else if (key === 'fontFamily') {
        assert.doesNotMatch(String(value), /[,"]/, `${name}.fontFamily is a CSS stack`);
      } else if (key === 'whiteSpace') {
        assert.fail(`${name}.whiteSpace reached the React Native bundle`);
      }
    }
  }
  assert.equal(auBox('fileViewerHeader').borderRadius, agentUpTheme.radii.xl);
  assert.equal(auText('button').fontFamily, undefined);
  assert.equal(auText('choiceLabel').whiteSpace, undefined);
  assert.deepEqual(auText('mono'), {});
});

test('Mobile and Chat auBox/auText names exist in the native catalog', async () => {
  const named = /au(?:Box|Text)\(\s*['"]([A-Za-z][A-Za-z0-9]*)['"]/g;
  const missing = [];
  for (const dir of [
    resolve(repository, 'AgentUp.Mobile/src'),
    resolve(repository, 'AgentUp.Chat/src'),
  ]) {
    for (const file of await filesUnder(dir, new Set(['.ts', '.tsx']))) {
      const source = await readFile(file, 'utf8');
      for (const match of source.matchAll(named)) {
        if (!agentUpTheme.components[match[1]]) missing.push(`${file}: ${match[1]}`);
      }
    }
  }
  assert.deepEqual(missing, [], 'a client names a native component the compiler dropped');
});

test('catalog metadata is a complete, unique schema and Desktop aliases compile', () => {
  const surfaceIds = new Set();
  const componentIds = new Set();
  const missingAliases = [];
  assert.ok(catalog.surfaces.length > 0, 'catalog has no surfaces');
  for (const surface of catalog.surfaces) {
    assert.ok(surface.id && surface.title && surface.intro, `surface is missing schema: ${surface.id}`);
    assert.ok(!surfaceIds.has(surface.id), `duplicate surface id ${surface.id}`);
    surfaceIds.add(surface.id);
    assert.ok(surface.components.length > 0, `surface ${surface.id} has no examples`);
    for (const component of surface.components) {
      assert.ok(component.id && component.rootClass && component.html, `component is missing schema: ${surface.id}/${component.id}`);
      assert.ok(!componentIds.has(component.id), `duplicate component id ${component.id}`);
      componentIds.add(component.id);
      if (component.desktopClass && !avaloniaStyles.includes(`.${component.desktopClass}`)) {
        missingAliases.push(`${component.rootClass} → ${component.desktopClass}`);
      }
    }
  }
  assert.deepEqual(missingAliases, [], 'catalog Desktop aliases did not compile into Avalonia styles');
});

test('auBox and auText are total functions over the component catalog', () => {
  assert.throws(() => auBox('notACatalogComponent'));
  assert.throws(() => auText('notACatalogComponent'));
  const selected = auBox('workspace', 'workspaceSelected');
  assert.equal(selected.backgroundColor, agentUpTheme.components.workspaceSelected.backgroundColor);
  const name = auText('workspaceName', 'muted');
  assert.equal(name.color, agentUpTheme.components.muted.color);
});

test('compiler preserves CSS typography and disabled mappings rather than dropping them', () => {
  const letterSpaced = new Set();
  const transformed = new Set();
  const disabled = new Set();
  for (const rule of rules) {
    for (const selector of rule.selectors) {
      const parsed = parseSelector(selector);
      if (!parsed) continue;
      const className = parsed.modifierClass ?? parsed.baseClass;
      if (rule.declarations.some(([property]) => property === 'letter-spacing')) letterSpaced.add(className);
      if (rule.declarations.some(([property]) => property === 'text-transform')) transformed.add(className);
      if (parsed.pseudo === 'disabled') disabled.add(className);
    }
  }
  for (const className of letterSpaced) {
    const block = avaloniaStyles.match(new RegExp(`<Style Selector="TextBlock\\.${className}">([\\s\\S]*?)</Style>`));
    if (!block) continue;
    assert.match(block[1], /Property="LetterSpacing"/, `${className} dropped letter-spacing`);
  }
  for (const className of transformed) {
    const nativeName = camel(className.replace(/^au-/, '').replaceAll('--', '-'));
    assert.ok(auText(nativeName).textTransform, `${className} dropped text-transform`);
  }
  for (const className of disabled) {
    const nativeName = camel(`${className.replace(/^au-/, '').replaceAll('--', '-')}-disabled`);
    assert.ok(agentUpTheme.components[nativeName], `${className}:disabled did not compile`);
  }
});

test('semantic roles survive compilation: action is not danger, selection is not an accent outline, surfaces sit on the canvas', () => {
  assert.equal(agentUpTheme.components.button.backgroundColor, agentUpTheme.colors.accent);
  assert.notEqual(agentUpTheme.components.button.backgroundColor, agentUpTheme.colors.statusDanger);
  assert.notEqual(agentUpTheme.components.cardSelected.borderColor, agentUpTheme.colors.accent);
  assert.notEqual(agentUpTheme.components.workspace.borderColor, agentUpTheme.colors.accent);
  assert.notEqual(agentUpTheme.colors.surface, agentUpTheme.colors.canvas);
  assert.notEqual(agentUpTheme.colors.surfaceRaised, agentUpTheme.colors.canvas);
  const buttonBackground = varName(
    rules.flatMap(rule => rule.selectors.includes('.au-button') ? rule.declarations : [])
      .find(([property]) => property === 'background')?.[1] ?? '',
  );
  assert.equal(buttonBackground, 'color-accent');
});

test('Desktop Window.Styles does not restate visual setters already emitted by AgentUpStyles', async () => {
  const axaml = await readFile(resolve(repository, 'AgentUp.Desktop/Features/Workspaces/Views/MainWindow.axaml'), 'utf8');
  const local = parseStyleBlocks(axaml.slice(axaml.indexOf('<Window.Styles>'), axaml.indexOf('</Window.Styles>')));
  const generated = new Map(parseStyleBlocks(avaloniaStyles).map(block => [block.selector, new Set(block.properties)]));
  const restated = [];
  for (const block of local) {
    const emitted = generated.get(block.selector);
    if (!emitted) continue;
    for (const property of block.properties) {
      if (visualProperties.has(property) && emitted.has(property)) {
        restated.push(`${block.selector} ${property}`);
      }
    }
  }
  assert.deepEqual(restated, [], 'MainWindow restates generated visual setters');
});

test('agent transcript uses catalog user bubbles, work logs, and thought hairlines', async () => {
  assert.match(avaloniaStyles, /Selector="Button\.au-chat-thought"/);
  assert.match(avaloniaStyles, /Selector="Button\.au-chat-thought"[\s\S]*?Property="Margin" Value="20,0,0,0"/);
  assert.doesNotMatch(avaloniaStyles, /Value="\{DynamicResource [^"]+\},/);
  assert.match(avaloniaStyles, /Selector="TextBlock\.au-chat-thought-body"/);
  assert.match(avaloniaStyles, /Button\.au-chat-thought:pointerover/);
  assert.match(avaloniaStyles, /Selector="Border\.au-chat-user"/);
  assert.match(avaloniaStyles, /Selector="Border\.au-chat-work"/);
  assert.match(avaloniaStyles, /Selector="Button\.au-chat-run"/);
  assert.match(avaloniaStyles, /Selector="Border\.au-chat-transcript"/);
  assert.equal(auText('chatThoughtBody').fontStyle, 'italic');
  assert.equal(agentUpTheme.components.chatUser.backgroundColor, agentUpTheme.colors.surfaceSelected);
  assert.equal(agentUpTheme.components.chatUser.maxWidth, '80%');
  assert.equal(agentUpTheme.components.chatWork.backgroundColor, agentUpTheme.colors.surface);
  assert.equal(agentUpTheme.components.chatThought.marginLeft, agentUpTheme.spacing[5]);
  const axaml = await readFile(resolve(repository, 'AgentUp.Desktop/Features/Workspaces/Views/MainWindow.axaml'), 'utf8');
  assert.match(axaml, /Classes="au-chat-thought"/);
  assert.match(axaml, /Classes="au-chat-user"/);
  assert.match(axaml, /Classes="au-chat-run"/);
  assert.match(axaml, /Classes="au-chat-work"/);
  const mobile = await readFile(resolve(repository, 'AgentUp.Chat/src/components/AgentChatScreen.tsx'), 'utf8');
  assert.match(mobile, /auBox\('chatThought'\)/);
  assert.match(mobile, /auText\('chatThoughtBody'\)/);
  assert.match(mobile, /auBox\('chatUser'\)/);
  assert.match(mobile, /auBox\('chatRun'\)/);
  assert.match(mobile, /auBox\('chatWork'\)/);
});

test('a transcript render can keep only the follow-up turn', () => {
  const transcript = catalog.surfaces
    .flatMap(surface => surface.components)
    .find(component => component.id === 'chat-transcript');
  const html = applyProps(transcript, 'parts=follow-up reply');
  assert.match(html, /Add a promo banner to the storefront/);
  assert.match(html, /PromoBanner2\.tsx/);
  assert.doesNotMatch(html, /What is running in this workspace/);
  assert.doesNotMatch(html, /storefront\/PromoBanner\.tsx/);
});

test('a git history timeline can inject the selected commit and timestamps', () => {
  const components = catalog.surfaces.flatMap(surface => surface.components);
  const detail = components.find(component => component.id === 'git-log-detail');
  const row = components.find(component => component.id === 'git-log-row');
  const detailHtml = applyProps(detail, 'subject=feat(storefront): add the weekly promo banner; author=Demo');
  const rowHtml = applyProps(row, 'time-0=02.10.26 14:33; time-6=22.09.26 07:30');
  assert.match(detailHtml, /feat\(storefront\): add the weekly promo banner/);
  assert.match(detailHtml, />Demo</);
  assert.doesNotMatch(detailHtml, /Daniel Mass/);
  assert.match(rowHtml, /02\.10\.26 14:33/);
  assert.match(rowHtml, /22\.09\.26 07:30/);
  assert.doesNotMatch(rowHtml, /16\.09\.26 05:16/);
});

test('Git change list uses catalog status glyphs instead of restyled rows', async () => {
  assert.equal(agentUpTheme.components.gitStatusAdded.color, agentUpTheme.colors.accentSoft);
  assert.equal(agentUpTheme.components.gitStatusUntracked.color, agentUpTheme.colors.statusHealthy);
  assert.equal(agentUpTheme.components.gitStatusDeleted.color, agentUpTheme.colors.statusDanger);
  assert.equal(agentUpTheme.components.gitStatusModified.color, agentUpTheme.colors.statusInfo);
  assert.equal(agentUpTheme.components.gitStatusRenamed.color, agentUpTheme.colors.textInfo);
  assert.equal(agentUpTheme.components.gitStatusConflicted.color, agentUpTheme.colors.statusWarning);
  assert.equal(agentUpTheme.components.gitStatusDirectory.color, agentUpTheme.colors.textMuted);
  assert.equal(agentUpTheme.components.gitChangeName.color, agentUpTheme.colors.textPrimary);
  assert.equal(agentUpTheme.components.gitChangeNameDirectory.color, agentUpTheme.colors.textMuted);
  assert.equal(agentUpTheme.components.gitRowSelected.backgroundColor, agentUpTheme.colors.surfaceSelected);
  assert.equal(agentUpTheme.components.gitRowSelected.borderLeftColor, agentUpTheme.colors.accentLine);
  assert.equal(agentUpTheme.components.gitTreeGuide.borderLeftColor, agentUpTheme.colors.borderSubtle);
  assert.equal(agentUpTheme.components.gitTreeGuide.width, agentUpTheme.spacing[5]);
  assert.equal(agentUpTheme.components.gitTreeToggleExpanded.color, agentUpTheme.colors.textMuted);
  assert.equal(agentUpTheme.components.gitTreeToggleCollapsed.color, agentUpTheme.colors.textMuted);
  assert.match(avaloniaStyles, /Selector="Border\.gitNodeRow"/);
  assert.match(avaloniaStyles, /Selector="Border\.gitNodeRowSelected"/);
  assert.match(avaloniaStyles, /Selector="Border\.gitTreeGuide"/);
  assert.match(avaloniaStyles, /Selector="Button\.gitTreeToggle"/);
  const axaml = await readFile(resolve(repository, 'AgentUp.Desktop/Features/Workspaces/Views/MainWindow.axaml'), 'utf8');
  assert.match(axaml, /Classes="gitNodeRow"/);
  assert.match(axaml, /Classes="gitChangeName"/);
  assert.match(axaml, /Classes="au-git-status"/);
  assert.match(axaml, /Classes="au-git-tree-guide"/);
  assert.match(axaml, /Classes="au-git-tree-toggle/);
  const mobile = await readFile(resolve(repository, 'AgentUp.Mobile/src/features/git/components/GitChangeRow.tsx'), 'utf8');
  assert.match(mobile, /auBox\('gitRow'\)/);
  assert.match(mobile, /auBox\('gitTreeGuide'\)/);
  assert.match(mobile, /auText\(nameClass/);
  assert.match(mobile, /auText\(statusClass/);
  const list = catalog.surfaces.find(item => item.id === 'git')?.components.find(item => item.id === 'git-change-list');
  assert.ok(list?.html.includes('au-git-tree-guide'));
  assert.ok(list?.html.includes('ProductGrid.tsx'));
  const collapsed = catalog.surfaces.find(item => item.id === 'git')?.components.find(item => item.id === 'git-tree-toggle-collapsed');
  assert.ok(collapsed?.html.includes('au-git-tree-toggle--collapsed'));
});

test('marketing feature cards open Desktop and Mobile screenshots', () => {
  const surface = catalog.surfaces.find(item => item.id === 'marketing');
  const card = surface?.components.find(item => item.id === 'feature-card');
  assert.ok(card?.html.includes('au-feature-card'));
  assert.ok(card?.html.includes('au-feature-card__preview'));
  assert.ok(card?.html.includes('au-muted'));
  assert.match(marketing, /\.au-feature-card \{[^}]*surface-raised/);
  assert.match(marketing, /\.au-feature-modal \{[^}]*position:\s*fixed/);
  assert.match(marketing, /\.au-marketing-hero--workspace/);
  assert.match(marketing, /\.au-hero-pair \{/);
  assert.match(marketing, /\.au-marketing-hero__lockup \{[^}]*white-space:\s*nowrap/);
  assert.match(marketing, /\.au-marketing-hero--workspace \.au-title \{\s*white-space:\s*nowrap/);
  assert.match(marketing, /\.au-feature-card__preview \{[^}]*place-items:\s*center/);
  assert.match(marketing, /\.au-marketing-hero--workspace \{[^}]*min-height:\s*calc\(100svh/);
  assert.match(marketing, /\.au-feature-card--history \.au-feature-card__preview \{[^}]*padding:\s*var\(--au-space-6\)/);
});

test('validation sidebar nests micro-checks under greater steps', () => {
  const surface = catalog.surfaces.find(item => item.id === 'validation');
  const sidebar = surface?.components.find(item => item.id === 'validation-sidebar');
  const collapsed = surface?.components.find(item => item.id === 'validation-sidebar-collapsed');
  assert.ok(sidebar?.html.includes('au-validation-flow'));
  assert.ok(sidebar?.html.includes('au-validation-stage'));
  assert.ok(sidebar?.html.includes('au-validation-check'));
  assert.ok(sidebar?.html.includes('au-validation-play'));
  assert.ok(sidebar?.html.includes('au-workspace-add'));
  assert.ok(sidebar?.html.includes('au-validation-copy'));
  assert.ok(sidebar?.html.includes('au-validation-glyph--running'));
  assert.ok(sidebar?.html.includes('au-validation-glyph--failed'));
  assert.doesNotMatch(sidebar?.html ?? '', /au-validation-stage--passed/);
  assert.ok(collapsed?.html.includes('au-validation-sidebar--collapsed'));
  assert.ok(collapsed?.html.includes('au-workspace-add'));
  assert.match(product, /\.au-validation-play \{[^}]*surface-selected-strong/);
});

test('tappable cards are catalog buttons instead of local picker chrome', async () => {
  assert.match(avaloniaStyles, /Selector="Button\.au-choice"/);
  assert.match(avaloniaStyles, /Button\.au-choice:pointerover/);
  assert.match(avaloniaStyles, /Button\.au-choice:disabled/);
  assert.equal(agentUpTheme.components.choice.backgroundColor, agentUpTheme.colors.surfaceRaised);
  assert.ok(agentUpTheme.components.choiceDisabled);
  const axaml = await readFile(resolve(repository, 'AgentUp.Desktop/Features/Workspaces/Views/MainWindow.axaml'), 'utf8');
  assert.match(axaml, /Classes="au-choice"/);
  assert.doesNotMatch(axaml, /agentPickerButton/);
  const mobile = await readFile(resolve(repository, 'AgentUp.Chat/src/components/AgentChatScreen.tsx'), 'utf8');
  assert.match(mobile, /auBox\('choice'\)/);
});

test('sign-in is a canvas-black pane with quiet fields rather than a grey overlay', async () => {
  const signIn = agentUpTheme.components.signIn;
  assert.equal(signIn.backgroundColor, agentUpTheme.colors.canvas);
  assert.notEqual(signIn.backgroundColor, agentUpTheme.colors.surfaceOverlay);
  assert.equal(agentUpTheme.components.choiceSelected.backgroundColor, agentUpTheme.colors.surfaceSelectedSoft);
  assert.equal(agentUpTheme.components.choiceSelected.borderLeftColor, agentUpTheme.colors.accentLine);
  assert.match(avaloniaStyles, /Selector="Border\.au-sign-in"/);
  assert.match(avaloniaStyles, /Selector="Button\.au-choice--selected"/);
  assert.match(avaloniaStyles, /Selector="Button\.au-choice--compact"/);
  assert.match(avaloniaStyles, /Selector="TextBlock\.au-choice-label"/);
  const axaml = await readFile(resolve(repository, 'AgentUp.Desktop/Features/Workspaces/Views/MainWindow.axaml'), 'utf8');
  assert.match(axaml, /x:Name="SavedServerList"/);
  assert.match(axaml, /ItemsSource="\{Binding Login\.SavedServers\}"[\s\S]*?Classes="au-choice au-choice--compact"/);
  assert.match(axaml, /ItemsSource="\{Binding Login\.SavedServers\}"[\s\S]*?TextTrimming="CharacterEllipsis"/);
  assert.match(axaml, /ItemsSource="\{Binding Login\.SavedServers\}"[\s\S]*?ToolTip\.Tip="\{Binding Url\}"/);
  const mobile = await readFile(resolve(repository, 'AgentUp.Mobile/src/features/servers/components/ServerSetupScreen.tsx'), 'utf8');
  assert.match(mobile, /auBox\('signIn'\)/);
  assert.match(mobile, /auBox\('choice', 'choiceCompact', 'quiet'\)/);
  assert.match(mobile, /auBox\('input', 'quiet'\)/);
  assert.match(mobile, /auBox\('choiceSelected'\)/);
  assert.match(mobile, /auText\('choiceLabel'\)/);
  assert.match(mobile, /numberOfLines=\{1\}/);
  const example = catalog.surfaces.find(surface => surface.id === 'auth')?.components.find(item => item.id === 'sign-in');
  const choice = catalog.surfaces.find(surface => surface.id === 'primitives')?.components.find(item => item.id === 'choice');
  assert.ok(example?.html.includes('au-choice au-choice--compact'));
  assert.ok(example?.html.includes('au-sign-in-list'));
  assert.ok(example?.html.includes('au-choice-label'));
  assert.ok(example?.html.includes('title="http://127.0.0.1:9"'));
  assert.ok(choice?.html.includes('au-choice--selected'));
  assert.doesNotMatch(example?.html ?? '', /Saved sign-in(?!s)|No saved sign-in/);
  assert.doesNotMatch(axaml, /Saved sign-in(?!s)|No saved sign-in|In-app demo/);
  assert.doesNotMatch(mobile, /Saved sign-in(?!s)|No saved sign-in/);
  assert.doesNotMatch(example?.html ?? '', /au-overlay-panel/);
});

test('Mobile does not rebuild catalog fills from color tokens', async () => {
  const fill = /backgroundColor:\s*agentUpTheme\.colors\.(?:surface|surfaceRaised|surfaceSelected|accent)\b/;
  const selectedBorder = /border(?:Top|Bottom|Left|Right)?Color:\s*agentUpTheme\.colors\.borderSelected/;
  for (const file of await filesUnder(resolve(repository, 'AgentUp.Mobile/src'), new Set(['.ts', '.tsx']))) {
    const source = await readFile(file, 'utf8');
    assert.doesNotMatch(source, fill, `${file} restates a catalog fill from a color token`);
    assert.doesNotMatch(source, selectedBorder, `${file} uses the selected border as default chrome`);
  }
});

test('showcase page CSS is layout-only; catalog classes own paint', async () => {
  const css = await readFile(resolve(repository, 'docs/src/pages/design-system/index.module.css'), 'utf8');
  const painted = [];
  for (const rule of parseRules(css)) {
    for (const [property] of rule.declarations) {
      if (!layoutCssProperties.has(property)) painted.push(`${rule.selectors.join(', ')} { ${property} }`);
    }
  }
  assert.deepEqual(painted, [], 'showcase module CSS paints instead of using catalog classes');
});

test('interaction stays neutral: no hover or pressed rule paints an accent fill', () => {
  const accentFills = new Set([
    'color-accent', 'color-accent-bright', 'color-accent-soft', 'color-accent-hover',
    'color-accent-dark', 'color-accent-line',
    'color-surface-selected', 'color-surface-selected-strong', 'color-surface-selected-soft',
  ]);
  // An element that already rests on the accent may brighten it on hover; that is
  // the accent behaving as an element, not as a state layer. What this forbids is
  // a neutral control acquiring an accent fill on interaction.
  const restingBackground = new Map();
  for (const rule of rules) {
    for (const selector of rule.selectors) {
      const parsed = parseSelector(selector);
      if (!parsed || parsed.pseudo) continue;
      for (const [property, value] of rule.declarations) {
        if (property === 'background' || property === 'background-color') {
          restingBackground.set(parsed.modifierClass ?? parsed.baseClass, varName(value));
        }
      }
    }
  }
  const offenders = [];
  for (const rule of rules) {
    for (const selector of rule.selectors) {
      const parsed = parseSelector(selector);
      if (!parsed || parsed.pseudo !== 'hover') continue;
      const className = parsed.modifierClass ?? parsed.baseClass;
      const resting = restingBackground.get(className) ?? restingBackground.get(parsed.baseClass);
      if (resting && accentFills.has(resting)) continue;
      for (const [property, value] of rule.declarations) {
        if (property !== 'background' && property !== 'background-color') continue;
        const token = varName(value);
        // The close control is the documented exception: it turns danger red.
        if (token && accentFills.has(token) && parsed.baseClass !== 'au-chrome-close') {
          offenders.push(`${selector} { ${property}: ${value} }`);
        }
      }
    }
  }
  assert.deepEqual(offenders, [], 'a neutral control must hover to a neutral state layer, not the accent');
});

test('every text role stays legible on the selection and state fills it can sit on', () => {
  const textRoles = ['text-primary', 'text-secondary', 'text-muted'];
  const fills = ['surface-selected', 'surface-selected-strong', 'surface-selected-soft', 'surface', 'surface-raised', 'surface-overlay'];
  const failures = [];
  for (const fill of fills) {
    for (const role of textRoles) {
      const ratio = contrast(tokens[`color-${role}`], tokens[`color-${fill}`]);
      if (ratio < 4.5) failures.push(`${role} on ${fill} = ${ratio.toFixed(2)}:1`);
    }
  }
  assert.deepEqual(failures, [], 'a text role fails WCAG AA on a fill the catalog puts it on');
});

test('marketing CSS keeps the retired ambient neon treatment forbidden', () => {
  assert.doesNotMatch(marketing, /text-shadow|drop-shadow|radial-gradient/i);
});

test('documentation catalog encodes a skim path rather than marketing chips', () => {
  const docs = catalog.surfaces.find(surface => surface.id === 'documentation');
  assert.ok(docs, 'catalog is missing documentation surface');
  const ids = docs.components.map(component => component.id);
  for (const id of [
    'doc-kicker', 'doc-focus', 'doc-meta', 'doc-what', 'doc-spine',
    'doc-contract', 'doc-fork', 'doc-facts', 'doc-surfaces', 'doc-steps',
    'doc-callout', 'doc-next',
  ]) {
    assert.ok(ids.includes(id), `documentation catalog is missing ${id}`);
  }
  const kicker = docs.components.find(component => component.id === 'doc-kicker');
  assert.match(kicker.html, /au-field-label/);
  assert.doesNotMatch(kicker.html, /au-eyebrow/);
  const surfaces = docs.components.find(component => component.id === 'doc-surfaces');
  assert.match(surfaces.html, /au-field-label/);
  assert.doesNotMatch(surfaces.html, /au-badge au-doc-surface/);
  const spine = docs.components.find(component => component.id === 'doc-spine');
  assert.match(spine.html, /au-doc-spine__n/);
  assert.doesNotMatch(spine.html, /On this page/);
  assert.doesNotMatch(spine.html, /au-doc-spine__beat--selected/);
  const what = docs.components.find(component => component.id === 'doc-what');
  assert.doesNotMatch(what.html, /au-field-label/);
  const focus = docs.components.find(component => component.id === 'doc-focus');
  assert.match(focus.html, /Watch/);
  assert.doesNotMatch(focus.html, /Remember/);
  const callout = docs.components.find(component => component.id === 'doc-callout');
  assert.match(callout.html, /au-callout--warning/);
  assert.match(callout.html, /au-doc-callout__body/);
  assert.match(callout.html, /localhost:5000/);
  assert.match(callout.html, /localhost:5001/);
});

test('docs.css uses semantic tokens rather than raw product colors', async () => {
  const css = await readFile(new URL('src/docs.css', root), 'utf8');
  assert.doesNotMatch(css, /#[0-9a-fA-F]{3,8}/);
  assert.match(css, /\.au-doc-kicker/);
  assert.match(css, /\.au-doc-what/);
  assert.match(css, /\.au-doc-next/);
  assert.match(css, /clamp\(2\.25rem, 4vw, 2\.75rem\)/);
  assert.match(css, /\.au-doc-spine__beat--selected/);
  assert.match(css, /\.au-doc-callout__body/);
});

test('brand voice is a closed lifecycle schema with required identity fields', async () => {
  const voice = JSON.parse(await readFile(new URL('brand/voice.json', root), 'utf8'));
  for (const field of ['productName', 'category', 'promise', 'boundary']) {
    assert.equal(typeof voice[field], 'string');
    assert.ok(voice[field].length > 0, `voice.${field} is empty`);
  }
  assert.deepEqual(Object.keys(voice.lifecycle), ['available', 'preview', 'experimental', 'planned']);
  for (const label of Object.values(voice.lifecycle)) {
    assert.equal(typeof label, 'string');
    assert.ok(label.length > 0);
  }
});

test('product consumers do not introduce a second palette', async () => {
  const roots = [
    resolve(repository, 'AgentUp.Desktop'),
    resolve(repository, 'AgentUp.Mobile/src'),
    resolve(repository, 'docs/src'),
  ];
  const extensions = new Set(['.axaml', '.cs', '.css', '.js', '.ts', '.tsx']);
  for (const dir of roots) {
    for (const file of await filesUnder(dir, extensions)) {
      const source = await readFile(file, 'utf8');
      assert.doesNotMatch(source, /#[0-9a-f]{3,8}\b|rgba?\s*\(/i, `${file} redefines a design-system color`);
    }
  }
});

test('installed Mobile chrome stays on the compiled canvas token', async () => {
  const manifest = JSON.parse(await readFile(resolve(repository, 'AgentUp.Mobile/public/manifest.json'), 'utf8'));
  const expo = JSON.parse(await readFile(resolve(repository, 'AgentUp.Mobile/app.json'), 'utf8'));
  assert.equal(manifest.background_color, agentUpTheme.colors.canvas);
  assert.equal(manifest.theme_color, agentUpTheme.colors.canvas);
  assert.equal(expo.expo.userInterfaceStyle, 'dark');
});

function avaloniaEmits(name, value) {
  if (name.startsWith('color-') || name.startsWith('weight-') || name.startsWith('line-')) return true;
  if (name === 'font-sans' || name === 'font-mono') return true;
  if (name.startsWith('radius-') && value.includes('999')) return false;
  const px = toPx(value);
  if (px == null) return false;
  return name.startsWith('space-')
    || name.startsWith('radius-')
    || name.startsWith('font-size-')
    || name.startsWith('control-height')
    || name === 'stroke'
    || name === 'stroke-strong';
}

function contrast(foreground, background) {
  const relative = hex => {
    const channels = [1, 3, 5].map(index => Number.parseInt(hex.slice(index, index + 2), 16) / 255);
    const [r, g, b] = channels.map(c => (c <= 0.04045 ? c / 12.92 : ((c + 0.055) / 1.055) ** 2.4));
    return 0.2126 * r + 0.7152 * g + 0.0722 * b;
  };
  const light = Math.max(relative(foreground), relative(background));
  const dark = Math.min(relative(foreground), relative(background));
  return (light + 0.05) / (dark + 0.05);
}

function parseStyleBlocks(axaml) {
  return [...axaml.matchAll(/<Style Selector="([^"]+)">([\s\S]*?)<\/Style>/g)].map(([, selector, body]) => ({
    selector,
    properties: [...body.matchAll(/Property="([^"]+)"/g)].map(match => match[1]),
  }));
}

async function filesUnder(directory, extensions) {
  const entries = await readdir(directory, { withFileTypes: true });
  const nested = await Promise.all(entries
    .filter(entry => !['bin', 'obj', 'node_modules', 'build', 'dist'].includes(entry.name))
    .map(entry => entry.isDirectory()
      ? filesUnder(resolve(directory, entry.name), extensions)
      : extensions.has(extname(entry.name)) && !/\.test\.[^.]+$/.test(entry.name)
        ? [resolve(directory, entry.name)]
        : []));
  return nested.flat();
}

async function readProductCss(base) {
  const src = new URL('src/', base);
  const product = await readFile(new URL('product.css', src), 'utf8');
  const extras = (await readdir(src))
    .filter(name => name.endsWith('.css') && !['agent-up.css', 'product.css', 'marketing.css', 'docs.css'].includes(name))
    .sort();
  if (!extras.length) return product;
  const fragments = await Promise.all(extras.map(name => readFile(new URL(name, src), 'utf8')));
  return `${product}\n\n${fragments.join('\n\n')}`;
}

function scene(attributes, body = '<p>body</p>') {
  return `<section ${attributes}>${body}</section>`;
}

function chipFor(attributes) {
  const id = attributes.match(/data-aun-scene="([^"]*)"/)?.[1] ?? 'screen';
  const surface = attributes.match(/data-aun-surface="([^"]*)"/)?.[1] === 'mobile' ? 'mobile' : 'desktop';
  const slot = surface === 'mobile' ? 'data-aun-mobile' : 'data-aun-desktop';
  return `<section data-aun-screen="${id}" data-aun-title="Screen" ${slot}="${id}"></section>`;
}

test('a New UI scene is read from its attributes', () => {
  const attributes = 'data-aun-scene="bridge" data-aun-title="Bridge" data-aun-surface="desktop" data-aun-intro="Triage"';
  const parsed = parseNewUi(`${chipFor(attributes)}\n${scene(attributes)}`);
  const scenes = parsed.scenes;
  assert.equal(scenes.length, 1);
  assert.equal(scenes[0].id, 'bridge');
  assert.equal(scenes[0].title, 'Bridge');
  assert.equal(scenes[0].surface, 'desktop');
  assert.equal(scenes[0].intro, 'Triage');
  assert.equal(scenes[0].html, '<p>body</p>');
  assert.equal(parsed.screens[0].intro, 'Triage');
});

test('a section that is not a scene is skipped rather than parsed as one', () => {
  const attributes = 'data-aun-scene="tasks" data-aun-title="Tasks" data-aun-surface="mobile" data-aun-intro="Queue"';
  const html = [
    '<section class="decoration">ignored</section>',
    chipFor(attributes),
    scene(attributes),
  ].join('\n');
  const parsed = parseNewUi(html);
  assert.deepEqual(parsed.scenes.map(item => item.id), ['tasks']);
  assert.deepEqual(parsed.screens.map(item => item.id), ['tasks']);
});

test('a scene keeps its own nested sections rather than ending at the first one', () => {
  const attributes = 'data-aun-scene="bridge" data-aun-title="Bridge" data-aun-surface="desktop" data-aun-intro="Triage"';
  const parsed = parseNewUi(`${chipFor(attributes)}\n${scene(attributes, '<section>inner</section><p>after</p>')}`);
  assert.match(parsed.scenes[0].html, /<p>after<\/p>$/, 'the scene must not be truncated at the inner close');
});

test('a scene must name itself, say which surface it is, and carry a title', () => {
  assert.throws(() => parseNewUi(scene('data-aun-scene="" data-aun-title="T" data-aun-surface="desktop"')),
    /no id/);
  assert.throws(() => parseNewUi(scene('data-aun-scene="a" data-aun-title="T" data-aun-surface="watch"')),
    /desktop or mobile/);
  assert.throws(() => parseNewUi(scene('data-aun-scene="a" data-aun-surface="desktop"')),
    /missing data-aun-title/);
  assert.throws(() => parseNewUi('<p>no scenes here</p>'), /no scenes/);
});

test('a duplicate scene id is refused', () => {
  const one = scene('data-aun-scene="bridge" data-aun-title="Bridge" data-aun-surface="desktop"');
  assert.throws(() => parseNewUi(`${one}\n${one}`), /Duplicate New UI scene id "bridge"/);
});

test('an unclosed scene is refused rather than silently swallowing the file', () => {
  assert.throws(
    () => parseNewUi('<section data-aun-scene="a" data-aun-title="T" data-aun-surface="desktop"><p>x</p>'),
    /missing its closing/);
});

test('a scene title carries no markup into the page, however it is nested', () => {
  const plain = wrapNewUiScene(
    { id: 'a', title: 'Br<span>idge', surface: 'desktop', intro: '', html: '<p>body</p>' });
  const nested = wrapNewUiScene(
    { id: 'b', title: 'Br<<span>span>idge', surface: 'desktop', intro: '', html: '<p>body</p>' });

  assert.match(plain, /<title>Bridge — Agent-Up new UI<\/title>/);
  // What is left of a nested tag stays text, and the escape makes it text on the page too, so
  // nothing in a title can open an element whatever the strip leaves behind.
  assert.match(nested, /<title>Brspan&gt;idge — Agent-Up new UI<\/title>/);
  assert.ok(!nested.includes('<span>'), 'no tag may survive the strip');
});

test('a screen pairs its desktop and mobile scenes under one chip', () => {
  const desktop = scene('data-aun-scene="bridge" data-aun-title="Bridge" data-aun-surface="desktop" data-aun-intro="Desk"');
  const mobile = scene('data-aun-scene="mobile-bridge" data-aun-title="Mobile · Bridge" data-aun-surface="mobile" data-aun-intro="Phone"');
  const row = '<section data-aun-screen="bridge" data-aun-title="Bridge" data-aun-desktop="bridge" data-aun-mobile="mobile-bridge"></section>';
  const parsed = parseNewUi(`${row}\n${desktop}\n${mobile}`);
  assert.equal(parsed.screens.length, 1);
  assert.equal(parsed.screens[0].desktopId, 'bridge');
  assert.equal(parsed.screens[0].mobileId, 'mobile-bridge');
  assert.equal(parsed.screens[0].intro, 'Desk');
  const manifest = newUiManifest(parsed);
  assert.equal(manifest.screens[0].title, 'Bridge');
  assert.equal(manifest.scenes.length, 2);
});

test('a screen intro is kept when the row writes one', () => {
  const desktop = scene('data-aun-scene="bridge" data-aun-title="Bridge" data-aun-surface="desktop" data-aun-intro="Desk"');
  const row = '<section data-aun-screen="bridge" data-aun-title="Bridge" data-aun-intro="Both" data-aun-desktop="bridge"></section>';
  const parsed = parseNewUi(`${row}\n${desktop}`);
  assert.equal(parsed.screens[0].intro, 'Both');
  assert.equal(parsed.screens[0].mobileId, '');
});

test('a scene left off every screen is refused', () => {
  const desktop = scene('data-aun-scene="bridge" data-aun-title="Bridge" data-aun-surface="desktop" data-aun-intro="Desk"');
  const mobile = scene('data-aun-scene="mobile-bridge" data-aun-title="Bridge" data-aun-surface="mobile" data-aun-intro="Phone"');
  const row = '<section data-aun-screen="bridge" data-aun-title="Bridge" data-aun-desktop="bridge"></section>';
  assert.throws(() => parseNewUi(`${row}\n${desktop}\n${mobile}`), /mobile-bridge" is not on a screen/);
});

test('a screen must name a real scene of the surface it claims', () => {
  const desktop = scene('data-aun-scene="bridge" data-aun-title="Bridge" data-aun-surface="desktop" data-aun-intro="Desk"');
  assert.throws(
    () => parseNewUi(`<section data-aun-screen="bridge" data-aun-title="Bridge" data-aun-desktop="missing"></section>\n${desktop}`),
    /unknown scene "missing"/,
  );
  assert.throws(
    () => parseNewUi(`<section data-aun-screen="bridge" data-aun-title="Bridge" data-aun-mobile="bridge"></section>\n${desktop}`),
    /names "bridge" as mobile, but that scene is desktop/,
  );
  assert.throws(
    () => parseNewUi(`<section data-aun-screen="bridge" data-aun-title="Bridge"></section>\n${desktop}`),
    /neither a desktop nor a mobile/,
  );
  const first = '<section data-aun-screen="bridge" data-aun-title="Bridge" data-aun-desktop="bridge"></section>';
  const second = '<section data-aun-screen="other" data-aun-title="Other" data-aun-desktop="bridge"></section>';
  assert.throws(
    () => parseNewUi(`${first}\n${second}\n${desktop}`),
    /already on screen "bridge"/,
  );
});

/** The New UI assembled the way the build does it: from its own catalog alone, never the Old UI's. */
async function assembleNewUi() {
  const icons = parseIcons(await readFile(new URL('../src/icons.html', import.meta.url), 'utf8'));
  const extra = parseCatalog(expandIcons(await readFile(new URL('../src/new-ui/catalog.html', import.meta.url), 'utf8'), icons));
  applyDemo(extra, await loadDemo());
  const screens = await readFile(new URL('../src/new-ui/screens.html', import.meta.url), 'utf8');
  for (const surface of extra.surfaces) {
    for (const component of surface.components) {
      if (!hasContentSlots(component)) continue;
      component.source = component.html;
      component.html = applyDefaultParts(component);
    }
  }
  return assembleScreens(extra, screens);
}

test('new UI screens pair desktop and mobile instead of a chip per surface', async () => {
  const { screens, scenes } = await assembleNewUi();
  assert.deepEqual(screens.map(item => item.id), [
    'team', 'agent-overview', 'application', 'agent-chat',
    'agent-git', 'agent-files', 'agent-file', 'agent-settings', 'tasks', 'tasks-repository', 'settings',
  ]);
  assert.deepEqual(screens.map(item => item.title), [
    'Team', 'Agent · Overview', 'Agent · Application', 'Agent · Chat',
    'Agent · Git', 'Agent · Files', 'Agent · File', 'Agent · Settings', 'Tasks', 'Tasks · Repository', 'Settings',
  ]);
  const files = screens.find(item => item.id === 'agent-files');
  assert.equal(files.desktopId, 'agent-files');
  assert.equal(files.mobileId, 'mobile-agent-files');
  const file = screens.find(item => item.id === 'agent-file');
  assert.equal(file.mobileId, 'mobile-agent-file');
  const team = screens.find(item => item.id === 'team');
  assert.equal(team.desktopId, 'team');
  assert.equal(team.mobileId, 'mobile-team');
  const application = screens.find(item => item.id === 'application');
  assert.equal(application.desktopId, 'application');
  assert.equal(application.mobileId, 'mobile-application');
  assert.equal(screens.some(item => item.id === 'menu' || item.id === 'bridge' || item.id === 'train' || item.id === 'sidebar'), false);
  for (const scene of scenes.filter(item => item.surface === 'desktop')) {
    assert.match(scene.html, /aria-label="Sidebar"/, `${scene.id} is missing the sidebar`);
    assert.match(scene.html, /SERVER ONLINE/, `${scene.id} is missing the window bar`);
    assert.match(scene.html, />Bob</, `${scene.id} is missing Bob`);
    assert.match(scene.html, />Hector</, `${scene.id} is missing Hector`);
    assert.match(scene.html, />Lucy</, `${scene.id} is missing Lucy`);
    assert.match(scene.html, />Frank</, `${scene.id} is missing Frank`);
    assert.match(scene.html, />Mia</, `${scene.id} is missing Mia`);
    assert.match(scene.html, /Add workspace/, `${scene.id} is missing Add`);
    assert.match(scene.html, />Team</, `${scene.id} is missing Team`);
    assert.match(scene.html, />Tasks</, `${scene.id} is missing Tasks`);
    assert.match(scene.html, />Settings</, `${scene.id} is missing Settings`);
    assert.doesNotMatch(scene.html, /‹ Team/, `${scene.id} still has a Team back button`);
    assert.doesNotMatch(scene.html, /Switch back/, `${scene.id} still switches back from the rail`);
    assert.match(scene.html, /aria-label="Log out of this server"/, `${scene.id} has no Logout at the foot of the rail`);
  }
  for (const id of ['mobile-team', 'mobile-tasks', 'mobile-settings']) {
    assert.match(scenes.find(item => item.id === id).html, /aria-label="Log out of this server"/, `${id} has no Logout above the tab bar`);
  }
  const teamScene = scenes.find(item => item.id === 'team');
  assert.match(teamScene.html, /Restock featured products/);
  assert.match(teamScene.html, /aun-state-map__branch--working/);
  assert.match(teamScene.html, /aun-state-map__branch--idle/);
  assert.match(teamScene.html, /aun-state-map__branch--waiting/);
  assert.match(teamScene.html, /aun-state-map__branch--halted/);
  assert.match(teamScene.html, /feat\/45-deliver/);
  assert.match(teamScene.html, /feat\/44-restock/);
  assert.match(teamScene.html, />main</);
  assert.equal(teamScene.html.match(/class="au-workspace-branch"/g).length, 4);
  assert.match(teamScene.html, /au-status-dot--healthy/);
  assert.match(teamScene.html, /au-status-dot--warning/);
  assert.match(teamScene.html, /au-status-dot--danger/);
  assert.match(teamScene.html, /au-status-dot--idle/);
  assert.match(teamScene.html, />Wait for approval</);
  assert.match(teamScene.html, />Error</);
  assert.match(teamScene.html, /aun-state-map__message/);
  assert.doesNotMatch(teamScene.html, /In progress/);
  assert.doesNotMatch(teamScene.html, /Task source/);
  const phoneTeam = scenes.find(item => item.id === 'mobile-team');
  // The phone lists the team as cards: initials, name and kind, a status in that kind's words, and the task held.
  assert.doesNotMatch(phoneTeam.html, /aun-state-map/);
  assert.equal(phoneTeam.html.match(/class="aun-repo-card"/g).length, 5);
  assert.match(phoneTeam.html, /aun-avatar aun-avatar--sm aun-hue-\d">B</);
  assert.match(phoneTeam.html, />Dev reviewer</);
  assert.match(phoneTeam.html, />PM reviewer</);
  assert.match(phoneTeam.html, />Implementing</);
  assert.match(phoneTeam.html, />Error</);
  assert.match(phoneTeam.html, />Waiting</);
  assert.match(phoneTeam.html, /aun-member-task[^>]*><span class="aun-repo-count__label">example\/repository<\/span><span class="aun-repo-count__value">#44</);
  assert.match(phoneTeam.html, />Epic manager</);
  assert.match(phoneTeam.html, />Assessing</);
  assert.match(phoneTeam.html, /aun-member-task[^>]*><span class="aun-repo-count__label">Epic<\/span><span class="aun-repo-count__value">#1</);
  assert.match(phoneTeam.html, /5 agents · 2 working · 1 idle · 1 waiting for approval · 1 error/);
  // An open member's head shows them as their Team card does, and Apps is cards with a Workspace card first.
  const memberPage = scenes.find(item => item.id === 'mobile-agent-overview').html;
  assert.match(memberPage, /aun-member-identity/);
  assert.match(memberPage, /aun-avatar aun-avatar--md aun-hue-\d">B</);
  assert.match(memberPage, />Implementing</);
  assert.match(memberPage, /aun-repo-card__name aun-grow">Workspace</);
  assert.doesNotMatch(memberPage, /au-workspace-name/);
  assert.doesNotMatch(scenes.find(item => item.id === 'team').html, /Reading the team/);
  assert.doesNotMatch(scenes.find(item => item.id === 'team').html, /Harbor Shop/);
  assert.match(scenes.find(item => item.id === 'agent-overview').html, />Bob</);
  assert.doesNotMatch(scenes.find(item => item.id === 'agent-overview').html, /Harbor Shop/);
  const desktopApp = scenes.find(item => item.id === 'application');
  assert.match(desktopApp.html, /au-screen-aside/);
  assert.match(desktopApp.html, /aun-validate-rail/);
  assert.match(desktopApp.html, /Checkout featured goods/);
  assert.match(desktopApp.html, /au-status-dot--healthy/);
  assert.match(desktopApp.html, /au-status-dot--warning/);
  assert.match(desktopApp.html, /au-status-dot--danger/);
  assert.match(desktopApp.html, /au-status-dot--idle/);
  assert.doesNotMatch(desktopApp.html, /au-validation-glyph/);
  assert.doesNotMatch(scenes.find(item => item.id === 'team').html, /au-screen-aside/);
  const phoneApp = scenes.find(item => item.id === 'mobile-application');
  assert.match(phoneApp.html, /Storefront/);
  assert.match(phoneApp.html, /au-validation-dock/);
  assert.match(phoneApp.html, /No check selected/);
  assert.match(phoneApp.html, /Checkout tote and lamp/);
  assert.match(phoneApp.html, /aun-validate-beat/);
  assert.match(phoneApp.html, /aun-validate__menu/);
  assert.match(phoneApp.html, /aun-validate__sheet/);
  // On a phone an open application is a sheet over its member: the grabber leads back to Apps.
  assert.match(phoneApp.html, /aria-label="Back to the apps"/);
  assert.doesNotMatch(phoneApp.html, /aun-agent-back/);
  assert.match(phoneApp.html, /aria-label="Run"/);
  assert.doesNotMatch(phoneApp.html, /au-mobile-tab-bar/);
  assert.doesNotMatch(phoneApp.html, /au-validation-glyph/);
  // The classic switch is Desktop's alone, gated on a state its client sets; the showcase leaves it out.
  assert.doesNotMatch(scenes.find(item => item.id === 'settings').html, />Interface</);
  assert.match(scenes.find(item => item.id === 'settings').html, />Capabilities</);
  assert.doesNotMatch(scenes.find(item => item.id === 'settings').html, />Auth</);
  assert.doesNotMatch(scenes.find(item => item.id === 'settings').html, />Login</);
  assert.doesNotMatch(scenes.find(item => item.id === 'mobile-settings').html, /Use classic/);
  assert.match(scenes.find(item => item.id === 'mobile-settings').html, />Capabilities</);
  assert.doesNotMatch(scenes.find(item => item.id === 'mobile-settings').html, />Auth</);
  assert.doesNotMatch(scenes.find(item => item.id === 'mobile-settings').html, />Login</);
  assert.match(scenes.find(item => item.id === 'agent-settings').html, />Settings</);
  assert.match(scenes.find(item => item.id === 'agent-settings').html, />Type</);
  assert.match(scenes.find(item => item.id === 'agent-settings').html, />Forge</);
  assert.match(scenes.find(item => item.id === 'mobile-agent-settings').html, /au-subtab--selected" type="button" aria-selected="true" data-au-action="tab-settings"/);
  assert.match(scenes.find(item => item.id === 'mobile-agent-settings').html, />Type</);
  assert.doesNotMatch(scenes.find(item => item.id === 'team').html, />Capabilities</);
  assert.match(scenes.find(item => item.id === 'tasks').html, /class="au-page-title"/);
  assert.match(scenes.find(item => item.id === 'tasks').html, /class="au-field-label"/);
  assert.match(scenes.find(item => item.id === 'settings').html, /class="au-field-label"/);
  assert.match(scenes.find(item => item.id === 'mobile-tasks').html, /class="au-page-title"/);
  assert.doesNotMatch(scenes.find(item => item.id === 'tasks').html, /aun-phone__title/);
  assert.match(scenes.find(item => item.id === 'tasks').html, /Restock featured products/);
  assert.match(scenes.find(item => item.id === 'tasks').html, />Bob</);
  assert.match(scenes.find(item => item.id === 'tasks').html, />Dequeue</);
  assert.doesNotMatch(scenes.find(item => item.id === 'tasks').html, /Reported/);
  assert.doesNotMatch(scenes.find(item => item.id === 'tasks').html, /waiting on you/);
  assert.doesNotMatch(scenes.find(item => item.id === 'mobile-tasks').html, /waiting on you/);
  assert.match(scenes.find(item => item.id === 'mobile-repo').html, /Restock featured products/);
  assert.match(scenes.find(item => item.id === 'mobile-repo').html, />Queue</);
  assert.doesNotMatch(scenes.find(item => item.id === 'tasks').html, /Nothing is queued/);
  assert.match(scenes.find(item => item.id === 'agent-overview').html, /au-workspace--selected/);
  assert.doesNotMatch(scenes.find(item => item.id === 'team').html, /au-workspace--selected/);
  for (const scene of scenes.filter(item => item.surface === 'mobile')) {
    assert.doesNotMatch(scene.html, /aria-label="Sidebar"/, `${scene.id} still has a sidebar`);
    assert.doesNotMatch(scene.html, />Bridge</, `${scene.id} still has Bridge`);
    assert.doesNotMatch(scene.html, />Train</, `${scene.id} still has Train`);
  }
  const overview = scenes.find(item => item.id === 'mobile-agent-overview');
  assert.match(overview.html, /Back to the team/);
  assert.match(overview.html, /Reload/);
  assert.match(overview.html, /Storefront/);
  const named = screens.flatMap(item => [item.desktopId, item.mobileId].filter(Boolean));
  assert.equal(named.length, scenes.length);
  assert.ok(screens.every(item => !item.title.startsWith('Mobile')));
});

test('a screen may omit its intro', () => {
  const desktop = scene('data-aun-scene="bridge" data-aun-title="Bridge" data-aun-surface="desktop"');
  const row = '<section data-aun-screen="bridge" data-aun-title="Bridge" data-aun-desktop="bridge"></section>';
  const parsed = parseNewUi(`${row}\n${desktop}`);
  assert.equal(parsed.screens[0].intro, '');
  assert.equal(parsed.scenes[0].intro, '');
});

test('a scene file replaces the inline scene and an unclosed file does not', () => {
  const inline = [
    '<section data-aun-screen="bridge" data-aun-title="Bridge" data-aun-desktop="bridge" data-aun-mobile="mobile-bridge"></section>',
    '<section data-aun-scene="bridge" data-aun-title="Bridge" data-aun-surface="desktop" data-aun-intro="Inline">inline</section>',
    '<section data-aun-scene="mobile-bridge" data-aun-title="Mobile" data-aun-surface="mobile" data-aun-intro="Phone">phone</section>',
  ].join('\n');
  const merged = applyNewUiSceneFiles(inline, [
    { html: '<section data-aun-scene="bridge" data-aun-title="Bridge" data-aun-surface="desktop">from file</section>' },
    { html: '<section data-aun-scene="mobile-bridge" data-aun-title="Mobile" data-aun-surface="mobile">no close' },
  ]);
  const parsed = parseNewUi(merged);
  assert.equal(parsed.scenes.find(item => item.id === 'bridge').html, 'from file');
  assert.equal(parsed.scenes.find(item => item.id === 'bridge').intro, '');
  assert.equal(parsed.scenes.find(item => item.id === 'mobile-bridge').html, 'phone');
});

test('new UI agent git assembles the client git pane', async () => {
  const assembled = newUiFromAssembled(await assembleNewUi());
  const git = assembled.scenes.find(item => item.id === 'agent-git');
  const mobile = assembled.scenes.find(item => item.id === 'mobile-agent-git');
  assert.match(git.html, /Git changes/);
  assert.match(git.html, />Fetch</);
  assert.match(git.html, /ProductGrid\.tsx/);
  assert.match(git.html, /class="au-chrome"/);
  assert.doesNotMatch(git.html, /PR #/);
  assert.doesNotMatch(git.html, /FINDINGS/);
  assert.match(mobile.html, /Changes/);
  assert.match(mobile.html, /Commit message/);
  assert.match(mobile.html, />Fetch</);
  // A team member is a sheet: its grabber leads out, and its own tabs are the app bar on the
  // bottom edge, under the change list that rests as a sheet below the commit box.
  assert.doesNotMatch(mobile.html, /aun-agent-back/);
  assert.match(mobile.html, /aun-agent-grabber/);
  assert.match(mobile.html, /au-git-change-sheet/);
  assert.ok(mobile.html.indexOf('Commit message') < mobile.html.indexOf('au-git-change-sheet'));
  assert.ok(mobile.html.indexOf('au-git-change-sheet') < mobile.html.indexOf('aria-label="Agent sections"'));
  assert.ok(mobile.html.indexOf('aun-agent-grabber') < mobile.html.indexOf('Commit message'));
  assert.equal(assembled.screens.find(item => item.id === 'team').mobileId, 'mobile-team');
});

test('a New UI scene publishes the slots, states, and actions a command center binds', async () => {
  const manifest = JSON.parse(await readFile(new URL('./dist/web/new-ui.json', root), 'utf8'));
  const team = manifest.scenes.find(scene => scene.id === 'team');
  const phone = manifest.scenes.find(scene => scene.id === 'mobile-application');
  assert.ok(team.slots.some(slot => slot.name === 'workspaces' && slot.kind === 'repeat' && slot.repeat === 'workspace'));
  assert.ok(team.slots.some(slot => slot.name === 'headline' && slot.kind === 'text'));
  assert.ok(team.slots.some(slot => slot.name === 'fleet' && slot.kind === 'repeat' && slot.repeat === 'fleet-lane'));
  assert.ok(team.actions.includes('add-workspace'));
  assert.ok(team.states.includes('nav'));
  const settings = manifest.scenes.find(scene => scene.id === 'settings');
  assert.ok(settings.actions.includes('use-classic'));
  assert.ok(phone.slots.some(slot => slot.name === 'application' && slot.kind === 'content'));
  assert.ok(phone.slots.some(slot => slot.name === 'summary' && slot.kind === 'text'));
  assert.ok(phone.slots.some(slot => slot.name === 'flows' && slot.repeat === 'command-flow'));
  assert.ok(phone.actions.includes('run'));
  assert.ok(phone.states.includes('open'));
  const application = manifest.scenes.find(scene => scene.id === 'application');
  assert.ok(application.actions.includes('browser-back'));
  assert.ok(application.actions.includes('browser-forward'));
  assert.ok(application.actions.includes('browser-reload'));
  assert.ok(application.actions.includes('refresh'));
  assert.ok(application.actions.includes('subtab-console'));
  assert.ok(application.actions.includes('subtab-diagnostics'));
  assert.ok(application.actions.includes('select-application'));
  assert.ok(application.actions.includes('run'));
  assert.ok(application.slots.some(slot => slot.name === 'address' && slot.kind === 'text'));
  assert.ok(application.states.includes('checks'));
  assert.ok(application.states.includes('tool'));
  assert.ok(application.states.includes('browser'));
  assert.ok(application.states.includes('console'));
  assert.ok(application.actions.includes('toggle-validation'));
  assert.ok(application.states.includes('collapsed'));
  assert.ok(application.states.includes('expanded'));
  assert.ok(application.slots.some(slot => slot.name === 'applications' && slot.repeat === 'application-tab'));
  const settingsScene = manifest.scenes.find(scene => scene.id === 'settings');
  assert.ok(settingsScene.actions.includes('use-classic'));
  assert.ok(settingsScene.slots.some(slot => slot.name === 'modules' && slot.repeat === 'settings-module'));
  assert.ok(!settingsScene.actions.includes('settings-workspace'));
  const memberSettings = manifest.scenes.find(scene => scene.id === 'agent-settings');
  assert.ok(memberSettings.actions.includes('tab-settings'));
  assert.ok(memberSettings.actions.includes('member-kind'));
  assert.ok(memberSettings.actions.includes('save-token'));
  assert.ok(memberSettings.actions.includes('save-agent-settings'));
  assert.ok(memberSettings.actions.includes('save-prompts'));
  assert.ok(memberSettings.actions.includes('confirm-overwrite'));
  assert.ok(memberSettings.actions.includes('cancel-overwrite'));
  assert.ok(memberSettings.slots.some(slot => slot.name === 'chatFields' && slot.repeat === 'settings-field'));
  const phoneMember = manifest.scenes.find(scene => scene.id === 'mobile-agent-settings');
  assert.ok(phoneMember.actions.includes('tab-settings'));
  assert.ok(phoneMember.actions.includes('member-kind'));
});

test('the mounted scene lays the title bar and fleet out, and keeps text inside a text node', async () => {
  const scene = await readFile(new URL('./dist/native/new-ui-scene.js', root), 'utf8');
  assert.equal(scene.includes('"t":"path"'), false, 'an svg path leaked out of its svg');
  assert.match(scene, /if \(node\.t === '#text'\) return h\(Text/);
  assert.match(scene, /"layout":"chrome"/);
  assert.match(scene, /"layout":"lanes"/);
  assert.match(scene, /"layout":"spread"/);
  assert.match(scene, /M4 7h16M4 12h16M4 17h16/);
  assert.match(scene, /width: 264/);
  const generated = await readFile(new URL('./dist/dotnet/NewUiScene.g.cs', root), 'utf8');
  assert.match(generated, /264,\*/);
  assert.match(generated, /avares:\/\/AgentUp.Desktop\/media\/logo.png/);
  assert.match(generated, /new Viewbox/);
  assert.match(generated, /au-validation-flow-head\\"],\\"layout\\":\\"trio\\"/);
  assert.match(generated, /IconFace/);
  const styles = await readFile(new URL('./dist/avalonia/AgentUpNewUiStyles.axaml', root), 'utf8');
  assert.match(styles, /Border\.aun-state-map__branch--working Border\.aun-state-map__mark/);
  assert.match(styles, /Border\.aun-state-map__branch--idle Border\.aun-state-map__mark/);
  assert.match(styles, /22,20,22,22/);
  assert.match(styles, /Selector="Border\.au-status-dot"[\s\S]*?CornerRadius" Value="999"/);
  assert.match(scene, /"c":\["au-workspace"\],"layout":"row"[\s\S]*?"flow":\{"d":"row","a":"center","g":12\}/);
  assert.match(scene, /"c":\["au-workspace-delete"\][\s\S]{0,80}"push":true/);
  const name = scene.indexOf('"text":"name"');
  assert.ok(name > 0);
  assert.equal(scene.slice(name, name + 80).includes('"t":"#text"'), false, 'a bound name still carries the sample text');
});

test('command centers mount the generated scene instead of drawing its regions again', async () => {
  const manifest = JSON.parse(await readFile(new URL('./dist/web/new-ui.json', root), 'utf8'));
  const desktop = await readFile(new URL('../AgentUp.Desktop/Features/Interface/Views/CommandCenterView.axaml', root), 'utf8');
  const mobile = await readFile(new URL('../AgentUp.Mobile/src/features/interface/components/CommandCenterShell.tsx', root), 'utf8');
  const regions = manifest.regions.filter(name => name.startsWith('aun-') || name.startsWith('au-screen') || name === 'au-mobile-tab-bar' || name === 'au-validation-sidebar');
  for (const name of regions) {
    assert.equal(desktop.includes(name), false, `desktop redraws ${name}`);
    assert.equal(mobile.includes(name), false, `mobile redraws ${name}`);
  }
  assert.equal(desktop.includes('ColumnDefinitions="208,'), false);
  assert.equal(mobile.includes('tabBar'), false);
  assert.equal(mobile.includes('drawer'), false);
  assert.match(desktop, /NewUiScene/);
  assert.match(mobile, /createNewUiScene/);
});

test('reading a long tag that is not a scene stays linear', () => {
  // The shape this guards: two unbounded runs around a literal backtrack quadratically here.
  const haystack = `<section ${'data-other="x" '.repeat(20000)}>no scene</section>`;
  const started = Date.now();
  assert.throws(() => parseNewUi(haystack), /no scenes/);
  assert.ok(Date.now() - started < 2000, 'parsing a long non-scene tag must not blow up');
});

test('a repeated setting control is announced by its own row, not by the shared button word', async () => {
  const { createNewUiScene } = await import(new URL('./dist/native/new-ui-scene.js', root));
  const h = (type, props, ...children) => ({ type, props: props ?? {}, children: children.flat() });
  const Scene = createNewUiScene({ createElement: h }, { View: 'View', Text: 'Text', Pressable: 'Pressable', ScrollView: 'ScrollView' });
  const expand = node => (node && typeof node.type === 'function' ? expand(node.type(node.props)) : node);
  const field = (id, title, action) => ({ id, action: 'toggle', parts: ['control'], text: { title, detail: 'Off', action, label: `${action} ${title}` } });
  const tree = expand(Scene({
    scene: 'mobile-agent-settings',
    items: { chatFields: [field('autonomy', 'Autonomous', 'Enable'), field('codex', 'Codex', 'Enable')] },
    state: { chatSettings: '1', sheeted: '1' },
    onAction: () => {},
  }));
  const labels = [];
  const walk = node => {
    if (!node || typeof node !== 'object') return;
    if (node.type === 'Pressable' && node.props.accessibilityLabel) labels.push(node.props.accessibilityLabel);
    for (const child of node.children ?? []) walk(child);
  };
  walk(tree);

  assert.ok(labels.includes('Enable Autonomous'));
  assert.ok(labels.includes('Enable Codex'));
  assert.equal(labels.includes('Enable'), false);
});

test('the scene owns the board: groups, labels, grips, tones, and the empty copy', async () => {
  const { createNewUiScene } = await import(new URL('./dist/native/new-ui-scene.js', root));
  const { newUiTheme } = await import(new URL('./dist/native/new-ui.js', root));
  const h = (type, props, ...children) => ({ type, props: props ?? {}, children: children.flat() });
  const React = { createElement: h };
  const Scene = createNewUiScene(React, { View: 'View', Text: 'Text', Pressable: 'Pressable', ScrollView: 'ScrollView' });
  // The board is the Issues tab of an open repository, which on a phone is the repository sheet.
  // The client always names the open tab, so mount it the way the client does.
  const mount = (items, onAction = () => {}) => {
    const tree = Scene({ scene: 'mobile-repo', items, onAction, state: { sheeted: '1', issuesTab: '1', tasksTab: 'issues' } });
    const expand = node => (node && typeof node.type === 'function' ? expand(node.type(node.props)) : node);
    return expand(tree);
  };
  const walk = (node, visit) => {
    if (!node || typeof node !== 'object') return;
    visit(node);
    for (const child of node.children ?? []) walk(child, visit);
  };
  const texts = node => {
    const out = [];
    walk(node, current => { if (current.type === 'Text') out.push(...current.children.filter(child => typeof child === 'string')); });
    return out;
  };
  const row = (id, action, title) => ({ id, action, text: { title, repo: 'shop/store' } });
  const board = mount({ queue: [row('q1', 'dequeue', '#51 · Anchors'), row('o1', 'queue', '#57 · Cart'), row('w1', 'stop', '#44 · Restock')] });
  const words = texts(board);
  const buttons = [];
  walk(board, node => { if (node.type === 'Pressable') buttons.push(node); });
  const background = button => Object.assign({}, ...[button.props.style].flat(Infinity).filter(Boolean)).backgroundColor;
  let grips = 0;
  walk(board, node => { if (node.type === 'View' && node.children.length === 3 && node.children.every(bar => bar?.props?.style?.height === 2)) grips += 1; });

  assert.deepEqual(words.filter(word => / · \d$/.test(word)), ['In progress · 1', 'Queue · 1', 'Open issues · 1']);
  assert.deepEqual(words.filter(word => ['Stop', 'Dequeue', 'Queue'].includes(word)), ['Stop', 'Dequeue', 'Queue']);
  assert.equal(grips, 1);
  assert.equal(background(buttons.find(button => button.props.accessibilityLabel === 'Queue')), newUiTheme.components.aunBtnPrimary.backgroundColor);
  assert.equal(background(buttons.find(button => button.props.accessibilityLabel === 'Stop')), newUiTheme.components.aunBtnDanger.backgroundColor);
  assert.equal(texts(board).some(word => word.startsWith('Nothing is queued')), false);
  assert.equal(texts(mount({ queue: [] })).some(word => word.startsWith('Nothing is queued')), true);
});

test('a member avatar is filled with the hue its initials pick, on both renderers', async () => {
  const { createNewUiScene } = await import(new URL('./dist/native/new-ui-scene.js', root));
  const { newUiTheme } = await import(new URL('./dist/native/new-ui.js', root));
  const h = (type, props, ...children) => ({ type, props: props ?? {}, children: children.flat() });
  const Scene = createNewUiScene({ createElement: h }, { View: 'View', Text: 'Text', Pressable: 'Pressable', ScrollView: 'ScrollView' });
  const tree = Scene({
    scene: 'mobile-repo',
    items: { queue: [{ id: 'w1', action: 'stop', parts: ['assignee'], text: { title: '#44', repo: 'r', agent: 'Bob', initials: 'B' } }] },
    state: { sheeted: '1', issuesTab: '1', tasksTab: 'issues' },
    text: {},
    onAction: () => {},
  });
  const fills = [];
  const walk = node => {
    if (!node || typeof node !== 'object') return;
    const style = Object.assign({}, ...[node.props?.style].flat(Infinity).filter(Boolean));
    if (style.backgroundColor) fills.push(style.backgroundColor);
    (node.children ?? []).forEach(walk);
  };
  walk(tree);
  const avalonia = await readFile(new URL('dist/dotnet/NewUiScene.g.cs', root), 'utf8');

  // 'B' is code unit 66, and 66 % 8 picks hue 2.
  assert.ok(fills.includes(newUiTheme.components.aunHue2.backgroundColor));
  assert.match(avalonia, /hash \* 31 \+ unit/);
  assert.match(avalonia, /"aun-hue-" \+ \(hash % 8\)/);
});

test('only a client that sets classicSwitch offers the way back to a classic shell', async () => {
  const { createNewUiScene } = await import(new URL('./dist/native/new-ui-scene.js', root));
  const h = (type, props, ...children) => ({ type, props: props ?? {}, children: children.flat() });
  const Scene = createNewUiScene({ createElement: h }, { View: 'View', Text: 'Text', Pressable: 'Pressable', ScrollView: 'ScrollView' });
  const words = state => {
    const found = [];
    const walk = node => {
      if (typeof node === 'string') found.push(node);
      else if (node && typeof node === 'object') (node.children ?? []).forEach(walk);
    };
    walk(Scene({ scene: 'mobile-settings', items: {}, state, text: {}, onAction: () => {} }));
    return found.join(' ');
  };
  assert.doesNotMatch(words({ nav: '2' }), /Use classic/);
  assert.match(words({ nav: '2', classicSwitch: '1' }), /Use classic/);
});

test('tapping a task row opens the task while its button keeps the row\'s own action', async () => {
  const { createNewUiScene } = await import(new URL('./dist/native/new-ui-scene.js', root));
  const h = (type, props, ...children) => ({ type, props: props ?? {}, children: children.flat() });
  const Scene = createNewUiScene({ createElement: h }, { View: 'View', Text: 'Text', Pressable: 'Pressable', ScrollView: 'ScrollView' });
  const pressed = [];
  const tree = Scene({
    scene: 'mobile-repo',
    items: { queue: [{ id: 'o1', action: 'queue', text: { title: '#57 · Cart', repo: 'shop/store' } }] },
    state: { sheeted: '1', issuesTab: '1', tasksTab: 'issues' },
    onAction: (name, id) => pressed.push(`${name}:${id}`),
  });
  const buttons = [];
  const walk = node => {
    if (!node || typeof node !== 'object') return;
    if (node.type === 'Pressable') buttons.push(node);
    for (const child of node.children ?? []) walk(child);
  };
  walk(tree);
  for (const button of buttons) button.props.onPress?.();
  assert.ok(pressed.includes('open-task:o1'));
  assert.ok(pressed.includes('queue:o1'));
});

test('the phone lists repositories as cards with their counts, and opens one as a sheet with an app bar', async () => {
  const assembled = newUiFromAssembled(await assembleNewUi());
  const list = assembled.scenes.find(item => item.id === 'mobile-tasks').html;
  const repo = assembled.scenes.find(item => item.id === 'mobile-repo').html;
  assert.match(list, /aun-repo-card/);
  assert.match(list, /aun-repo-count__label">Issues/);
  assert.match(list, /aun-repo-count__label">Epics/);
  // No prose under the cards, and a repository wears no avatar: only people do.
  assert.doesNotMatch(list, /active, queued and open|aun-avatar/);
  assert.match(repo, /aun-agent-grabber/);
  assert.match(repo, /aria-label="Repository queues"/);
  assert.ok(repo.indexOf('aun-repo-queues') < repo.indexOf('aria-label="Repository queues"'));
});

test('each prompt has its own small heading and no placeholder copy', async () => {
  const assembled = newUiFromAssembled(await assembleNewUi());
  const settings = assembled.scenes.find(item => item.id === 'mobile-agent-settings').html;
  assert.match(settings, /<p class="au-field-label">System prompt<\/p>\s*<textarea[^>]*data-au-action="system-prompt"/);
  assert.match(settings, /<p class="au-field-label">Customization prompt<\/p>\s*<textarea[^>]*data-au-action="customization-prompt"/);
  assert.doesNotMatch(settings, /<textarea[^>]*placeholder=/);
  // Each field carries the name its heading shows, for assistive technology on both renderers.
  assert.match(settings, /data-au-action="system-prompt"[^>]*aria-label="System prompt"/);
  assert.match(settings, /data-au-action="customization-prompt"[^>]*aria-label="Customization prompt"/);
  const avalonia = await readFile(new URL('dist/dotnet/NewUiScene.g.cs', root), 'utf8');
  const native = await readFile(new URL('dist/native/new-ui-scene.js', root), 'utf8');
  assert.match(avalonia, /AutomationProperties\.SetName\(box, node\.Label\)/);
  assert.match(native, /accessibilityLabel: node\.label/);
});

test('a head offers the grabber in a sheet and the back chevron in a page', async () => {
  const { createNewUiScene } = await import(new URL('./dist/native/new-ui-scene.js', root));
  const h = (type, props, ...children) => ({ type, props: props ?? {}, children: children.flat() });
  const Scene = createNewUiScene({ createElement: h }, { View: 'View', Text: 'Text', Pressable: 'Pressable', ScrollView: 'ScrollView', TextInput: 'TextInput' });
  const labels = state => {
    const found = [];
    const walk = node => {
      if (!node || typeof node !== 'object') return;
      if (node.props?.accessibilityLabel === 'Back to files') found.push(JSON.stringify(node).includes('‹') ? 'chevron' : 'grabber');
      for (const child of node.children ?? []) walk(child);
    };
    walk(Scene({ scene: 'mobile-agent-file', text: {}, state }));
    return found;
  };
  assert.deepEqual(labels({ sheeted: '1' }), ['grabber']);
  assert.deepEqual(labels({ stacked: '1' }), ['chevron']);
  assert.deepEqual(labels({}), []);
});

test('prompt drafts reset when the team member changes', async () => {
  const { createNewUiScene } = await import(new URL('./dist/native/new-ui-scene.js', root));
  const h = (type, props, ...children) => ({ type, props: props ?? {}, children: children.flat() });
  const React = { createElement: h };
  const Scene = createNewUiScene(React, {
    View: 'View',
    Text: 'Text',
    Pressable: 'Pressable',
    ScrollView: 'ScrollView',
    TextInput: 'TextInput',
  });
  const walk = (node, visit) => {
    if (!node || typeof node !== 'object') return;
    visit(node);
    for (const child of node.children ?? []) walk(child, visit);
  };
  const prompt = tree => {
    let found;
    walk(tree, node => {
      if (!found && node.type === 'TextInput' && node.props.multiline === true) found = node;
    });
    return found;
  };
  const mount = (memberId, systemPrompt) => Scene({
    scene: 'mobile-agent-settings',
    text: { memberId, systemPrompt },
    state: { memberKind: 'Author' },
  });
  prompt(mount('bob', 'A')).props.onChangeText('edited');
  assert.equal(prompt(mount('bob', 'A')).props.defaultValue, 'edited');
  assert.equal(prompt(mount('lucy', 'B')).props.defaultValue, 'B');
});

test('a wider web window keeps phone chrome full bleed and only the body at the reading column', async () => {
  const { createNewUiScene } = await import(new URL('./dist/native/new-ui-scene.js', root));
  const h = (type, props, ...children) => ({ type, props: props ?? {}, children: children.flat() });
  const React = { createElement: h };
  const Scene = createNewUiScene(React, { View: 'View', Text: 'Text', Pressable: 'Pressable', ScrollView: 'ScrollView' });
  const flatten = style => Object.assign({}, ...[style].flat(Infinity).filter(Boolean));
  const walk = (node, visit) => {
    if (!node || typeof node !== 'object') return;
    visit(node);
    for (const child of node.children ?? []) walk(child, visit);
  };
  const tree = Scene({ scene: 'mobile-team', contentWidth: 1440 });
  const bodies = [];
  const phones = [];
  walk(tree, node => {
    if (node.type !== 'View' && node.type !== 'ScrollView') return;
    const style = flatten(node.props.style);
    if (style.width === 1440 && style.alignSelf === 'center') bodies.push(style);
    if (style.width === '100%' && style.height === '100%') phones.push(style);
  });
  assert.equal(phones.length > 0, true);
  assert.equal(bodies.length, 1);
  assert.equal(bodies[0].maxWidth, '100%');
});

test('the New UI Avalonia sheet styles what the scene draws, the way the CSS does', async () => {
  const sheet = await readFile(new URL('./dist/avalonia/AgentUpNewUiStyles.axaml', root), 'utf8');
  const classic = await readFile(new URL('./dist/avalonia/AgentUpStyles.axaml', root), 'utf8');
  const style = selector => sheet.match(new RegExp(`<Style Selector="${selector.replace(/[\\^$.*+?()[\]{}|]/g, '\\$&')}">([\\s\\S]*?)</Style>`))?.[1] ?? '';
  // A class the classic shell lays out by hand still carries its CSS when the scene draws it.
  assert.match(style('Border.au-validation-sidebar-list'), /Property="Padding" Value="18,8,18,18"/);
  assert.doesNotMatch(classic, /Selector="Border\.au-validation-sidebar-list"/);
  // CSS text properties inherit: a container passes them to the text inside it.
  assert.match(style('Border.au-validation-check'), /Property="TextElement\.FontSize" Value="\{DynamicResource AgentUpFontSizeUiSm\}"/);
  // A class the scene draws on a button is styled on the Button, not only on the classic Border.
  assert.match(style('Button.au-validation-play'), /Property="Background" Value="\{DynamicResource AgentUpColorSurfaceSelectedStrongBrush\}"/);
});

test('a scene control answers only its own click, so a button inside a card does not fire the card', async () => {
  const scene = await readFile(new URL('./dist/dotnet/NewUiScene.g.cs', root), 'utf8');
  assert.match(scene, /args\.Source is not Button inner \|\| ReferenceEquals\(inner, sender\)/);
  assert.match(scene, /if \(!OwnClick\(card, args\)\) return;/);
  assert.match(scene, /if \(!OwnClick\(button, args\)\) return;/);
  assert.match(scene, /if \(!OwnClick\(press, args\)\) return;/);
});

test('Server and Logout close the desktop rail and sit above the phone tab bar', async () => {
  const catalog = await readFile(new URL('./src/new-ui/catalog.html', root), 'utf8');
  const screens = await readFile(new URL('./src/new-ui/screens.html', root), 'utf8');
  for (const rail of ['sidebar', 'sidebar-member']) {
    const block = catalog.slice(catalog.indexOf(`data-au-component="${rail}"`), catalog.indexOf('</article>', catalog.indexOf(`data-au-component="${rail}"`)));
    assert.match(block, /data-au-use="rail-session"><\/div>\s*<\/aside>/, `${rail} does not end with the session`);
  }
  assert.match(screens, /data-au-slot="session"><\/div>\s*<div data-au-slot="nav">/);
  assert.doesNotMatch(catalog, /data-au-component="settings-logout"/);
});

test('the New UI catalog is self-contained: every component its scenes name is its own', async () => {
  const { componentUses } = await import('../scripts/lib/showcase.mjs');
  const catalog = await readFile(new URL('../src/new-ui/catalog.html', import.meta.url), 'utf8');
  const screens = await readFile(new URL('../src/new-ui/screens.html', import.meta.url), 'utf8');
  const own = componentUses(catalog);
  const named = [...`${catalog}\n${screens}`.matchAll(/data-au-(?:use|repeat)="([^"]+)"/g)].map(match => match[1]);
  assert.deepEqual([...new Set(named.filter(id => !own.has(id)))], []);
});

test('the Old UI bindings come from the classic renderer, which knows nothing of the New UI', async () => {
  const build = await readFile(new URL('../scripts/build.mjs', import.meta.url), 'utf8');
  assert.match(build, /\['dist\/avalonia\/AgentUpStyles\.axaml', emitStyles\(rules, tokens, index\)\]/);
  assert.match(build, /emitNewUiStyles\(newUiRules, tokens, sceneIndex,/);
  assert.match(build, /assembleScreens\(newUiCatalog, newUiScreens\)/);
  for (const file of ['css', 'avalonia', 'native']) {
    const classic = await readFile(new URL(`../scripts/lib/${file}.mjs`, import.meta.url), 'utf8');
    assert.doesNotMatch(classic, /aun-|edges|sceneButtons|inheritText/, `scripts/lib/${file}.mjs carries New UI rendering`);
  }
});

test('each showcase screen lists the components it is built from, nested ones included', async () => {
  const { screenComponents } = await import('../scripts/lib/showcase.mjs');
  const catalog = `
    <article data-au-component="page" data-au-class="page"><div data-au-use="card"></div></article>
    <article data-au-component="card" data-au-class="card"><div data-au-repeat="row"></div></article>
    <article data-au-component="row" data-au-class="row"><span></span></article>
    <article data-au-component="dot" data-au-class="dot"><span class="dot"></span></article>
    <article data-au-component="unused" data-au-class="unused"><span></span></article>`;
  const screens = `
    <section data-au-layout="frame"><div data-au-slot="main"></div></section>
    <section data-au-screen="home" data-au-title="Home" data-au-desktop="desktop-home"></section>
    <section data-au-scene="desktop-home" data-au-layout="frame" data-au-title="Home" data-au-surface="desktop">
      <div data-au-region="main" data-au-use="page"></div>
    </section>`;
  const listed = screenComponents(screens, catalog, {
    renderedScenes: new Map([['desktop-home', '<div class="page"><span class="dot"></span></div>']]),
    components: [{ id: 'dot', rootClass: 'dot' }, { id: 'unused', rootClass: 'unused' }],
  });
  assert.deepEqual(listed.get('home'), ['page', 'card', 'row', 'dot']);
});

test('the showcase manifests carry each screen\'s components, and the New UI its own records', async () => {
  const oldUi = JSON.parse(await readFile(new URL('../dist/web/screenshots.json', import.meta.url), 'utf8'));
  const newUi = JSON.parse(await readFile(new URL('../dist/web/new-ui.json', import.meta.url), 'utf8'));
  const own = new Set(newUi.components.map(component => component.id));
  assert.ok(oldUi.screens.every(screen => screen.components.length > 0));
  assert.ok(newUi.screens.every(screen => screen.components.length > 0 && screen.components.every(id => own.has(id))));
  assert.ok(newUi.components.every(component => newUi.screens.some(screen => screen.components.includes(component.id))));
});
