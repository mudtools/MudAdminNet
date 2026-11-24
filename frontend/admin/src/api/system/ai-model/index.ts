import type { ID, IDS, PageQuery, PageResult } from '@/api/common';

import type {
  AiModel,
  AiModelTestPayload,
  AiModelTestResult,
  AiUsageOverview,
} from './model';

import { alovaInstance } from '@/utils/http';

enum Api {
  changeStatus = '/ai/model/changeStatus',
  list = '/ai/model/list',
  root = '/ai/model',
  setDefault = '/ai/model/setDefault',
  test = '/ai/model/test',
  usageOverview = '/ai/usage/overview',
}

/**
 * AI 模型分页（`modelKey`/`displayName`/`status`/`keyword` 筛选）。
 * 统一返回 `{ rows, total }`：VxeGrid 的 `proxyConfig.response` 直接按 `rows`/`total` 取值，
 * 空态引导也需要 `total` 判断"从未配置"与"筛选无结果"。
 */
export function aiModelList(params?: PageQuery) {
  return alovaInstance.get<PageResult<AiModel>>(Api.list, { params });
}

/** AI 模型详情（密钥为掩码） */
export function aiModelInfo(id: ID) {
  return alovaInstance.get<AiModel>(`${Api.root}/${id}`);
}

/**
 * 新增模型（apiKey 可留空，但仅本地/内网端点可用：
 * 本地推理无需密钥，公网端点留空会在对话与测试时提示"未配置密钥"）
 */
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

/**
 * 连通性测试（一次 MaxOutputTokens=1 的最小调用）。
 * - `{ id }`：测试已落库模型（列表页「测试」）
 * - `{ id?, baseUrl, modelName, apiKey?, timeoutSeconds? }`：保存前测草稿（抽屉「测试连接」）
 *
 * 失败是**业务结果**（`success=false` + 上游摘要）而非异常，因此不带 `WithMsg`；
 * 超时单独放宽：全局 10s 会让本地推理冷启动/长推理模型在前端先被切断（B9）。
 */
export function aiModelTest(data: AiModelTestPayload) {
  const seconds = Math.min(120, (data.timeoutSeconds ?? 60) + 10);
  return alovaInstance.post<AiModelTestResult>(Api.test, data, {
    timeout: seconds * 1000,
  });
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
