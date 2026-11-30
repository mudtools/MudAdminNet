import type { PreferenceManager } from '@mud/core/preferences';

let preferenceManager: PreferenceManager | undefined;

/**
 * grid 入口为按需加载，模块求值时不在组件上下文中，无法使用 inject。
 * 由应用组合根在挂载前注入偏好管理器。
 */
export function setVxePreferenceManager(manager: PreferenceManager) {
  preferenceManager = manager;
}

export function getVxePreferenceManager(): PreferenceManager {
  if (!preferenceManager) {
    throw new Error('vxe 表格偏好管理器未由应用组合根注入');
  }
  return preferenceManager;
}
