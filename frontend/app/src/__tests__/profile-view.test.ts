import type { NetworkMonitor } from '@/composables/network';
import type { SessionController } from '@/session/controller';

import { createApp, nextTick } from 'vue';
import { createMemoryHistory, createRouter } from 'vue-router';

import { destroyAppLocale, initAppLocale } from '@/composables/use-locale';
import {
  destroyAppTheme,
  initAppTheme,
  THEME_PRESETS,
} from '@/composables/use-theme';
import { i18n, $t as t } from '@/locales';
import { eventBusKey, networkKey, sessionKey } from '@/types/injection';
import { createAppEventBus } from '@/utils/event-bus';
import ProfileView from '@/views/profile/ProfileView.vue';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

const mobileUi = vi.hoisted(() => ({ alert: vi.fn(), confirm: vi.fn() }));
const preferences = vi.hoisted(() => ({ current: null as unknown }));

vi.mock('@/adapters/mobile-ui', async (importOriginal) => {
  const actual = await importOriginal<typeof import('@/adapters/mobile-ui')>();
  return {
    ...actual,
    Dialog: {
      ...actual.Dialog,
      alert: mobileUi.alert,
      confirm: mobileUi.confirm,
    },
  };
});

/** 主题偏好管理器替身：只需要 getPreferences / updatePreferences 两个契约面。 */
vi.mock('@/core/preferences', async () => {
  const { reactive } = await import('vue');
  const state = reactive({
    app: { locale: 'zh-CN' as string },
    theme: { colorPrimary: '#000000', mode: 'auto' as string },
  });
  const manager = {
    getPreferences: () => state,
    initPreferences: async () => manager,
    updatePreferences: (updates: {
      app?: Record<string, unknown>;
      theme?: Record<string, unknown>;
    }) => {
      Object.assign(state.app, updates.app ?? {});
      Object.assign(state.theme, updates.theme ?? {});
    },
  };
  preferences.current = state;
  return {
    getPreferenceManager: () => manager,
    initAppPreferences: async () => manager,
  };
});

const logout = vi.fn();
const mounted: ReturnType<typeof createApp>[] = [];
const events = createAppEventBus();
let source: 'h5' | 'native' = 'h5';

const network = {
  get online() {
    return true;
  },
  get source() {
    return source;
  },
  start: async () => undefined,
  stop: async () => undefined,
} satisfies NetworkMonitor;

const session = {
  authenticated: true,
  logout,
  userInfo: {
    deptName: '研发部',
    email: 'zhangsan@example.com',
    permissions: [],
    phoneNumber: '13800000000',
    realName: '张三',
    roles: ['admin'],
    userId: '1',
    username: 'zhangsan',
  },
} as unknown as SessionController;

function createTestRouter() {
  const stub = { render: () => null };
  return createRouter({
    history: createMemoryHistory(),
    routes: [
      { path: '/', name: 'home', component: stub },
      { path: '/profile', name: 'profile', component: stub },
      { path: '/devices', name: 'devices', component: stub },
    ],
  });
}

async function mountProfile() {
  const router = createTestRouter();
  await router.push('/profile');
  await router.isReady();
  const root = document.createElement('div');
  document.body.append(root);
  const app = createApp(ProfileView);
  app.use(router);
  app.use(i18n);
  app.provide(eventBusKey, events);
  app.provide(networkKey, network);
  app.provide(sessionKey, session);
  app.mount(root);
  mounted.push(app);
  return { root, router };
}

async function flush() {
  for (let index = 0; index < 3; index += 1) {
    await new Promise((resolve) => setTimeout(resolve, 0));
    await nextTick();
  }
}

function segmented(root: HTMLElement, label: string) {
  const button = [...root.querySelectorAll('.mud-segmented__item')].find(
    (item) => item.textContent?.trim() === label,
  );
  if (!button) throw new Error(`未找到分段项：${label}`);
  return button as HTMLButtonElement;
}

function swatches(root: HTMLElement) {
  return [...root.querySelectorAll<HTMLButtonElement>('.swatches__item')];
}

beforeEach(async () => {
  source = 'h5';
  logout.mockReset();
  logout.mockResolvedValue(undefined);
  mobileUi.confirm.mockReset();
  mobileUi.confirm.mockResolvedValue(undefined);
  mobileUi.alert.mockReset();
  mobileUi.alert.mockResolvedValue(undefined);
  const state = preferences.current as {
    app: { locale: string };
    theme: { colorPrimary: string; mode: string };
  };
  state.app.locale = 'zh-CN';
  state.theme.colorPrimary = THEME_PRESETS[0]?.color ?? '#1677ff';
  state.theme.mode = 'auto';
  await initAppTheme('profile-view-test');
});

afterEach(() => {
  for (const app of mounted.splice(0)) app.unmount();
  document.body.replaceChildren();
  destroyAppTheme();
  destroyAppLocale();
});

describe('移动端我的页面', () => {
  it('皮肤色以 radiogroup 语义暴露 8 个预设且只选中一个', async () => {
    const { root } = await mountProfile();
    await flush();

    const group = root.querySelector('.swatches');
    expect(group?.getAttribute('role')).toBe('radiogroup');
    expect(group?.getAttribute('aria-label')).toBe('主题色');

    const items = swatches(root);
    expect(items).toHaveLength(8);
    expect(items.every((item) => item.getAttribute('role') === 'radio')).toBe(
      true,
    );
    expect(items[0]?.getAttribute('aria-label')).toBe(
      `主题色：${t(THEME_PRESETS[0]?.nameKey ?? '')}`,
    );
    expect(items.map((item) => item.getAttribute('aria-checked'))).toEqual([
      'true',
      'false',
      'false',
      'false',
      'false',
      'false',
      'false',
      'false',
    ]);
  });

  it('点击皮肤色后选中态与文案同步，并写回偏好', async () => {
    const { root } = await mountProfile();
    await flush();

    swatches(root)[3]?.click();
    await flush();

    const items = swatches(root);
    expect(items[0]?.getAttribute('aria-checked')).toBe('false');
    expect(items[3]?.getAttribute('aria-checked')).toBe('true');
    expect(items[3]?.classList.contains('is-active')).toBe(true);
    expect(root.textContent).toContain(
      `主题色 · ${t(THEME_PRESETS[3]?.nameKey ?? '')}`,
    );
    expect(
      (preferences.current as { theme: { colorPrimary: string } }).theme
        .colorPrimary,
    ).toBe(THEME_PRESETS[3]?.color);
  });

  it('明暗三态切换会落地到文档根节点并更新提示文案', async () => {
    const { root } = await mountProfile();
    await flush();
    expect(root.textContent).toContain('当前为浅色界面');

    segmented(root, '深色').click();
    await flush();
    expect(document.documentElement.classList.contains('dark')).toBe(true);
    expect(document.documentElement.classList.contains('van-theme-dark')).toBe(
      true,
    );
    expect(root.textContent).toContain('当前为深色界面');

    segmented(root, '浅色').click();
    await flush();
    expect(document.documentElement.classList.contains('dark')).toBe(false);
    expect(root.textContent).toContain('当前为浅色界面');

    segmented(root, '跟随系统').click();
    await flush();
    expect(
      (preferences.current as { theme: { mode: string } }).theme.mode,
    ).toBe('auto');
    expect(segmented(root, '跟随系统').getAttribute('aria-selected')).toBe(
      'true',
    );
  });

  it('退出登录需二次确认，确认后才调用会话登出', async () => {
    const { root } = await mountProfile();
    await flush();

    const button = [...root.querySelectorAll('button')].find(
      (item) => item.textContent?.trim() === '退出登录',
    );
    button?.click();
    await flush();

    expect(mobileUi.confirm).toHaveBeenCalledWith({
      message: '确定退出当前移动端账号吗？',
      title: '退出登录',
    });
    expect(logout).toHaveBeenCalledTimes(1);
  });

  it('取消确认不触发登出', async () => {
    mobileUi.confirm.mockRejectedValue('cancel');
    const { root } = await mountProfile();
    await flush();

    [...root.querySelectorAll('button')]
      .find((item) => item.textContent?.trim() === '退出登录')
      ?.click();
    await flush();

    expect(logout).not.toHaveBeenCalled();
    expect(mobileUi.alert).not.toHaveBeenCalled();
  });

  it('登出失败时给出可读弹窗提示', async () => {
    logout.mockRejectedValue(new Error('boom'));
    const { root } = await mountProfile();
    await flush();

    [...root.querySelectorAll('button')]
      .find((item) => item.textContent?.trim() === '退出登录')
      ?.click();
    await flush();

    expect(mobileUi.alert).toHaveBeenCalledWith({
      message: '操作失败，请稍后重试。',
    });
  });

  it('确认框打开期间重复点击只发起一次登出', async () => {
    let resolveConfirm: (() => void) | undefined;
    mobileUi.confirm.mockReturnValue(
      new Promise<void>((resolve) => {
        resolveConfirm = resolve;
      }),
    );
    const { root } = await mountProfile();
    await flush();

    const button = [...root.querySelectorAll('button')].find(
      (item) => item.textContent?.trim() === '退出登录',
    );
    button?.click();
    button?.click();
    await nextTick();

    expect(mobileUi.confirm).toHaveBeenCalledTimes(1);
    resolveConfirm?.();
    await flush();
    expect(logout).toHaveBeenCalledTimes(1);
  });

  it('原生端在「关于」弹层展示推送重注册入口并发出 push:retry 事件', async () => {
    source = 'native';
    const { root } = await mountProfile();
    await flush();

    const about = [...root.querySelectorAll('.mud-list-item')].find(
      (item) =>
        item.querySelector('.mud-list-item__title')?.textContent?.trim() ===
        '关于',
    );
    expect(about).toBeTruthy();
    about?.dispatchEvent(new MouseEvent('click', { bubbles: true }));
    await flush();

    const retry = [...root.querySelectorAll('button')].find(
      (item) => item.textContent?.trim() === '重新注册原生推送',
    );
    expect(retry).toBeTruthy();

    const received: unknown[] = [];
    const remove = events.on('push:retry', (payload) => received.push(payload));
    retry?.click();
    await flush();
    remove();

    expect(received).toHaveLength(1);
    expect(root.textContent).toContain('APP');
    expect(root.textContent).toContain('原生推送');
  });

  it('切换语言会写回偏好，并把文档与 i18n 切到目标语言', async () => {
    await initAppLocale();
    const { root } = await mountProfile();
    await flush();

    segmented(root, 'English').click();

    await vi.waitFor(
      () => {
        expect(i18n.global.locale.value).toBe('en-US');
      },
      { timeout: 5000 },
    );
    expect(
      (preferences.current as { app: { locale: string } }).app.locale,
    ).toBe('en-US');
    expect(document.documentElement.getAttribute('lang')).toBe('en-US');
    expect(segmented(root, 'English').getAttribute('aria-selected')).toBe(
      'true',
    );
  });
});
