import type { Preferences } from '@mud/core/preferences';

import {
  defineOverridesPreferences,
  PreferenceManager,
  usePreferences as useSharedPreferences,
} from '@mud/core';

export const preferencesManager = new PreferenceManager();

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
