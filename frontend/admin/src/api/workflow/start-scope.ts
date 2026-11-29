import { runtime } from '@/runtime';

export interface FlowStartScopeBo {
  allUsers: boolean;
  deptIds: string[];
  roleIds: string[];
  userIds: string[];
}

export interface FlowStartScopeInherited {
  allUsers: boolean;
  categoryId: string;
  categoryName?: null | string;
  deptIds: string[];
  roleIds: string[];
  userIds: string[];
}

export interface FlowStartScopeConfig extends FlowStartScopeBo {
  inherited: FlowStartScopeInherited[];
  targetId: string;
  targetType: number;
  unconfiguredPolicy: 'AdminOnly' | 'Everyone';
}

export type FlowStartScopeTarget = 'category' | 'definition';

const scopePath = {
  category: '/workflow/category/{}/start-scope',
  definition: '/workflow/definition/{}/start-scope',
} as const;

export function getFlowStartScope(target: FlowStartScopeTarget, id: string) {
  return runtime.http.get<FlowStartScopeConfig>(
    scopePath[target].replace('{}', encodeURIComponent(id)),
  );
}

export function saveFlowStartScope(
  target: FlowStartScopeTarget,
  id: string,
  data: FlowStartScopeBo,
) {
  return runtime.http.putWithMsg<void>(
    scopePath[target].replace('{}', encodeURIComponent(id)),
    data,
  );
}
