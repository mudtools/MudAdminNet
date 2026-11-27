import type { DeepPartial } from '@mud/foundation';

import type {
  CustomPreferencesRecord,
  Preferences,
  PreferencesExtension,
} from './types.js';

import { PreferenceManager } from './preferences.js';

function defineOverridesPreferences(preferences: DeepPartial<Preferences>) {
  return preferences;
}

function definePreferencesExtension<
  TCustomPreferences extends object = CustomPreferencesRecord,
>(extension: PreferencesExtension<TCustomPreferences>) {
  return extension;
}

export { defaultPreferences } from './config.js';
export { preferenceManagerKey, usePreferenceManager } from './context.js';
export {
  defineOverridesPreferences,
  definePreferencesExtension,
  PreferenceManager,
};
export type * from './types.js';
export { isDarkTheme, updateCSSVariables } from './update-css-variables.js';
export { usePreferences } from './use-preferences.js';
