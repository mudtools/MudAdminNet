import type { ID, PageQuery, PageResult } from '@/api/common';
import type { AiWorkflowProjectionResult } from '@mud/contracts/ai';

import type {
  AiAgent,
  AiAgentArchivePayload,
  AiAgentConfigSchema,
  AiAgentDeletePayload,
  AiAgentDiscardDraftPayload,
  AiAgentDraftPayload,
  AiAgentDraftResult,
  AiAgentPayload,
  AiAgentPublishCheckResult,
  AiAgentPublishPayload,
  AiAgentRollbackPayload,
  AiAgentVersion,
  AiAgentVersionCompareResult,
} from './model';

import { runtime } from '@/runtime';

enum Api {
  draft = '/ai/agent/draft',
  list = '/ai/agent/list',
  root = '/ai/agent',
  version = '/ai/agent/version',
}

/** 智能体分页（agentKey / name / status / isBuiltIn 等值筛选，keyword 跨列） */
export function aiAgentList(params?: PageQuery) {
  return runtime.http.get<PageResult<AiAgent>>(Api.list, { params });
}

/** 智能体详情 */
export function aiAgentInfo(id: ID) {
  return runtime.http.get<AiAgent>(`${Api.root}/${id}`);
}

/** 版本列表（Draft / Published / Archived 全量） */
export function aiAgentVersions(agentId: ID) {
  return runtime.http.get<AiAgentVersion[]>(`${Api.root}/${agentId}/versions`);
}

/** 单个版本详情（configJson 即该版本快照，只读展示） */
export function aiAgentVersionInfo(id: ID) {
  return runtime.http.get<AiAgentVersion>(`${Api.version}/${id}`);
}

/** 新增智能体基础信息（草稿配置另走 aiAgentSaveDraft） */
export function aiAgentAdd(data: AiAgentPayload) {
  return runtime.http.postWithMsg<void>(Api.root, data);
}

/** 修改智能体基础信息（agentKey 不可改） */
export function aiAgentUpdate(data: AiAgentPayload) {
  return runtime.http.putWithMsg<void>(Api.root, data);
}

/** 保存草稿：新建（POST） */
export function aiAgentSaveDraft(data: AiAgentDraftPayload) {
  return runtime.http.postWithMsg<AiAgentDraftResult>(Api.draft, data);
}

/** 保存草稿：更新（PUT，必须回传 agentVersionId + draftVersion 参与乐观锁） */
export function aiAgentUpdateDraft(data: AiAgentDraftPayload) {
  return runtime.http.putWithMsg<AiAgentDraftResult>(Api.draft, data);
}

/**
 * 配置→初始编排图投影（只读计算，不落库）。
 * 返回可编译的初始 DSL 与未映射项；前端写回表单后仍走草稿保存接口。
 */
export function aiAgentProjectOrchestration(agentId: ID) {
  return runtime.http.post<AiWorkflowProjectionResult>(
    `${Api.root}/${agentId}/orchestration/project`,
  );
}

/** 发布体检：返回 blocking/warning 诊断，不写库 */
export function aiAgentPublishCheck(agentId: ID, agentVersionId: ID) {
  return runtime.http.get<AiAgentPublishCheckResult>(
    `${Api.root}/${agentId}/publish-check`,
    { params: { agentVersionId } },
  );
}

/** 发布：把指定草稿版本冻结为已发布快照 */
export function aiAgentPublish(agentId: ID, data: AiAgentPublishPayload) {
  return runtime.http.putWithMsg<void>(`${Api.root}/${agentId}/publish`, data);
}

/** 服务端配置 Schema；表单数值、枚举与长度约束以该声明为准 */
export function aiAgentConfigSchema() {
  return runtime.http.get<AiAgentConfigSchema>(`${Api.root}/config-schema`);
}

/** 同一智能体两个版本的配置语义对比 */
export function aiAgentCompare(baseVersionId: ID, targetVersionId: ID) {
  return runtime.http.get<AiAgentVersionCompareResult>(`${Api.root}/compare`, {
    params: { baseVersionId, targetVersionId },
  });
}

/** 从历史已发布/归档版本创建新草稿，不改变当前已发布版本 */
export function aiAgentRollback(agentId: ID, data: AiAgentRollbackPayload) {
  return runtime.http.postWithMsg<AiAgentDraftResult>(
    `${Api.root}/${agentId}/rollback`,
    data,
  );
}

/** 归档当前已发布版本，归档后助手入口不可用 */
export function aiAgentArchive(agentId: ID, data: AiAgentArchivePayload) {
  return runtime.http.putWithMsg<void>(`${Api.root}/${agentId}/archive`, data);
}

/** 丢弃草稿并清理知识引用，不影响当前已发布版本 */
export function aiAgentDiscardDraft(
  agentId: ID,
  data: AiAgentDiscardDraftPayload,
) {
  return runtime.http.deleteWithMsg<void>(`${Api.root}/${agentId}/draft`, data);
}

/**
 * 批量删除：`versions` 必须与 `ids` 一一对应。
 * 后端按 `SysAiAssetDeleteBo.Versions.Length == ids.Length` 强校验，长度不符直接拒绝。
 */
export function aiAgentRemove(data: AiAgentDeletePayload) {
  return runtime.http.deleteWithMsg<void>(`${Api.root}/${data.ids.join(',')}`, {
    versions: data.versions,
  });
}
