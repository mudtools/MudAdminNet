/* eslint-disable vue/one-component-per-file -- 测试仅替换用户菜单的弹层、偏好与锁屏依赖。 */
import { createApp, h, nextTick } from 'vue';

import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

import UserDropdown from './user-dropdown.vue';

const mocks = vi.hoisted(() => ({
  closeLockModal: vi.fn(),
  confirm: vi.fn(),
  lockScreen: vi.fn(),
  openLockModal: vi.fn(),
  openPreferences: vi.fn(),
}));

vi.mock('@mud/core/preferences', async () => {
  const { reactive, ref } = await import('vue');
  return {
    usePreferences: () => ({
      globalLockScreenShortcutKey: ref(true),
      globalLogoutShortcutKey: ref(true),
      preferences: reactive({ widget: { lockScreen: true } }),
      preferencesButtonPosition: reactive({ userDropdown: true }),
    }),
  };
});

vi.mock('@mud/foundation', () => ({
  cn: (...values: unknown[]) =>
    values
      .filter((value): value is string => typeof value === 'string')
      .join(' '),
  isWindowsOs: () => true,
}));

vi.mock('@mud/ui/adapter', async () => {
  const { defineComponent, h } = await import('vue');
  return {
    VbenAvatar: defineComponent({
      setup(_props, { attrs }) {
        return () => h('img', { alt: attrs.alt, src: attrs.src });
      },
    }),
    VbenIcon: defineComponent({
      setup() {
        return () => h('span', { 'aria-hidden': 'true' });
      },
    }),
  };
});

vi.mock('@mud/ui/icons', async () => {
  const { defineComponent, h } = await import('vue');
  const createIcon = (name: string) =>
    defineComponent({
      setup() {
        return () => h('span', { 'aria-hidden': 'true', 'data-icon': name });
      },
    });
  return {
    LockKeyhole: createIcon('LockKeyhole'),
    LogOut: createIcon('LogOut'),
    Settings: createIcon('Settings'),
  };
});

vi.mock('@mud/ui/locales', () => ({
  useI18n: () => ({ t: (key: string) => key }),
}));

vi.mock('@mud/ui/popup', async () => {
  const { defineComponent, h } = await import('vue');
  const LockModal = defineComponent({
    setup() {
      return () => h('div', { 'data-lock-modal': 'true' });
    },
  });
  return {
    useVbenModal: () => [
      LockModal,
      { close: mocks.closeLockModal, open: mocks.openLockModal },
    ],
  };
});

vi.mock('../../../context', () => ({
  useShell: () => ({
    useAccessStore: () => ({ lockScreen: mocks.lockScreen }),
  }),
}));

vi.mock('../lock-screen', async () => {
  const { defineComponent, h } = await import('vue');
  return {
    LockScreenModal: defineComponent({
      setup() {
        return () => h('div', { 'data-lock-modal': 'true' });
      },
    }),
  };
});

vi.mock('../preferences', async () => {
  const { defineComponent, h } = await import('vue');
  return {
    Preferences: defineComponent({
      emits: ['clearPreferencesAndLogout'],
      setup(_props, { emit, expose }) {
        expose({ open: mocks.openPreferences });
        return () =>
          h(
            'button',
            {
              'data-action': 'clear-preferences',
              onClick: () => emit('clearPreferencesAndLogout'),
              type: 'button',
            },
            '清理偏好并登出',
          );
      },
    }),
  };
});

vi.mock('antdv-next', async () => {
  const { defineComponent, h } = await import('vue');
  const Dropdown = defineComponent({
    props: { open: Boolean },
    setup(props, { slots }) {
      return () =>
        h('div', { 'data-dropdown-open': String(props.open) }, [
          slots.default?.(),
          slots.popupRender?.(),
        ]);
    },
  });
  const Tag = defineComponent({
    setup(_props, { slots }) {
      return () => h('span', slots.default?.());
    },
  });
  return { Dropdown, Modal: { confirm: mocks.confirm }, Tag };
});

const apps: ReturnType<typeof createApp>[] = [];
const popupWindow = window as Window & {
  modal?: { confirm: typeof mocks.confirm };
};

function mountDropdown(props: Record<string, unknown> = {}) {
  const clearPreferencesAndLogout = vi.fn();
  const logout = vi.fn();
  const root = document.createElement('div');
  document.body.append(root);
  const app = createApp({
    setup() {
      return () =>
        h(UserDropdown, {
          ...props,
          onClearPreferencesAndLogout: clearPreferencesAndLogout,
          onLogout: logout,
        });
    },
  });
  app.mount(root);
  apps.push(app);
  return { clearPreferencesAndLogout, logout, root };
}

function findMenuText(root: HTMLElement, text: string) {
  const element = [...root.querySelectorAll('div')].find((candidate) =>
    [...candidate.childNodes].some(
      (node) =>
        node.nodeType === Node.TEXT_NODE && node.textContent?.trim() === text,
    ),
  );
  if (!element) throw new Error(`未渲染用户菜单项：${text}`);
  return element;
}

async function pressShortcut(code: 'KeyL' | 'KeyQ', key: 'l' | 'q') {
  const createEvent = (
    type: 'keydown' | 'keyup',
    eventCode: string,
    eventKey: string,
  ) => {
    const event = new KeyboardEvent(type, {
      altKey: true,
      code: eventCode,
      key: eventKey,
    });
    Object.defineProperty(event, 'getModifierState', {
      value: (modifier: string) => modifier === 'Alt',
    });
    return event;
  };
  window.dispatchEvent(createEvent('keydown', 'AltLeft', 'Alt'));
  window.dispatchEvent(createEvent('keydown', code, key));
  await nextTick();
  await nextTick();
  window.dispatchEvent(createEvent('keyup', code, key));
  window.dispatchEvent(createEvent('keyup', 'AltLeft', 'Alt'));
  await nextTick();
}

beforeEach(() => {
  vi.clearAllMocks();
  popupWindow.modal = { confirm: mocks.confirm };
});

afterEach(() => {
  for (const app of apps.splice(0)) app.unmount();
  delete popupWindow.modal;
  document.body.replaceChildren();
});

describe('UserDropdown', () => {
  it('logout 先弹确认，仅在确认后抛出 logout', async () => {
    const { logout, root } = mountDropdown();
    findMenuText(root, 'common.logout').click();
    await nextTick();

    expect(root.querySelector('[data-dropdown-open="false"]')).not.toBeNull();
    expect(mocks.confirm).toHaveBeenCalledTimes(1);
    expect(mocks.confirm).toHaveBeenCalledWith(
      expect.objectContaining({
        cancelText: 'common.cancel',
        centered: true,
        content: 'ui.widgets.logoutTip',
        okText: 'common.confirm',
        title: 'common.prompt',
      }),
    );
    expect(logout).not.toHaveBeenCalled();

    const options = mocks.confirm.mock.calls[0]?.[0] as { onOk: () => void };
    options.onOk();
    expect(logout).toHaveBeenCalledTimes(1);
  });

  it('偏好抽屉抛出 clearPreferencesAndLogout 时向上转发', async () => {
    const { clearPreferencesAndLogout, root } = mountDropdown();
    const button = root.querySelector<HTMLButtonElement>(
      '[data-action="clear-preferences"]',
    );
    if (!button) throw new Error('未渲染偏好抽屉');
    button.click();
    await nextTick();

    expect(clearPreferencesAndLogout).toHaveBeenCalledTimes(1);
  });

  it('点击偏好入口调用抽屉暴露的 open 方法', async () => {
    const { root } = mountDropdown();
    findMenuText(root, 'preferences.title').click();
    await nextTick();

    expect(mocks.openPreferences).toHaveBeenCalledTimes(1);
  });

  it('Alt+Q 触发登出确认，Alt+L 打开锁屏并展示快捷键提示', async () => {
    const { root } = mountDropdown();
    expect(root.textContent).toContain('Alt L');
    expect(root.textContent).toContain('Alt Q');

    await pressShortcut('KeyQ', 'q');
    expect(mocks.confirm).toHaveBeenCalledTimes(1);

    await pressShortcut('KeyL', 'l');
    expect(mocks.openLockModal).toHaveBeenCalledTimes(1);
  });

  it('关闭快捷键后不响应 Alt+Q/Alt+L，也不渲染提示', async () => {
    const { root } = mountDropdown({ enableShortcutKey: false });
    expect(root.textContent).not.toContain('Alt L');
    expect(root.textContent).not.toContain('Alt Q');

    await pressShortcut('KeyQ', 'q');
    await pressShortcut('KeyL', 'l');

    expect(mocks.confirm).not.toHaveBeenCalled();
    expect(mocks.openLockModal).not.toHaveBeenCalled();
  });
});
