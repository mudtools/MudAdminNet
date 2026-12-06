import type { ID } from '@/api/common';

import type { AiToolListResult } from './model';

import { runtime } from '@/runtime';

enum Api {
  grant = '/ai/tool/grant',
  list = '/ai/tool/list',
}

/** 工具清单 + 可授权角色 */
export function getAiToolList() {
  return runtime.http.get<AiToolListResult>(Api.list);
}

/** 保存工具授权（覆盖式：可见角色 = roleIds，空数组 = 仅超级管理员） */
export function saveAiToolGrant(data: { roleIds: ID[]; toolKey: string }) {
  return runtime.http.putWithMsg<void>(Api.grant, data);
}
