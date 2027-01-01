import type { ID, PageResult } from '@/api/common';

import type {
  AiToolGrantDeltaItem,
  AiToolGrantDeltaResult,
  AiToolListResult,
  AiToolOptionListResult,
  AiToolRoleOption,
} from './model';

import { runtime } from '@/runtime';

enum Api {
  grant = '/ai/tool/grant',
  grants = '/ai/tool/grants',
  list = '/ai/tool/list',
  options = '/ai/tool/options',
  roles = '/ai/tool/roles',
}

/** 编排可选普通工具候选（按当前用户可见性与角色授权过滤） */
export function getAiToolOptions() {
  return runtime.http.get<AiToolOptionListResult>(Api.options);
}

/** 工具清单（含每个工具已授权角色明细与失效状态） */
export function getAiToolList() {
  return runtime.http.get<AiToolListResult>(Api.list);
}

/** 分页搜索可授权角色（仅启用角色，供授权页远程选择） */
export function getAiToolRoleOptions(params?: {
  keyword?: string;
  pageNum?: number;
  pageSize?: number;
}) {
  return runtime.http.get<PageResult<AiToolRoleOption>>(Api.roles, { params });
}

/** 保存单工具授权（覆盖式：可见角色 = roleIds，空数组 = 仅超级管理员） */
export function saveAiToolGrant(data: { roleIds: ID[]; toolKey: string }) {
  return runtime.http.putWithMsg<void>(Api.grant, data);
}

/** 批量差集授权（只对每项添加/移除指定角色，不覆盖其余角色授权） */
export function applyAiToolGrantDeltas(items: AiToolGrantDeltaItem[]) {
  return runtime.http.put<AiToolGrantDeltaResult>(Api.grants, { items });
}
