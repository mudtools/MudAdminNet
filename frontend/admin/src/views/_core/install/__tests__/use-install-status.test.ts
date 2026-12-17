import type { InstallStatusHooks } from '../composables/use-install-status';

import { mount } from '@vue/test-utils';
import { defineComponent, h } from 'vue';

import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

import { useInstallStatus } from '../composables/use-install-status';

const api = vi.hoisted(() => ({
  downloadInstallFile: vi.fn(),
  getInstallStatusApi: vi.fn(),
  precheckInstallApi: vi.fn(),
  verifyInstallTokenApi: vi.fn(),
}));

const guard = vi.hoisted(() => ({
  invalidateInstallStatusCache: vi.fn(),
}));

vi.mock('@/api/install', () => ({
  downloadInstallFile: (...args: unknown[]) => api.downloadInstallFile(...args),
  getInstallStatusApi: (...args: unknown[]) => api.getInstallStatusApi(...args),
  precheckInstallApi: (...args: unknown[]) => api.precheckInstallApi(...args),
  verifyInstallTokenApi: (...args: unknown[]) =>
    api.verifyInstallTokenApi(...args),
}));

vi.mock('@/router/guard', () => ({
  invalidateInstallStatusCache: (...args: unknown[]) =>
    guard.invalidateInstallStatusCache(...args),
}));

vi.mock('@mud/foundation', () => ({ LOGIN_PATH: '/login' }));

const t = (key: string, params?: Record<string, unknown>) =>
  key === 'pages.core.install.execute.clockSkew'
    ? `偏差 ${String(params?.minutes)} 分钟`
    : key;

function statusResponse(overrides: Record<string, unknown> = {}) {
  return {
    configWritable: true,
    currentConfigAvailable: false,
    locked: false,
    mode: 'single',
    requiresRestart: false,
    status: 'notInstalled',
    steps: [],
    tokenRequired: false,
    tokenVerified: false,
    ...overrides,
  };
}

let routerReplace: ReturnType<typeof vi.fn>;

/** 在真实组件实例中调用，保证 onBeforeUnmount 正常注册 */
function mountStatus(hooks: InstallStatusHooks) {
  let instance: ReturnType<typeof useInstallStatus> | undefined;
  const router = { replace: vi.fn() };
  routerReplace = router.replace;
  const host = defineComponent({
    setup() {
      instance = useInstallStatus(hooks, router as any, t);
      return () => h('div');
    },
  });
  mount(host);
  return instance as ReturnType<typeof useInstallStatus>;
}

describe('use-install-status', () => {
  beforeEach(() => {
    vi.clearAllMocks();
    vi.useFakeTimers();
    vi.setSystemTime(new Date('2026-01-01T00:00:00Z'));
    (window as any).message = {
      error: vi.fn(),
      success: vi.fn(),
      warning: vi.fn(),
    };
  });

  afterEach(() => {
    vi.useRealTimers();
  });

  it('首轮加载在有部署配置时复用连接并回填表单', async () => {
    api.getInstallStatusApi.mockResolvedValue(
      statusResponse({
        currentConfig: {
          databaseHost: 'db.internal',
          databaseName: 'mud',
          databasePort: 5432,
          redisHost: 'redis.internal',
          redisPort: 6380,
        },
        currentConfigAvailable: true,
      }),
    );
    const hooks: InstallStatusHooks = {
      applyConnection: vi.fn(),
      getDatabaseProvider: () => 'postgresql',
      jumpToStep: vi.fn(),
    };
    const status = mountStatus(hooks);

    await status.loadStatus(true);

    expect(status.connectionSource.value).toBe('current');
    expect(hooks.applyConnection).toHaveBeenCalledWith(
      expect.objectContaining({ databaseHost: 'db.internal' }),
    );
    expect(status.useCurrentConfig.value).toBe(true);
    expect(status.fieldsLocked.value).toBe(true);
    expect(status.pgVectorSupported.value).toBe(true);
  });

  it('托管模式直接锁定字段且不使用部署配置', async () => {
    api.getInstallStatusApi.mockResolvedValue(
      statusResponse({
        currentConfigAvailable: true,
        mode: 'managed',
      }),
    );
    const status = mountStatus({});
    await status.loadStatus(true);

    expect(status.managed.value).toBe(true);
    expect(status.useCurrentConfig.value).toBe(false);
    expect(status.fieldsLocked.value).toBe(true);
  });

  it('安装中跳执行步并启动轮询，完成后停止', async () => {
    api.getInstallStatusApi
      .mockResolvedValueOnce(statusResponse({ status: 'installing' }))
      .mockResolvedValue(statusResponse({ status: 'installed' }));
    const hooks: InstallStatusHooks = { jumpToStep: vi.fn() };
    const status = mountStatus(hooks);
    await status.loadStatus(true);

    expect(hooks.jumpToStep).toHaveBeenCalledWith(4);
    expect(status.installing.value).toBe(true);

    await vi.advanceTimersByTimeAsync(2000);
    expect(api.getInstallStatusApi).toHaveBeenCalledTimes(2);
    expect(status.installed.value).toBe(true);

    await vi.advanceTimersByTimeAsync(4000);
    expect(api.getInstallStatusApi).toHaveBeenCalledTimes(2);
  });

  it('安装失败首轮回到第一步，非首轮留在执行步', async () => {
    api.getInstallStatusApi.mockResolvedValue(
      statusResponse({ status: 'failed' }),
    );
    const hooks: InstallStatusHooks = { jumpToStep: vi.fn() };
    const status = mountStatus(hooks);
    await status.loadStatus(true);
    expect(hooks.jumpToStep).toHaveBeenLastCalledWith(0);

    await status.loadStatus();
    expect(hooks.jumpToStep).toHaveBeenLastCalledWith(4);
  });

  it('预检时间偏差仅在超过 5 分钟时告警', () => {
    const status = mountStatus({});
    const base = {
      configWritable: true,
      items: [],
      mode: 'single' as const,
      tokenRequired: false,
      tokenVerified: false,
    };

    const ok = status.decoratePrecheck({
      ...base,
      serverTime: '2026-01-01T00:01:00Z',
    });
    expect(ok.items.at(-1)?.level).toBe('pass');

    const skewed = status.decoratePrecheck({
      ...base,
      serverTime: '2026-01-01T00:30:00Z',
    });
    expect(skewed.items.at(-1)?.level).toBe('warn');
    expect(skewed.items.at(-1)?.message).toContain('30');
  });

  it('令牌为空时提示且不请求；提交成功关闭门禁并重载状态与预检', async () => {
    api.getInstallStatusApi.mockResolvedValue(statusResponse());
    api.precheckInstallApi.mockResolvedValue({
      configWritable: true,
      items: [],
      mode: 'single',
      serverTime: '2026-01-01T00:00:00Z',
      tokenRequired: false,
      tokenVerified: true,
    });
    api.verifyInstallTokenApi.mockResolvedValue(undefined);
    const status = mountStatus({});

    await status.submitToken();
    expect(window.message.warning).toHaveBeenCalledWith(
      'pages.core.install.token.empty',
    );
    expect(api.verifyInstallTokenApi).not.toHaveBeenCalled();

    status.tokenInput.value = 'token';
    await status.submitToken();
    expect(api.verifyInstallTokenApi).toHaveBeenCalledWith('token');
    expect(status.tokenChecking.value).toBe(false);
    expect(api.getInstallStatusApi).toHaveBeenCalled();
    expect(api.precheckInstallApi).toHaveBeenCalled();
  });

  it('登录跳转前清路由守卫缓存', () => {
    const status = mountStatus({});
    status.goLogin();
    expect(guard.invalidateInstallStatusCache).toHaveBeenCalled();
    expect(routerReplace).toHaveBeenCalledWith('/login');
  });

  it('下载失败时提示错误文案', async () => {
    api.downloadInstallFile.mockRejectedValue(new Error('下载失败'));
    const status = mountStatus({});
    await status.download('logs');
    expect(window.message.error).toHaveBeenCalledWith('下载失败');
    expect(status.downloading.value).toBe(false);
  });
});
