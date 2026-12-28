import type { ID } from '@/api/common';

import type { AiToolListResult, AiToolOptionListResult } from './model';

import { runtime } from '@/runtime';

enum Api {
  grant = '/ai/tool/grant',
  list = '/ai/tool/list',
  options = '/ai/tool/options',
}

/** 编排可选普通工具候选（按当前用户可见性与角色授权过滤） */
export function getAiToolOptions() {
  return runtime.http.get<AiToolOptionListResult>(Api.options);
}

/** 工具清单 + 可授权角色 */
export function getAiToolList() {
  return runtime.http.get<AiToolListResult>(Api.list);
}

/** 保存工具授权（覆盖式：可见角色 = roleIds，空数组 = 仅超级管理员） */
export function saveAiToolGrant(data: { roleIds: ID[]; toolKey: string }) {
  return runtime.http.putWithMsg<void>(Api.grant, data);
}
