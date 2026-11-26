import { registerNativePush } from '@/native/push';
import { createAppEventBus } from '@/utils/event-bus';
import { beforeEach, describe, expect, it, vi } from 'vitest';

const native = vi.hoisted(() => ({
  addListener: vi.fn(),
  checkPermissions: vi.fn(),
  register: vi.fn(),
  requestPermissions: vi.fn(),
  unregister: vi.fn(),
}));

const capacitor = vi.hoisted(() => ({
  isNativePlatform: vi.fn(),
  isPluginAvailable: vi.fn(),
}));

vi.mock('@capacitor/core', () => ({
  Capacitor: capacitor,
}));

vi.mock('@capacitor/push-notifications', () => ({
  PushNotifications: native,
}));

describe('原生推送注册生命周期', () => {
  beforeEach(() => {
    vi.clearAllMocks();
    capacitor.isNativePlatform.mockReturnValue(true);
    capacitor.isPluginAvailable.mockReturnValue(true);
    native.checkPermissions.mockResolvedValue({ receive: 'granted' });
    native.requestPermissions.mockResolvedValue({ receive: 'granted' });
    native.register.mockResolvedValue(undefined);
    native.unregister.mockResolvedValue(undefined);
    native.addListener.mockImplementation(async (_name: string) => ({
      remove: vi.fn(async () => undefined),
    }));
  });

  it('先挂载 registration 监听器再注册，退出时注销 token 并移除监听', async () => {
    const order: string[] = [];
    native.addListener.mockImplementation(async (name: string) => {
      order.push(`listen:${name}`);
      return {
        remove: vi.fn(async () => {
          order.push(`remove:${name}`);
        }),
      };
    });
    native.register.mockImplementation(async () => {
      order.push('register');
    });
    native.unregister.mockImplementation(async () => {
      order.push('unregister');
    });
    const eventBus = createAppEventBus();
    const controller = await registerNativePush({
      eventBus,
      notify: vi.fn(),
    });

    await controller.retry();

    expect(order.slice(0, 4)).toEqual([
      'listen:registration',
      'listen:pushNotificationReceived',
      'listen:pushNotificationActionPerformed',
      'register',
    ]);

    await controller.destroy();

    expect(order.indexOf('unregister')).toBeGreaterThan(
      order.indexOf('register'),
    );
    expect(order.filter((item) => item.startsWith('remove:'))).toHaveLength(3);
  });

  it.each([
    ['Web 环境', false, true],
    ['原生插件缺失', true, false],
  ])('%s 明确降级为站内信且不调用原生插件', async (_name, isNative, plugin) => {
    capacitor.isNativePlatform.mockReturnValue(isNative);
    capacitor.isPluginAvailable.mockReturnValue(plugin);
    const notify = vi.fn();

    const controller = await registerNativePush({
      eventBus: createAppEventBus(),
      notify,
    });
    await controller.retry();
    await controller.destroy();

    expect(notify).toHaveBeenCalledWith({
      message: '当前环境不支持原生推送，将仅使用站内信。',
      type: 'text',
    });
    expect(native.addListener).not.toHaveBeenCalled();
    expect(native.checkPermissions).not.toHaveBeenCalled();
    expect(native.register).not.toHaveBeenCalled();
    expect(native.unregister).not.toHaveBeenCalled();
  });

  it('监听器部分安装失败后重试不会重复添加已成功监听器', async () => {
    const removeRegistration = vi.fn(async () => undefined);
    let receiveFailed = false;
    native.addListener.mockImplementation(async (name: string) => {
      if (name === 'pushNotificationReceived' && !receiveFailed) {
        receiveFailed = true;
        throw new Error('监听器安装失败');
      }
      return {
        remove: name === 'registration' ? removeRegistration : vi.fn(),
      };
    });
    const controller = await registerNativePush({
      eventBus: createAppEventBus(),
      notify: vi.fn(),
    });

    await controller.retry();
    await controller.retry();

    const names = native.addListener.mock.calls.map(([name]) => name);
    expect(names.filter((name) => name === 'registration')).toHaveLength(1);
    expect(
      names.filter((name) => name === 'pushNotificationReceived'),
    ).toHaveLength(2);
    expect(
      names.filter((name) => name === 'pushNotificationActionPerformed'),
    ).toHaveLength(1);
    await controller.destroy();
    expect(removeRegistration).toHaveBeenCalledTimes(1);
  });

  it('registration 事件将原生令牌接入 push:token 总线', async () => {
    let onRegistration: ((token: { value: string }) => void) | undefined;
    native.addListener.mockImplementation(
      async (name: string, listener: unknown) => {
        if (name === 'registration') {
          onRegistration = listener as (token: { value: string }) => void;
        }
        return { remove: vi.fn() };
      },
    );
    const eventBus = createAppEventBus();
    const onToken = vi.fn();
    eventBus.on('push:token', onToken);
    const controller = await registerNativePush({ eventBus, notify: vi.fn() });

    await controller.retry();
    onRegistration?.({ value: ' native-push-token ' });

    expect(onToken).toHaveBeenCalledWith('native-push-token');
    await controller.destroy();
  });

  it('权限拒绝时明确仅使用站内信且不调用注册', async () => {
    native.checkPermissions.mockResolvedValue({ receive: 'denied' });
    native.requestPermissions.mockResolvedValue({ receive: 'denied' });
    const notify = vi.fn();
    const controller = await registerNativePush({
      eventBus: createAppEventBus(),
      notify,
    });

    await controller.retry();

    expect(native.register).not.toHaveBeenCalled();
    expect(notify).toHaveBeenCalledWith({
      message: '通知权限未开启，移动端将仅使用站内信。',
      type: 'text',
    });
    await controller.destroy();
    expect(native.unregister).not.toHaveBeenCalled();
  });

  it('注册失败提供可见重试提示', async () => {
    native.register.mockRejectedValue(new Error('插件不可用'));
    const notify = vi.fn();
    const controller = await registerNativePush({
      eventBus: createAppEventBus(),
      notify,
    });

    await controller.retry();

    expect(notify).toHaveBeenCalledWith({
      message: '原生推送注册失败，请在“我的”页面重试；站内信仍可使用。',
      type: 'fail',
    });
    await controller.destroy();
  });
});
