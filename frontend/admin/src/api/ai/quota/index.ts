import type { ID, IDS, PageResult } from '@/api/common';
import type {
  AiQuotaBo,
  AiQuotaQueryFilter,
  AiQuotaVo,
} from '@mud/contracts/ai';

import { runtime } from '@/runtime';

enum Api {
  page = '/ai/quota/page',
  root = '/ai/quota',
}

/** 额度配置分页（目标类型 / 目标 ID / 关键字筛选） */
export function aiQuotaPage(params: AiQuotaQueryFilter) {
  return runtime.http.get<PageResult<AiQuotaVo>>(Api.page, { params });
}

/** 额度配置详情 */
export function aiQuotaInfo(id: ID) {
  return runtime.http.get<AiQuotaVo>(`${Api.root}/${id}`);
}

/** 新增额度配置（同目标同模型唯一，重复由后端拒绝并提示） */
export function aiQuotaAdd(data: AiQuotaBo) {
  return runtime.http.postWithMsg<void>(Api.root, data);
}

/** 修改额度配置 */
export function aiQuotaUpdate(data: AiQuotaBo) {
  return runtime.http.putWithMsg<void>(Api.root, data);
}

/** 批量删除额度配置（逗号分隔主键） */
export function aiQuotaRemove(ids: IDS) {
  return runtime.http.deleteWithMsg<void>(`${Api.root}/${ids}`);
}
