import type { ID, PageResult } from '@/api/common';

import type {
  AiPrompt,
  AiPromptDeletePayload,
  AiPromptListQuery,
  AiPromptPayload,
  AiPromptRollbackPayload,
  AiPromptSlot,
  AiPromptVersion,
} from './model';

import { runtime } from '@/runtime';

enum Api {
  list = '/ai/prompt/list',
  root = '/ai/prompt',
  slots = '/ai/prompt/slots',
}

/** 提示词分页（promptKey/name 模糊查询，keyword 跨列查询；isSlot 区分资产类别）。 */
export function aiPromptList(params?: AiPromptListQuery) {
  return runtime.http.get<PageResult<AiPrompt>>(Api.list, { params });
}

export function aiPromptInfo(id: ID) {
  return runtime.http.get<AiPrompt>(`${Api.root}/${id}`);
}

export function aiPromptAdd(data: AiPromptPayload) {
  return runtime.http.postWithMsg<ID>(Api.root, data);
}

export function aiPromptUpdate(data: AiPromptPayload) {
  return runtime.http.putWithMsg<void>(Api.root, data);
}

/** 删除携带每行 Version，避免过期页面覆盖他人刚修改的提示词。 */
export function aiPromptRemove(data: AiPromptDeletePayload) {
  return runtime.http.deleteWithMsg<void>(
    `${Api.root}/${data.ids.join(',')}`,
    data,
  );
}

/** 平台槽位清单（key / 名称 / 变量白名单 / 内置正文）。 */
export function aiPromptSlots() {
  return runtime.http.get<AiPromptSlot[]>(Api.slots);
}

/** 版本历史；传入 version 时额外回填该版正文。 */
export function aiPromptVersions(id: ID, version?: number) {
  return runtime.http.get<AiPromptVersion[]>(`${Api.root}/${id}/versions`, {
    params: version ? { version } : undefined,
  });
}

/** 回滚到历史版本：后端按「新编辑」处理，版本号继续递增。 */
export function aiPromptRollback(id: ID, data: AiPromptRollbackPayload) {
  return runtime.http.postWithMsg<void>(`${Api.root}/${id}/rollback`, data);
}
