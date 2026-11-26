import type { Preferences } from '@mud/core/preferences';

import {
  defineOverridesPreferences,
  LocalStorageDriver,
  PreferenceManager,
  usePreferences as useSharedPreferences,
} from '@mud/core';

export const preferencesManager = new PreferenceManager(
  new LocalStorageDriver(),
);

export const {
  clearCache,
  initPreferences,
  resetPreferences,
  updatePreferences,
} = preferencesManager;

export const preferences: Preferences = preferencesManager.getPreferences();

export function usePreferences() {
  return useSharedPreferences(preferencesManager);
}

export { defineOverridesPreferences };
export type * from '@mud/core/preferences';
