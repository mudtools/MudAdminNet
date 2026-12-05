import type { MobileApi } from '@/api/client';
import type {
  MobileTaskClaim,
  MobileTaskDecision,
  MobileTaskSignature,
  MobileTaskTransfer,
  TaskKind,
} from '@/types/mobile';
import type { PageQuery } from '@mud/contracts';
import type { ApplicationRuntime } from '@mud/core';

import type { MobileProjectionGateway } from './mobile-projection';

import {
  claimMobileTask,
  completeMobileTask,
  signatureMobileTask,
  transferMobileTask,
} from '@/api/client';

export function createRuntimeProjectionGateway(
  api: MobileApi,
  client: ApplicationRuntime['http'],
): MobileProjectionGateway {
  return {
    claim: (input: MobileTaskClaim) => claimMobileTask(client, input),
    complete: (input: MobileTaskDecision) => completeMobileTask(client, input),
    detail: (taskId) => api.mobileTask(taskId),
    list: (kind: TaskKind, query: PageQuery) => api.tasks(kind, query),
    signature: (input: MobileTaskSignature) =>
      signatureMobileTask(client, input),
    transfer: (input: MobileTaskTransfer) => transferMobileTask(client, input),
  };
}
