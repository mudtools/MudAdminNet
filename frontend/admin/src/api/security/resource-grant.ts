/** 统一资源授权（sys_resource_grant）前端类型：subjectType/actions 由后端以 long 字符串返回。 */
import { runtime } from '@/runtime';

export const GrantSubject = {
  Everyone: 1,
  User: 2,
  Dept: 3,
  Role: 4,
} as const;

export type GrantSubjectValue =
  (typeof GrantSubject)[keyof typeof GrantSubject];

export interface ResourceGrantItem {
  subjectType: number;
  subjectId: string;
  actions: string;
}

export interface ResourceGrantInheritedGroup {
  groupId: string;
  groupName?: null | string;
  items: ResourceGrantItem[];
}

export interface ResourceGrantConfig {
  resourceType: string;
  resourceId: string;
  version: number;
  items: ResourceGrantItem[];
  inherited: ResourceGrantInheritedGroup[];
}

export interface ResourceGrantActionOption {
  bit: string;
  code: string;
  label: string;
}

export interface ResourceGrantItemPayload {
  actions: string;
  subjectId: string;
  subjectType: number;
}

export interface SaveResourceGrantsPayload {
  items: ResourceGrantItemPayload[];
  version: number;
}

/** 资源访问描述符动作项（GET /system/resource-access/schema/{resourceType}）。 */
export interface ResourceAccessSchemaAction {
  /** 动作位，后端 long 以字符串传输 */
  bit: string;
  code: string;
  name: string;
  fallback: 'DataScope' | 'Everyone' | 'ModulePolicy' | 'None';
}

/** 资源访问描述符：统一授权组件的渲染依据，由后端描述符目录下发。 */
export interface ResourceAccessSchema {
  resourceType: string;
  displayName: string;
  actions: ResourceAccessSchemaAction[];
  allowedSubjects: number[];
  grantMode: 'Additive' | 'Restrictive';
  deptMatch: 'Exact' | 'SelfAndAncestors';
  ownerBypass: boolean;
  supportsInheritance: boolean;
  managePermissionCode: string;
}

/** 位运算判断（动作位不超过 30 位，Number 安全）。 */
export function hasAction(actions: string, bit: string): boolean {
  return (Number(actions) & Number(bit)) !== 0;
}

export function toggleActionValue(
  actions: string,
  bit: string,
  checked: boolean,
): string {
  const current = Number(actions);
  const mask = Number(bit);
  return String(checked ? current | mask : current & ~mask);
}

export function actionsToMask(
  actions: ResourceGrantActionOption[],
  selected: Set<string>,
): string {
  let mask = 0;
  for (const action of actions) {
    if (selected.has(action.code)) {
      mask |= Number(action.bit);
    }
  }
  return String(mask);
}

/** 拉取资源访问描述符（描述符在进程内静态不变，模块级缓存避免重复请求）。 */
export function getResourceAccessSchema(
  resourceType: string,
): Promise<ResourceAccessSchema> {
  return runtime.http.get<ResourceAccessSchema>(
    `/system/resource-access/schema/${resourceType}`,
  );
}
