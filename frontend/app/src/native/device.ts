import type { DeviceDescriptor, PushTokenPayload } from '@/types/mobile';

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
    deviceName: osName === 'Browser' ? '移动浏览器' : `${osName} 浏览器`,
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
    deviceName: device.model || device.manufacturer || '移动设备',
    deviceType: 'app',
    osName: device.operatingSystem,
    osVersion: device.osVersion,
  };
}
