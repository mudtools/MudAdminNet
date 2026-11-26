import type { ID, PageQuery, PageResult } from '@/api/common';

import type { AiPrompt, AiPromptDeletePayload, AiPromptPayload } from './model';

import { alovaInstance } from '@/utils/http';

enum Api {
  list = '/ai/prompt/list',
  root = '/ai/prompt',
}

/** 提示词分页（promptKey/name 模糊查询，keyword 跨列查询）。 */
export function aiPromptList(params?: PageQuery) {
  return alovaInstance.get<PageResult<AiPrompt>>(Api.list, { params });
}

export function aiPromptInfo(id: ID) {
  return alovaInstance.get<AiPrompt>(`${Api.root}/${id}`);
}

export function aiPromptAdd(data: AiPromptPayload) {
  return alovaInstance.postWithMsg<ID>(Api.root, data);
}

export function aiPromptUpdate(data: AiPromptPayload) {
  return alovaInstance.putWithMsg<void>(Api.root, data);
}

/** 删除携带每行 Version，避免过期页面覆盖他人刚修改的提示词。 */
export function aiPromptRemove(data: AiPromptDeletePayload) {
  return alovaInstance.deleteWithMsg<void>(
    `${Api.root}/${data.ids.join(',')}`,
    data,
  );
}
