import type { ApplicationRuntime } from '@mud/core';
import type { InjectionKey } from 'vue';

import type { AppEventBus } from '@/utils/event-bus';
import type { MobileProjectionResolver } from '@/services/mobile-projection';
import type { SessionController } from '@/session/controller';
import type { MobileApi } from '@/api/client';
import type { NetworkMonitor } from '@/composables/network';

export const runtimeKey = Symbol(
  'mud-mobile-runtime',
) as InjectionKey<ApplicationRuntime>;
export const eventBusKey = Symbol(
  'mud-mobile-events',
) as InjectionKey<AppEventBus>;
export const mobileApiKey = Symbol('mud-mobile-api') as InjectionKey<MobileApi>;
export const projectionKey = Symbol(
  'mud-mobile-projection',
) as InjectionKey<MobileProjectionResolver>;
export const sessionKey = Symbol(
  'mud-mobile-session',
) as InjectionKey<SessionController>;
export const networkKey = Symbol(
  'mud-mobile-network',
) as InjectionKey<NetworkMonitor>;
