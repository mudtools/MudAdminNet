import type { ID, PageQuery, PageResult } from '@/api/common';

import type {
  AiAgent,
  AiAgentDeletePayload,
  AiAgentDraftPayload,
  AiAgentDraftResult,
  AiAgentPayload,
  AiAgentPublishPayload,
  AiAgentVersion,
} from './model';

import { alovaInstance } from '@/utils/http';

enum Api {
  draft = '/ai/agent/draft',
  list = '/ai/agent/list',
  root = '/ai/agent',
  version = '/ai/agent/version',
}

/** 智能体分页（agentKey / name / status / isBuiltIn 等值筛选，keyword 跨列） */
export function aiAgentList(params?: PageQuery) {
  return alovaInstance.get<PageResult<AiAgent>>(Api.list, { params });
}

/** 智能体详情 */
export function aiAgentInfo(id: ID) {
  return alovaInstance.get<AiAgent>(`${Api.root}/${id}`);
}

/** 版本列表（Draft / Published / Archived 全量） */
export function aiAgentVersions(agentId: ID) {
  return alovaInstance.get<AiAgentVersion[]>(`${Api.root}/${agentId}/versions`);
}

/** 单个版本详情（configJson 即该版本快照，只读展示） */
export function aiAgentVersionInfo(id: ID) {
  return alovaInstance.get<AiAgentVersion>(`${Api.version}/${id}`);
}

/** 新增智能体基础信息（草稿配置另走 aiAgentSaveDraft） */
export function aiAgentAdd(data: AiAgentPayload) {
  return alovaInstance.postWithMsg<void>(Api.root, data);
}

/** 修改智能体基础信息（agentKey 不可改） */
export function aiAgentUpdate(data: AiAgentPayload) {
  return alovaInstance.putWithMsg<void>(Api.root, data);
}

/** 保存草稿：新建（POST） */
export function aiAgentSaveDraft(data: AiAgentDraftPayload) {
  return alovaInstance.postWithMsg<AiAgentDraftResult>(Api.draft, data);
}

/** 保存草稿：更新（PUT，必须回传 agentVersionId + draftVersion 参与乐观锁） */
export function aiAgentUpdateDraft(data: AiAgentDraftPayload) {
  return alovaInstance.putWithMsg<AiAgentDraftResult>(Api.draft, data);
}

/** 发布：把指定草稿版本冻结为已发布快照 */
export function aiAgentPublish(agentId: ID, data: AiAgentPublishPayload) {
  return alovaInstance.putWithMsg<void>(`${Api.root}/${agentId}/publish`, data);
}

/**
 * 批量删除：`versions` 必须与 `ids` 一一对应。
 * 后端按 `SysAiAssetDeleteBo.Versions.Length == ids.Length` 强校验，长度不符直接拒绝。
 */
export function aiAgentRemove(data: AiAgentDeletePayload) {
  return alovaInstance.deleteWithMsg<void>(
    `${Api.root}/${data.ids.join(',')}`,
    { versions: data.versions },
  );
}


