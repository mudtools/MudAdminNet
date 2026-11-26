import type { DeviceDescriptor } from '@/types/mobile';

import { createPushTokenPayload } from '@/native/device';
import { describe, expect, it } from 'vitest';

const descriptor: DeviceDescriptor = {
  appVersion: '1.0.0',
  deviceId: '9007199254740993',
  deviceName: '测试手机',
  deviceType: 'app',
  osName: 'Android',
  osVersion: '15',
};

describe('设备推送令牌载荷', () => {
  it.each([
    ['Android', 'android'],
    ['iOS', 'ios'],
  ] as const)(
    '将 %s 设备映射为 %s 平台并保留字符串设备 ID',
    (osName, platform) => {
      const payload = createPushTokenPayload(
        { ...descriptor, osName },
        ' native-push-token ',
      );

      expect(payload).toEqual({
        appVersion: '1.0.0',
        deviceId: '9007199254740993',
        deviceName: '测试手机',
        osName,
        osVersion: '15',
        platform,
        pushToken: 'native-push-token',
      });
      expect(payload?.deviceId).toBe('9007199254740993');
      expect(descriptor).not.toHaveProperty('pushToken');
    },
  );

  it('空白令牌与不支持平台不生成上报载荷', () => {
    expect(createPushTokenPayload(descriptor, '   ')).toBeUndefined();
    expect(
      createPushTokenPayload({ ...descriptor, osName: 'Windows' }, 'token'),
    ).toBeUndefined();
  });
});
