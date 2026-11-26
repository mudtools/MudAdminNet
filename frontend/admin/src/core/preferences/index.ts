import type { Preferences } from '@mud/core/preferences';

import {
  defineOverridesPreferences,
  definePreferencesExtension,
  PreferenceManager,
  usePreferences as useSharedPreferences,
} from '@mud/core/preferences';

const preferencesManager = new PreferenceManager();

export { defineOverridesPreferences, definePreferencesExtension };

export const {
  clearCache,
  getCustomPreferences,
  getInitialCustomPreferences,
  getPreferences,
  getPreferencesExtension,
  initPreferences,
  resetPreferences,
  updateCustomPreferences,
  updatePreferences,
} = preferencesManager;

export const preferences: Preferences = getPreferences();

export function usePreferences() {
  return useSharedPreferences(preferencesManager);
}

export { preferencesManager };
export type * from '@mud/core/preferences';
