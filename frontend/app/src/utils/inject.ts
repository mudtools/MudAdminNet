import type { InjectionKey } from 'vue';

import { inject } from 'vue';

import { $t as t } from '@/locales';
import {
  eventBusKey,
  mobileApiKey,
  networkKey,
  projectionKey,
  runtimeKey,
  sessionKey,
} from '@/types/injection';

function required<T>(key: InjectionKey<T>, name: string): T {
  const value = inject(key, null);
  if (!value) {
    throw new Error(t('pages.app.errors.missingInjection', { name }));
  }
  return value;
}

export function useRuntime() {
  return required(runtimeKey, 'runtime');
}

export function useMobileApi() {
  return required(mobileApiKey, 'mobileApi');
}

export function useProjection() {
  return required(projectionKey, 'mobileProjectionResolver');
}

export function useSession() {
  return required(sessionKey, 'session');
}

export function useNetwork() {
  return required(networkKey, 'network');
}

export function useAppEventBus() {
  return required(eventBusKey, 'eventBus');
}
