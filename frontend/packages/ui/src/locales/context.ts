import type { InjectionKey } from 'vue';

import type { LocaleRuntime } from './i18n.js';

import { inject } from 'vue';

export const localeRuntimeKey: InjectionKey<LocaleRuntime> =
  Symbol('mud-locale-runtime');

export function useLocaleRuntime(): LocaleRuntime {
  const runtime = inject(localeRuntimeKey, null);
  if (!runtime) {
    throw new Error('国际化运行时未由应用组合根提供');
  }
  return runtime;
}
