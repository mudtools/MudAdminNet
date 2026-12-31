import type { PreferencePatch, Preferences } from '@mud/core/preferences';

import type { WritableComputedRef } from 'vue';

import { computed } from 'vue';

export type UpdatePreferences = (patch: PreferencePatch) => void;

/**
 * 基于偏好对象与写回函数生成字段级双向绑定。
 *
 * 抽屉与偏好面板统一走这里读写偏好，避免再通过反射 props / 动态事件名传递几十个字段。
 */
export function createPreferenceBinder(
  preferences: Preferences,
  updatePreferences: UpdatePreferences,
) {
  return function bindPreference<
    TSection extends keyof Preferences,
    TKey extends keyof Preferences[TSection],
  >(
    section: TSection,
    key: TKey,
  ): WritableComputedRef<Preferences[TSection][TKey]> {
    return computed<Preferences[TSection][TKey]>({
      get: () => preferences[section][key],
      set: (value) => {
        updatePreferences({
          [section]: { [key]: value },
        } as PreferencePatch);
      },
    });
  };
}
