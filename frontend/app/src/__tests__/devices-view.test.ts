import type { MobileApi } from '@/api/client';
import type { NetworkMonitor } from '@/composables/network';
import type { SessionController } from '@/session/controller';
import type { DeviceDescriptor, OnlineDevice } from '@/types/mobile';

import { createApp, nextTick } from 'vue';
import { createMemoryHistory, createRouter } from 'vue-router';

import {
  eventBusKey,
  mobileApiKey,
  networkKey,
  sessionKey,
} from '@/types/injection';
import { createAppEventBus } from '@/utils/event-bus';
import DevicesView from '@/views/devices/DevicesView.vue';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

const mobileUi = vi.hoisted(() => ({
  confirm: vi.fn(),
  showToast: vi.fn(),
}));
const nativeDevice = vi.hoisted(() => ({ descriptor: vi.fn() }));

vi.mock('@/adapters/mobile-ui', async (importOriginal) => {
  const actual = await importOriginal<typeof import('@/adapters/mobile-ui')>();
  return {
    ...actual,
    Dialog: { ...actual.Dialog, confirm: mobileUi.confirm },
    showToast: mobileUi.showToast,
  };
});

vi.mock('@/native/device', () => ({
  getDeviceDescriptor: nativeDevice.descriptor,
}));

const devices = vi.fn();
const revokeDevice = vi.fn();
const mounted: ReturnType<typeof createApp>[] = [];
const events = createAppEventBus();
let online = true;

const network = {
  get online() {
    return online;
  },
  source: 'h5',
  start: async () => undefined,
  stop: async () => undefined,
} satisfies NetworkMonitor;

const api = { devices, revokeDevice } as unknown as MobileApi;

const session = {
  currentTokenId: 'token-current',
  deviceId: 'device-current',
} as unknown as SessionController;

function device(overrides: Partial<OnlineDevice> = {}): OnlineDevice {
  return {
    browser: 'APP',
    clientKey: 'mud-app-2026',
    deptName: '研发部',
    deviceType: 'app',
    ipaddr: '10.0.0.1',
    loginLocation: '内网',
    loginTime: '2026-11-22T10:00:00Z',
    os: 'Android',
    tokenId: 'token-other',
    userName: '张三',
    ...overrides,
  };
}

const descriptor: DeviceDescriptor = {
  appVersion: '1.0.0',
  deviceId: 'device-current',
  deviceName: 'Pixel 8',
  deviceType: 'app',
  osName: 'Android',
  osVersion: '15',
};

function createTestRouter() {
  const stub = { render: () => null };
  return createRouter({
    history: createMemoryHistory(),
    routes: [
      { path: '/', name: 'home', component: stub },
      { path: '/devices', name: 'devices', component: stub },
    ],
  });
}

async function mountDevices() {
  const router = createTestRouter();
  await router.push('/devices');
  await router.isReady();
  const root = document.createElement('div');
  document.body.append(root);
  const app = createApp(DevicesView);
  app.use(router);
  app.provide(eventBusKey, events);
  app.provide(mobileApiKey, api);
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

function items(root: HTMLElement) {
  return [...root.querySelectorAll<HTMLElement>('.device-item')];
}

function removeButton(item: HTMLElement | undefined) {
  return item?.querySelector<HTMLButtonElement>('button') ?? null;
}

beforeEach(() => {
  online = true;
  mobileUi.confirm.mockReset();
  mobileUi.confirm.mockResolvedValue(undefined);
  mobileUi.showToast.mockClear();
  nativeDevice.descriptor.mockReset();
  nativeDevice.descriptor.mockResolvedValue(descriptor);
  devices.mockReset();
  devices.mockResolvedValue({ rows: [device()], total: 1 });
  revokeDevice.mockReset();
  revokeDevice.mockResolvedValue(undefined);
});

afterEach(() => {
  for (const app of mounted.splice(0)) app.unmount();
  document.body.replaceChildren();
});

describe('移动端登录设备', () => {
  it('服务端 isCurrent 优先于本地 deviceId 与 tokenId 判定', async () => {
    devices.mockResolvedValue({
      rows: [
        device({
          deviceId: 'device-current',
          isCurrent: false,
          tokenId: 't-a',
        }),
        device({ deviceId: 'device-other', isCurrent: true, tokenId: 't-b' }),
      ],
      total: 2,
    });
    const { root } = await mountDevices();
    await flush();

    const items = [...root.querySelectorAll('.device-item')];
    expect(items).toHaveLength(2);
    // 本地 deviceId 命中但服务端明确说不是当前设备：不能出现「当前」标记
    expect(items[0]?.textContent).not.toContain('当前');
    expect(removeButton(items[0] as HTMLElement)).not.toBeNull();
    expect(items[1]?.textContent).toContain('当前');
    expect(removeButton(items[1] as HTMLElement)).toBeNull();
  });

  it('旧服务端无 isCurrent 时按 deviceId 判定，deviceId 缺失再回退 tokenId', async () => {
    devices.mockResolvedValue({
      rows: [
        device({ deviceId: 'device-current', tokenId: 't-a' }),
        device({ deviceId: 'device-other', tokenId: 't-b' }),
        device({ deviceId: null, tokenId: 'token-current' }),
        device({ deviceId: null, tokenId: 't-d' }),
      ],
      total: 4,
    });
    const { root } = await mountDevices();
    await flush();

    const items = [...root.querySelectorAll('.device-item')];
    expect(items[0]?.textContent).toContain('当前');
    expect(removeButton(items[0] as HTMLElement)).toBeNull();
    expect(items[1]?.textContent).not.toContain('当前');
    expect(removeButton(items[1] as HTMLElement)).not.toBeNull();
    expect(items[2]?.textContent).toContain('当前');
    expect(removeButton(items[2] as HTMLElement)).toBeNull();
    expect(items[3]?.textContent).not.toContain('当前');
    expect(removeButton(items[3] as HTMLElement)).not.toBeNull();
  });

  it('当前设备不提供移除入口，避免把自己踢下线', async () => {
    devices.mockResolvedValue({
      rows: [device({ isCurrent: true, tokenId: 'token-current' })],
      total: 1,
    });
    const { root } = await mountDevices();
    await flush();

    expect(root.querySelector('.device-item button')).toBeNull();
    expect(root.textContent).toContain('当前设备不可撤销');
  });

  it('移除需二次确认，确认后调用接口并从列表剔除', async () => {
    devices.mockResolvedValue({
      rows: [
        device({ tokenId: 't-a', userName: '张三' }),
        device({ tokenId: 't-b', userName: '李四' }),
      ],
      total: 2,
    });
    const { root } = await mountDevices();
    await flush();

    removeButton(items(root)[1])?.click();
    await flush();

    expect(mobileUi.confirm).toHaveBeenCalledWith({
      message: '确定移除“李四”的登录状态吗？',
      title: '移除设备',
    });
    expect(revokeDevice).toHaveBeenCalledWith('t-b');
    expect(mobileUi.showToast).toHaveBeenCalledWith('设备已移除');
    expect(root.querySelectorAll('.device-item')).toHaveLength(1);
    expect(root.textContent).toContain('共 1 台');
  });

  it('取消确认不发起移除请求，也不改动列表', async () => {
    devices.mockResolvedValue({
      rows: [device({ tokenId: 't-a' }), device({ tokenId: 't-b' })],
      total: 2,
    });
    const { root } = await mountDevices();
    await flush();

    mobileUi.confirm.mockRejectedValue('cancel');
    removeButton(items(root)[0])?.click();
    await flush();

    expect(revokeDevice).not.toHaveBeenCalled();
    expect(mobileUi.showToast).not.toHaveBeenCalled();
    expect(root.querySelectorAll('.device-item')).toHaveLength(2);
  });

  it('移除接口失败给出可读提示并保留该设备', async () => {
    devices.mockResolvedValue({
      rows: [device({ tokenId: 't-a' }), device({ tokenId: 't-b' })],
      total: 2,
    });
    revokeDevice.mockRejectedValue(new Error('boom'));
    const { root } = await mountDevices();
    await flush();

    removeButton(items(root)[0])?.click();
    await flush();

    expect(revokeDevice).toHaveBeenCalledWith('t-a');
    expect(mobileUi.showToast).toHaveBeenCalledWith('操作失败，请稍后重试。');
    expect(root.querySelectorAll('.device-item')).toHaveLength(2);
  });

  it('离线时不请求设备列表，只展示离线错误态', async () => {
    online = false;
    const { root } = await mountDevices();
    await flush();

    expect(devices).not.toHaveBeenCalled();
    expect(root.textContent).toContain('网络已断开，无法加载设备列表。');
    expect(root.querySelector('.mud-error-state')).not.toBeNull();
  });
});
