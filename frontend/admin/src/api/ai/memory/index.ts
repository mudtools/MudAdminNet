import type { PageResult } from '@/api/common';
import type {
  AiMemoryCreateRequest,
  AiMemoryItem,
  AiMemoryQuotaVo,
  AiMemorySaveResult,
  AiMemoryUpdateRequest,
} from '@mud/contracts/ai';

import { runtime } from '@/runtime';

enum Api {
  root = '/ai/memory',
}

/** 本人记忆分页（有效项优先；可按类型/关键词/状态筛选） */
export function aiMemoryList(params: {
  keyword?: string;
  memoryType?: string;
  pageNum: number;
  pageSize: number;
  status?: string;
}) {
  return runtime.http.get<PageResult<AiMemoryItem>>(`${Api.root}/list`, {
    params,
  });
}

/** 本人记忆配额（活跃条数 / 上限） */
export function aiMemoryQuota() {
  return runtime.http.get<AiMemoryQuotaVo>(`${Api.root}/quota`);
}

/** 新增记忆（同类型同关键词自动转为更新）；返回 id 与是否合并，成功提示由页面按合并与否给出 */
export function aiMemoryCreate(data: AiMemoryCreateRequest) {
  return runtime.http.post<AiMemorySaveResult>(Api.root, data);
}

/** 更正记忆（类型不可改） */
export function aiMemoryUpdate(
  id: number | string,
  data: AiMemoryUpdateRequest,
) {
  return runtime.http.putWithMsg<boolean>(`${Api.root}/${id}`, data);
}

/** 遗忘记忆（逻辑删除） */
export function aiMemoryRemove(id: number | string) {
  return runtime.http.deleteWithMsg<boolean>(`${Api.root}/${id}`);
}

/** 批量遗忘记忆（仅本人；返回实际删除条数） */
export function aiMemoryBatchRemove(ids: (number | string)[]) {
  return runtime.http.deleteWithMsg<number>(`${Api.root}/batch`, { ids });
}
