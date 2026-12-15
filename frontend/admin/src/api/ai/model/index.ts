import type { ID, IDS, PageResult } from '@/api/common';

import type {
  AiModel,
  AiModelListQuery,
  AiModelTestPayload,
  AiModelTestResult,
  AiProviderModelPreset,
} from './model';

import { runtime } from '@/runtime';

enum Api {
  changeStatus = '/ai/model/changeStatus',
  list = '/ai/model/list',
  presets = '/ai/model/presets',
  root = '/ai/model',
  setDefault = '/ai/model/setDefault',
  test = '/ai/model/test',
}

/**
 * AI 模型分页（`modelKey`/`displayName`/`status`/`keyword` 筛选）。
 * 统一返回 `{ rows, total }`：VxeGrid 的 `proxyConfig.response` 直接按 `rows`/`total` 取值，
 * 空态引导也需要 `total` 判断"从未配置"与"筛选无结果"。
 */
export function aiModelList(params?: AiModelListQuery) {
  return runtime.http.get<PageResult<AiModel>>(Api.list, { params });
}

/** AI 模型详情（密钥为掩码） */
export function aiModelInfo(id: ID) {
  return runtime.http.get<AiModel>(`${Api.root}/${id}`);
}

/**
 * 新增模型（apiKey 可留空，但仅本地/内网端点可用：
 * 本地推理无需密钥，公网端点留空会在对话与测试时提示"未配置密钥"）
 */
export function aiModelAdd(data: Partial<AiModel>) {
  return runtime.http.postWithMsg<void>(Api.root, data);
}

/** 修改模型（apiKey 留空 = 保持原值） */
export function aiModelUpdate(data: Partial<AiModel>) {
  return runtime.http.putWithMsg<void>(Api.root, data);
}

/** 启用/停用（停用默认模型会被后端拒绝） */
export function aiModelChangeStatus(data: Partial<AiModel>) {
  return runtime.http.putWithMsg(Api.changeStatus, data);
}

/** 设为默认（要求已启用） */
export function aiModelSetDefault(id: ID) {
  return runtime.http.putWithMsg(Api.setDefault, { id });
}

/**
 * 模型模板预设目录（GET /ai/model/presets）：
 * 模板面板的唯一真源，`modelType` 为空返回全部用途。
 */
export function aiModelPresets(modelType?: AiModel['modelType']) {
  return runtime.http.get<AiProviderModelPreset[]>(Api.presets, {
    params: modelType ? { modelType } : undefined,
  });
}

/**
 * 连通性测试（按类型做一次最小调用：Chat 一次 1 token 对话、Embedding 一条向量、Rerank 两条候选）。
 * - `{ id }`：测试已落库模型（列表页「测试」）
 * - `{ id?, baseUrl, modelName, apiKey?, timeoutSeconds?, modelType?, dimension? }`：保存前测草稿（抽屉「测试连接」）
 *
 * 失败是**业务结果**（`success=false` + 上游摘要）而非异常，因此不带 `WithMsg`；
 * 超时单独放宽：全局 10s 会让本地推理冷启动/长推理模型在前端先被切断（B9）。
 */
export function aiModelTest(data: AiModelTestPayload) {
  const seconds = Math.min(120, (data.timeoutSeconds ?? 60) + 10);
  return runtime.http.post<AiModelTestResult>(Api.test, data, {
    timeout: seconds * 1000,
  });
}

/** 批量删除（默认模型不可删） */
export function aiModelRemove(ids: IDS) {
  return runtime.http.deleteWithMsg<void>(`${Api.root}/${ids}`);
}
