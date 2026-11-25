import type { AiToolListResult } from './model';

import { alovaInstance } from '@/utils/http';

enum Api {
  grant = '/ai/tool/grant',
  list = '/ai/tool/list',
}

/** 工具清单 + 可授权角色 */
export function getAiToolList() {
  return alovaInstance.get<AiToolListResult>(Api.list);
}

/** 保存工具授权（覆盖式：可见角色 = roleIds，空数组 = 仅超级管理员） */
export function saveAiToolGrant(data: {
  roleIds: number[];
  toolName: string;
}) {
  return alovaInstance.putWithMsg<void>(Api.grant, data);
}
