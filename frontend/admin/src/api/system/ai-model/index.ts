import type { ID, IDS, PageQuery } from '@/api/common';

import type { AiModel, AiModelTestResult, AiUsageOverview } from './model';

import { alovaInstance } from '@/utils/http';

enum Api {
  changeStatus = '/ai/model/changeStatus',
  list = '/ai/model/list',
  root = '/ai/model',
  setDefault = '/ai/model/setDefault',
  usageOverview = '/ai/usage/overview',
}

/** AI 模型分页（modelKey/displayName/status 筛选） */
export function aiModelList(params?: PageQuery) {
  return alovaInstance.get<AiModel[]>(Api.list, { params });
}

/**
 * 带分页体的模型分页（降级模型候选下拉用：需要 rows 而不是裸数组）
 */
export function aiModelPage(params?: PageQuery) {
  return alovaInstance.get<{ rows: AiModel[]; total: number }>(Api.list, {
    params,
  });
}

/** AI 模型详情（密钥为掩码） */
export function aiModelInfo(id: ID) {
  return alovaInstance.get<AiModel>(`${Api.root}/${id}`);
}

/** 新增模型（apiKey 可留空：本地推理无需密钥，留空则该模型对话报"未配置密钥"） */
export function aiModelAdd(data: Partial<AiModel>) {
  return alovaInstance.postWithMsg<void>(Api.root, data);
}

/** 修改模型（apiKey 留空 = 保持原值） */
export function aiModelUpdate(data: Partial<AiModel>) {
  return alovaInstance.putWithMsg<void>(Api.root, data);
}

/** 启用/停用（停用默认模型会被后端拒绝） */
export function aiModelChangeStatus(data: Partial<AiModel>) {
  return alovaInstance.putWithMsg(Api.changeStatus, data);
}

/** 设为默认（要求已启用） */
export function aiModelSetDefault(id: ID) {
  return alovaInstance.putWithMsg(Api.setDefault, { id });
}

/** 连通性测试（一次 MaxOutputTokens=1 的最小调用） */
export function aiModelTest(id: ID) {
  return alovaInstance.post<AiModelTestResult>(`${Api.root}/${id}/test`);
}

/** 批量删除（默认模型不可删） */
export function aiModelRemove(ids: IDS) {
  return alovaInstance.deleteWithMsg<void>(`${Api.root}/${ids}`);
}

/** 用量总览（days 为统计窗口天数，后端夹在 [1, 90]） */
export function aiUsageOverview(days = 7) {
  return alovaInstance.get<AiUsageOverview>(Api.usageOverview, {
    params: { days },
  });
}
