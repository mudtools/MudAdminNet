/* eslint-disable vue/one-component-per-file -- 测试仅替换头部子组件与图标依赖。 */
import { createApp, nextTick } from 'vue';

import { afterEach, describe, expect, it, vi } from 'vitest';

import LayoutHeader from './header.vue';

const state = vi.hoisted(() => ({
  position: {
    fixed: false,
    header: true,
    userDropdown: false,
  },
  widget: {
    fullscreen: true,
    globalSearch: false,
    languageToggle: true,
    notification: true,
    refresh: true,
    themeToggle: true,
  },
}));

vi.mock('@mud/core/preferences', () => ({
  usePreferences: () => ({
    globalSearchShortcutKey: { value: false },
    preferences: { widget: state.widget },
    preferencesButtonPosition: { value: state.position },
  }),
}));

vi.mock('../../../context', () => ({
  useShell: () => ({
    useAccessStore: () => ({ accessMenus: [] }),
    useRefresh: () => ({ refresh: vi.fn() }),
  }),
}));

vi.mock('@mud/ui/adapter', async () => {
  const { defineComponent, h } = await import('vue');
  return {
    VbenFullScreen: defineComponent({
      name: 'VbenFullScreen',
      setup: () => () => h('span', { 'data-widget': 'fullscreen' }),
    }),
    VbenIconButton: defineComponent({
      name: 'VbenIconButton',
      setup:
        (_props, { slots }) =>
        () =>
          h('button', { type: 'button' }, slots.default?.()),
    }),
  };
});

vi.mock('@mud/ui/icons', async () => {
  const { defineComponent, h } = await import('vue');
  return {
    RotateCw: defineComponent({
      name: 'RotateCw',
      setup: () => () => h('span', { 'data-widget': 'refresh' }),
    }),
  };
});

vi.mock('../../widgets', async () => {
  const { defineComponent, h } = await import('vue');
  const stub = (name: string) =>
    defineComponent({
      name,
      setup: () => () => h('span', { 'data-widget': name }),
    });
  return {
    GlobalSearch: stub('global-search'),
    LanguageToggle: stub('language-toggle'),
    PreferencesButton: stub('preferences'),
    ThemeToggle: stub('theme-toggle'),
  };
});

const mounted: ReturnType<typeof createApp>[] = [];

async function mountHeader() {
  const root = document.createElement('div');
  document.body.append(root);
  const app = createApp(LayoutHeader);
  app.mount(root);
  mounted.push(app);
  await nextTick();
  return root;
}

function resetState() {
  state.position = { fixed: false, header: true, userDropdown: false };
  state.widget = {
    fullscreen: true,
    globalSearch: false,
    languageToggle: true,
    notification: true,
    refresh: true,
    themeToggle: true,
  };
}

afterEach(() => {
  for (const app of mounted.splice(0)) app.unmount();
  document.body.replaceChildren();
  resetState();
});

describe('基础布局头部功能按钮', () => {
  it('偏好按钮改为固定定位时仍保留右上角语言切换按钮', async () => {
    state.position = { fixed: true, header: false, userDropdown: false };

    const root = await mountHeader();

    expect(root.querySelector('[data-widget="language-toggle"]')).toBeTruthy();
    expect(root.querySelector('[data-widget="theme-toggle"]')).toBeNull();
    expect(root.querySelector('[data-widget="preferences"]')).toBeNull();
    expect(root.querySelector('[data-widget="fullscreen"]')).toBeTruthy();
  });

  it('偏好按钮位于头部时同时展示主题与语言切换', async () => {
    const root = await mountHeader();

    expect(root.querySelector('[data-widget="preferences"]')).toBeTruthy();
    expect(root.querySelector('[data-widget="theme-toggle"]')).toBeTruthy();
    expect(root.querySelector('[data-widget="language-toggle"]')).toBeTruthy();
  });

  it('关闭启用语言切换后不再渲染语言按钮', async () => {
    state.widget.languageToggle = false;

    const root = await mountHeader();

    expect(root.querySelector('[data-widget="language-toggle"]')).toBeNull();
  });
});
