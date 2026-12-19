import type { DeviceDescriptor, PushTokenPayload } from '@/types/mobile';

import { $t as t } from '@/locales';
import { App } from '@capacitor/app';
import { Capacitor } from '@capacitor/core';
import { Device } from '@capacitor/device';

export function browserDeviceDescriptor(
  deviceId: string,
  appVersion: string,
): DeviceDescriptor {
  const agent = typeof navigator === 'undefined' ? '' : navigator.userAgent;
  const osName = /Android/i.test(agent)
    ? 'Android'
    : /iPhone|iPad|iOS/i.test(agent)
      ? 'iOS'
      : /Windows/i.test(agent)
        ? 'Windows'
        : /Mac OS/i.test(agent)
          ? 'macOS'
          : 'Browser';
  return {
    appVersion,
    deviceId,
    deviceName:
      osName === 'Browser'
        ? t('pages.app.runtime.device.mobileBrowser')
        : t('pages.app.runtime.device.browserWithOs', { os: osName }),
    deviceType: 'app',
    osName,
    osVersion: 'unknown',
  };
}

export function createPushTokenPayload(
  descriptor: DeviceDescriptor,
  pushToken: string,
): PushTokenPayload | undefined {
  const token = pushToken.trim();
  const platform = descriptor.osName.trim().toLowerCase();
  if (!token || (platform !== 'android' && platform !== 'ios')) return;

  return {
    appVersion: descriptor.appVersion,
    deviceId: descriptor.deviceId,
    deviceName: descriptor.deviceName,
    osName: descriptor.osName,
    osVersion: descriptor.osVersion,
    platform,
    pushToken: token,
  };
}

export async function getDeviceDescriptor(
  deviceId: string,
  appVersion: string,
): Promise<DeviceDescriptor> {
  if (!Capacitor.isNativePlatform()) {
    return browserDeviceDescriptor(deviceId, appVersion);
  }
  const [device, app] = await Promise.all([Device.getInfo(), App.getInfo()]);
  return {
    appVersion: app.version || appVersion,
    deviceId,
    deviceName:
      device.model ||
      device.manufacturer ||
      t('pages.app.runtime.device.mobileDevice'),
    deviceType: 'app',
    osName: device.operatingSystem,
    osVersion: device.osVersion,
  };
}
