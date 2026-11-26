import { BIZ_NAMESPACE } from './config';

const DEVICE_ID_KEY = `${BIZ_NAMESPACE}:device-id`;

function randomId() {
  const bytes = new Uint8Array(16);
  crypto.getRandomValues(bytes);
  return Array.from(bytes, (value) => value.toString(16).padStart(2, '0')).join(
    '',
  );
}

/** 设备标识独立存储；只用于登录、票据与设备审计，不承载权限。 */
export function getDeviceId() {
  const cached = localStorage.getItem(DEVICE_ID_KEY);
  if (cached) {
    return cached;
  }

  const value =
    typeof crypto.randomUUID === 'function'
      ? crypto.randomUUID()
      : randomId();
  localStorage.setItem(DEVICE_ID_KEY, value);
  return value;
}
