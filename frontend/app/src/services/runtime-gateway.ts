import type { MobileApi } from '@/api/client';
import type {
  MobileTaskDecision,
  MobileTaskTransfer,
  PageQuery,
  TaskKind,
} from '@/types/mobile';

import {
  completeMobileTask,
  transferMobileTask,
} from '@/api/client';
import type { ApplicationRuntime } from '@mud/core';
import type { MobileProjectionGateway } from './mobile-projection';

export function createRuntimeProjectionGateway(
  api: MobileApi,
  client: ApplicationRuntime['http'],
): MobileProjectionGateway {
  return {
    complete: (input: MobileTaskDecision) => completeMobileTask(client, input),
    detail: (taskId) => api.mobileTask(taskId),
    list: (kind: TaskKind, query: PageQuery) => api.tasks(kind, query),
    transfer: (input: MobileTaskTransfer) => transferMobileTask(client, input),
  };
}
