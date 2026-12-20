import type { ID, PageResult } from '@/api/common';

import type {
  AiSkill,
  AiSkillBindInfo,
  AiSkillEditPayload,
  AiSkillListQuery,
  AiSkillMetrics,
  AiSkillMetricsQuery,
  AiSkillReference,
  AiSkillResourceContent,
  AiSkillRollbackPayload,
  AiSkillStatusPayload,
  AiSkillUploadResult,
  AiSkillVersion,
  AiSkillVersionDetail,
} from './model';

import { ContentTypeEnum } from '@/api/helper';
import { runtime } from '@/runtime';

enum Api {
  bindInfo = '/ai/skill/bind-info',
  list = '/ai/skill/list',
  root = '/ai/skill',
  status = '/ai/skill/status',
  upload = '/ai/skill/upload',
  versions = '/ai/skill/versions',
}

/** 技能分页列表（行 = 技能资产 + 最新版本摘要） */
export function aiSkillList(params?: AiSkillListQuery) {
  return runtime.http.get<PageResult<AiSkill>>(Api.list, { params });
}

/** 技能详情（资产 + 最新版本摘要 + 版本数与活动引用数） */
export function aiSkillInfo(skillId: ID) {
  return runtime.http.get<AiSkill>(`${Api.root}/${skillId}`);
}

/** 版本历史（同一技能下的全部未删除版本，版本降序） */
export function aiSkillVersions(skillId: ID) {
  return runtime.http.get<AiSkillVersion[]>(`${Api.root}/${skillId}/versions`);
}

/** 版本详情（含正文与资源明细） */
export function aiSkillVersionDetail(versionId: ID) {
  return runtime.http.get<AiSkillVersionDetail>(`${Api.versions}/${versionId}`);
}

/** 版本 ZIP 预签名下载地址 */
export function aiSkillVersionDownloadUrl(versionId: ID) {
  return runtime.http.get<string>(`${Api.versions}/${versionId}/download`);
}

/** 单个文本资源内容预览（白名单文本扩展名、单文件受上限约束） */
export function aiSkillResourceContent(versionId: ID, path: string) {
  return runtime.http.get<AiSkillResourceContent>(
    `${Api.versions}/${versionId}/resources`,
    { params: { path } },
  );
}

/** 技能效果指标（默认全区间；时间区间走 params，后端按半开 [begin, end) 解释） */
export function aiSkillMetrics(skillId: ID, query?: AiSkillMetricsQuery) {
  return runtime.http.get<AiSkillMetrics>(`${Api.root}/${skillId}/metrics`, {
    params: query?.params,
  });
}

/** 技能全部版本引用影响面（含归档引用） */
export function aiSkillReferences(skillId: ID) {
  return runtime.http.get<AiSkillReference[]>(
    `${Api.root}/${skillId}/references`,
  );
}

/** 按版本 ID 批量解析已绑定技能/最新版本/启停/删除状态 */
export function aiSkillBindInfo(versionIds: ID[]) {
  return runtime.http.post<AiSkillBindInfo[]>(Api.bindInfo, { versionIds });
}

/** 上传 ZIP：multipart 字段名必须为 file，可选 changeNote 作为版本备注 */
export function aiSkillUpload(file: File, changeNote?: string) {
  const data = new FormData();
  data.append('file', file);
  if (changeNote?.trim()) {
    data.append('changeNote', changeNote.trim());
  }
  return runtime.http.post<AiSkillUploadResult>(Api.upload, data, {
    headers: { 'Content-Type': ContentTypeEnum.FORM_DATA },
  });
}

/** 在线编辑 SKILL.md 生成新版本 */
export function aiSkillCreateVersion(skillId: ID, payload: AiSkillEditPayload) {
  return runtime.http.post<AiSkillVersionDetail>(
    `${Api.root}/${skillId}/versions`,
    payload,
  );
}

/** 回滚：把历史版本复制为新的最新版本 */
export function aiSkillRollback(skillId: ID, payload: AiSkillRollbackPayload) {
  return runtime.http.post<AiSkillVersionDetail>(
    `${Api.root}/${skillId}/rollback`,
    payload,
  );
}

/** 启停技能资产 */
export function aiSkillSetStatus(payload: AiSkillStatusPayload) {
  return runtime.http.put<void>(Api.status, payload);
}

/** 批量删除技能（逻辑删 + 回收，活动引用保护） */
export function aiSkillRemove(ids: ID[]) {
  return runtime.http.delete<void>(`${Api.root}/${ids.join(',')}`);
}

/** 批量删除历史版本（仅非最新且无活动引用） */
export function aiSkillRemoveVersions(ids: ID[]) {
  return runtime.http.delete<void>(`${Api.versions}/${ids.join(',')}`);
}
