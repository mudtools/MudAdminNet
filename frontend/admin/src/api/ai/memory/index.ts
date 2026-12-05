import type { PageResult } from '@/api/common';
import type {
  AiMemoryCreateRequest,
  AiMemoryItem,
  AiMemoryUpdateRequest,
} from '@mud/contracts/ai';

import { runtime } from '@/runtime';

enum Api {
  root = '/ai/memory',
}

/** 本人记忆分页（按重要度倒序） */
export function aiMemoryList(params: {
  memoryType?: string;
  pageNum: number;
  pageSize: number;
}) {
  return runtime.http.get<PageResult<AiMemoryItem>>(`${Api.root}/list`, {
    params,
  });
}

/** 新增记忆（同类型同关键词自动转为更新） */
export function aiMemoryCreate(data: AiMemoryCreateRequest) {
  return runtime.http.postWithMsg<number>(Api.root, data);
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
