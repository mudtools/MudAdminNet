import type { ID, PageResult } from '@/api/common';

import type {
  AiSkillPackage,
  AiSkillPackageListQuery,
  AiSkillPackageStatusPayload,
  AiSkillReference,
  AiSkillScope,
  AiSkillUploadResult,
  AiSkillVersion,
} from './model';

import { ContentTypeEnum } from '@/api/helper';
import { runtime } from '@/runtime';

enum Api {
  list = '/ai/skill-package/list',
  root = '/ai/skill-package',
  upload = '/ai/skill-package/upload',
}

/** 技能包列表（管理端，真分页；按名称聚合展示最新版本） */
export function aiSkillPackageList(params?: AiSkillPackageListQuery) {
  return runtime.http.get<PageResult<AiSkillPackage>>(Api.list, { params });
}

/** 技能包详情（指定版本行，含冻结正文与资源明细） */
export function aiSkillPackageInfo(id: ID) {
  return runtime.http.get<AiSkillPackage>(`${Api.root}/${id}`);
}

/** 版本历史（同一技能名下的全部未删除版本行，版本降序） */
export function aiSkillPackageVersions(id: ID) {
  return runtime.http.get<AiSkillVersion[]>(`${Api.root}/versions/${id}`);
}

/** 引用影响面（哪些智能体的哪些版本绑定该技能包） */
export function aiSkillPackageReferences(id: ID) {
  return runtime.http.get<AiSkillReference[]>(`${Api.root}/references/${id}`);
}

/**
 * 原 ZIP 下载地址（presigned URL；本地存储回直链）。
 * 前端拿到地址后用 downloadByUrl / window.open 触发下载，不把令牌带进浏览器导航。
 */
export function aiSkillPackageDownloadUrl(id: ID) {
  return runtime.http.get<string>(`${Api.root}/${id}/download`);
}

/** 上传 ZIP：multipart 字段名必须为 file，可选 changeNote 作为版本备注 */
export function aiSkillPackageUpload(file: File, changeNote?: string) {
  const data = new FormData();
  data.append('file', file);
  if (changeNote?.trim()) {
    data.append('changeNote', changeNote.trim());
  }
  return runtime.http.postWithMsg<AiSkillUploadResult>(Api.upload, data, {
    headers: { 'Content-Type': ContentTypeEnum.FORM_DATA },
  });
}

/** 启停（状态仅 0/1；被引用时后端拒绝；scope 缺省整包） */
export function aiSkillPackageSetStatus(data: AiSkillPackageStatusPayload) {
  return runtime.http.putWithMsg<void>('/ai/skill-package/status', data);
}

/**
 * 删除（逗号分隔 ID；逻辑删除，OSS 字节由回收任务宽限后清理）。
 * `scope` 走 URL 查询串绑定后端 `[FromQuery] scope`：缺省整包，版本抽屉传 version。
 */
export function aiSkillPackageRemove(
  ids: ID[],
  scope: AiSkillScope = 'package',
) {
  return runtime.http.deleteWithMsg<void>(
    `${Api.root}/${ids.join(',')}?scope=${scope}`,
  );
}
