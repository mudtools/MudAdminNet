import type { PreferenceManager } from '@mud/core/preferences';

let preferenceManager: PreferenceManager | undefined;
const listeners = new Set<(manager: PreferenceManager) => void>();

/**
 * grid 入口为按需加载，模块求值时不在组件上下文中，无法使用 inject。
 * 由应用组合根在挂载前注入偏好管理器。
 */
export function setVxePreferenceManager(manager: PreferenceManager) {
  preferenceManager = manager;
  for (const listener of listeners) {
    listener(manager);
  }
  listeners.clear();
}

/** 偏好管理器可能在 grid 模块求值之后才注入，订阅注入完成事件。 */
export function onVxePreferenceManager(
  listener: (manager: PreferenceManager) => void,
) {
  if (preferenceManager) {
    listener(preferenceManager);
    return;
  }
  listeners.add(listener);
}

export function getVxePreferenceManager(): PreferenceManager {
  if (!preferenceManager) {
    throw new Error('vxe 表格偏好管理器未由应用组合根注入');
  }
  return preferenceManager;
}
