import type { InjectionKey } from 'vue';

import type { InstallProbes } from './composables/use-install-probes';
import type { InstallStatus } from './composables/use-install-status';
import type { InstallWizard } from './composables/use-install-wizard';
import type { InstallForms } from './options';

import { inject } from 'vue';

export type InstallTranslate = (
  key: string,
  args?: Record<string, unknown>,
) => string;

/** 向导同树上下文：步骤组件只读写这里，不直接依赖壳的装配顺序 */
export interface InstallContextValue {
  forms: InstallForms;
  probes: InstallProbes;
  status: InstallStatus;
  t: InstallTranslate;
  wizard: InstallWizard;
}

export const INSTALL_CONTEXT_KEY: InjectionKey<InstallContextValue> =
  Symbol('mud-admin-install');

export function useInstallContext(): InstallContextValue {
  const context = inject(INSTALL_CONTEXT_KEY);
  if (!context) {
    throw new Error(
      'Install wizard context missing; use step components inside Install.',
    );
  }
  return context;
}
