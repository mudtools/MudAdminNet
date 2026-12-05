import { PreferenceManager } from '@mud/core/preferences';

let manager: PreferenceManager | undefined;

/**
 * 主题偏好单例。
 *
 * PreferenceManager 内部会挂系统主题监听且没有解绑入口，整个应用生命周期只允许创建一次，
 * 重复创建会累积监听器并在暗色/浅色切换时互相覆盖。
 */
export function getPreferenceManager() {
  manager ??= new PreferenceManager();
  return manager;
}

/** 初始化主题偏好；必须在应用挂载前完成，避免首屏主题闪烁。 */
export async function initAppPreferences(namespace: string) {
  const instance = getPreferenceManager();
  await instance.initPreferences({ namespace });
  return instance;
}
