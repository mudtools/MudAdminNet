/**
 * 本机登录相关存储键的唯一构造函数。
 *
 * 三端统一为 `mud:${clientId}:<用途>`，避免各端各写一套模板字符串后漂移。
 * 设备标识的「取或创建」见 `resolveDeviceId`。
 */
export function buildDeviceIdStorageKey(clientId: string): string {
  return `mud:${clientId}:device-id`;
}

/** 「记住账号」存储键：三端统一按 clientId 隔离，不再使用域名等环境相关后缀。 */
export function buildRememberUsernameStorageKey(clientId: string): string {
  return `mud:${clientId}:remember-username`;
}

/** 设备标识读写所需的最小存储能力（浏览器 `localStorage` 即可满足）。 */
export interface DeviceIdStorage {
  getItem: (key: string) => null | string;
  setItem: (key: string, value: string) => void;
}

/** 设备标识生成算法：随机 UUID，老环境缺 `crypto.randomUUID` 时退回随机字节十六进制。 */
function createDeviceIdValue(): string {
  const suffix =
    typeof crypto !== 'undefined' && typeof crypto.randomUUID === 'function'
      ? crypto.randomUUID()
      : Array.from(crypto.getRandomValues(new Uint8Array(16)), (byte) =>
          byte.toString(16).padStart(2, '0'),
        ).join('');
  return `pc-${suffix}`;
}

/**
 * 读取或创建设备标识：已有值直接复用（跨标签页、跨登录保持一致），
 * 缺失时按 `createId` 生成并写回，避免每次登录都换新设备。
 */
export function resolveDeviceId(
  storage: DeviceIdStorage,
  clientId: string,
  createId: () => string = createDeviceIdValue,
): string {
  const key = buildDeviceIdStorageKey(clientId);
  const cached = storage.getItem(key);
  if (cached) {
    return cached;
  }
  const value = createId();
  storage.setItem(key, value);
  return value;
}
