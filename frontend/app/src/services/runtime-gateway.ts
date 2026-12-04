import type { MobileApi } from '@/api/client';
import type {
  MobileTaskDecision,
  MobileTaskTransfer,
  TaskKind,
} from '@/types/mobile';
import type { PageQuery } from '@mud/contracts';
import type { ApplicationRuntime } from '@mud/core';

import type { MobileProjectionGateway } from './mobile-projection';

import { completeMobileTask, transferMobileTask } from '@/api/client';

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
