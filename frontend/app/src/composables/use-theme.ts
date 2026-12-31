import type { ThemeModeType } from '@mud/core/preferences';

import { computed, reactive, readonly, watch } from 'vue';

import { getPreferenceManager, initAppPreferences } from '@/core/preferences';
import { isDarkTheme } from '@mud/core/preferences';
import { isValidColor, TinyColor } from '@mud/foundation';
import { brandTokens } from '@mud/styles/theme';

export interface ThemePreset {
  color: string;
  id: string;
  nameKey: string;
}

/** 预置皮肤色：默认色取共享令牌，避免与 @mud/styles 出现两套真相。 */
export const THEME_PRESETS: ThemePreset[] = [
  {
    color: brandTokens.primary,
    id: 'default',
    nameKey: 'pages.app.profile.themes.default',
  },
  {
    color: '#4f46e5',
    id: 'indigo',
    nameKey: 'pages.app.profile.themes.indigo',
  },
  {
    color: '#7c3aed',
    id: 'violet',
    nameKey: 'pages.app.profile.themes.violet',
  },
  { color: '#0d9488', id: 'teal', nameKey: 'pages.app.profile.themes.teal' },
  { color: '#16a34a', id: 'green', nameKey: 'pages.app.profile.themes.green' },
  {
    color: '#f97316',
    id: 'orange',
    nameKey: 'pages.app.profile.themes.orange',
  },
  { color: '#e11d48', id: 'rose', nameKey: 'pages.app.profile.themes.rose' },
  { color: '#334155', id: 'slate', nameKey: 'pages.app.profile.themes.slate' },
];

const state = reactive({
  dark: false,
  mode: 'auto' as ThemeModeType,
  primary: brandTokens.primary,
  ready: false,
});

let stopWatch: (() => void) | undefined;

function normalizeColor(color: string | undefined) {
  return color && isValidColor(color)
    ? new TinyColor(color).toHexString()
    : brandTokens.primary;
}

function syncFromPreferences() {
  const theme = getPreferenceManager().getPreferences().theme;
  state.mode = theme.mode;
  state.primary = normalizeColor(theme.colorPrimary);
}

/**
 * 把当前偏好落到 DOM：
 * - `dark` 与 `van-theme-dark` 两个 class 同时切换（Vant 4 暗色依赖后者）；
 * - 品牌派生色以行内变量写入，优先级高于 tokens.css 的 `html:root`；
 * - 中性色与语义色由 tokens-dark.css 负责，这里不覆盖。
 */
function applyTheme() {
  if (typeof document === 'undefined') return;
  const root = document.documentElement;
  const dark = isDarkTheme(state.mode);
  state.dark = dark;
  root.classList.toggle('dark', dark);
  root.classList.toggle('van-theme-dark', dark);
  root.style.colorScheme = dark ? 'dark' : 'light';

  const base = new TinyColor(state.primary);
  const set = (name: string, value: string) =>
    root.style.setProperty(name, value);
  set('--mud-color-primary', base.toHexString());
  set('--mud-color-primary-hover', base.clone().lighten(8).toHexString());
  set('--mud-color-primary-active', base.clone().darken(8).toHexString());
  set(
    '--mud-color-primary-gradient-end',
    base.clone().lighten(12).toHexString(),
  );
  set(
    '--mud-color-primary-soft',
    base
      .clone()
      .setAlpha(dark ? 0.18 : 0.12)
      .toRgbString(),
  );
  set('--mud-color-on-primary', base.clone().isLight() ? '#1f2937' : '#fff');

  const background = getComputedStyle(root)
    .getPropertyValue('--mud-color-background')
    .trim();
  if (background) {
    document
      .querySelector('meta[name="theme-color"]')
      ?.setAttribute('content', background);
  }
}

/** 初始化主题：读偏好 → 首次落地 → 监听偏好变化。 */
export async function initAppTheme(namespace: string) {
  const manager = await initAppPreferences(namespace);
  syncFromPreferences();
  applyTheme();
  state.ready = true;
  // 重复初始化先释放旧监听，避免覆盖 stopWatch 造成 watcher 泄漏
  stopWatch?.();
  stopWatch = watch(
    () => manager.getPreferences().theme,
    () => {
      syncFromPreferences();
      applyTheme();
    },
    { deep: true },
  );
}

/**
 * 重新计算主题。
 *
 * 原生端从后台恢复时 `prefers-color-scheme` 变化事件可能不触发，需在 resume 时重算一次。
 */
export function refreshTheme() {
  if (!state.ready) return;
  syncFromPreferences();
  applyTheme();
}

export function destroyAppTheme() {
  stopWatch?.();
  stopWatch = undefined;
  state.ready = false;
}

export function setThemeMode(mode: ThemeModeType) {
  getPreferenceManager().updatePreferences({ theme: { mode } });
}

export function setThemeColor(color: string) {
  getPreferenceManager().updatePreferences({
    theme: { colorPrimary: normalizeColor(color) },
  });
}

export function useAppTheme() {
  return {
    isDark: computed(() => state.dark),
    presets: THEME_PRESETS,
    setThemeColor,
    setThemeMode,
    state: readonly(state),
    currentPreset: computed(
      () =>
        THEME_PRESETS.find(
          (preset) =>
            preset.color.toLowerCase() === state.primary.toLowerCase(),
        ) ?? null,
    ),
  };
}
