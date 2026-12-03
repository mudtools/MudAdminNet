import type {
  ResourceGrantConfig,
  SaveResourceGrantsPayload,
} from '@/api/security/resource-grant';

import { runtime } from '@/runtime';

export type FlowStartScopeTarget = 'category' | 'definition';

const scopePath = {
  category: '/workflow/category/{}/grants',
  definition: '/workflow/definition/{}/grants',
} as const;

export function getFlowStartScope(target: FlowStartScopeTarget, id: string) {
  return runtime.http.get<ResourceGrantConfig>(
    scopePath[target].replace('{}', encodeURIComponent(id)),
  );
}

export function saveFlowStartScope(
  target: FlowStartScopeTarget,
  id: string,
  data: SaveResourceGrantsPayload,
) {
  return runtime.http.putWithMsg<number>(
    scopePath[target].replace('{}', encodeURIComponent(id)),
    data,
  );
}
