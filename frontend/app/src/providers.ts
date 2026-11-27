import type { MobileApi } from '@/api/client';
import type { NetworkMonitor } from '@/composables/network';
import type { MobileProjectionResolver } from '@/services/mobile-projection';
import type { SessionController } from '@/session/controller';
import type { AppEventBus } from '@/utils/event-bus';
import type { ApplicationRuntime } from '@mud/core';

import {
  eventBusKey,
  mobileApiKey,
  networkKey,
  projectionKey,
  runtimeKey,
  sessionKey,
} from '@/types/injection';

export function createAppProviders(options: {
  api: MobileApi;
  eventBus: AppEventBus;
  network: NetworkMonitor;
  projection: MobileProjectionResolver;
  runtime: ApplicationRuntime;
  session: SessionController;
}) {
  return {
    [eventBusKey]: options.eventBus,
    [mobileApiKey]: options.api,
    [networkKey]: options.network,
    [projectionKey]: options.projection,
    [runtimeKey]: options.runtime,
    [sessionKey]: options.session,
  };
}
