import type { ID, PageQuery, PageResult } from '@/api/common';

import type { AiPrompt, AiPromptDeletePayload, AiPromptPayload } from './model';

import { runtime } from '@/runtime';

enum Api {
  list = '/ai/prompt/list',
  root = '/ai/prompt',
}

/** 提示词分页（promptKey/name 模糊查询，keyword 跨列查询）。 */
export function aiPromptList(params?: PageQuery) {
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
