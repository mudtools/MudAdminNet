import type { InjectionKey } from 'vue';

import type { PreferenceManager } from './preferences.js';

import { inject } from 'vue';

export const preferenceManagerKey: InjectionKey<PreferenceManager> = Symbol(
  'mud-preference-manager',
);

export function usePreferenceManager(): PreferenceManager {
  const manager = inject(preferenceManagerKey, null);
  if (!manager) {
    throw new Error('偏好管理器未由应用组合根提供');
  }
  return manager;
}
