import type { ID } from '@/api/common';

import type {
  AiSkillPackage,
  AiSkillPackageListQuery,
  AiSkillPackageStatusPayload,
  AiSkillUploadResult,
} from './model';

import { ContentTypeEnum } from '@/api/helper';
import { runtime } from '@/runtime';

enum Api {
  list = '/ai/skill-package/list',
  root = '/ai/skill-package',
  upload = '/ai/skill-package/upload',
}

/** 技能包列表（管理端） */
export function aiSkillPackageList(params?: AiSkillPackageListQuery) {
  return runtime.http.get<AiSkillPackage[]>(Api.list, { params });
}

/** 技能包详情（含资源清单路径与正文） */
export function aiSkillPackageInfo(id: ID) {
  return runtime.http.get<AiSkillPackage>(`${Api.root}/${id}`);
}

/** 上传 ZIP：multipart 字段名必须为 file，后端校验后存 OSS */
export function aiSkillPackageUpload(file: File) {
  const data = new FormData();
  data.append('file', file);
  return runtime.http.postWithMsg<AiSkillUploadResult>(Api.upload, data, {
    headers: { 'Content-Type': ContentTypeEnum.FORM_DATA },
  });
}

/** 批量启停（状态仅 0/1） */
export function aiSkillPackageSetStatus(data: AiSkillPackageStatusPayload) {
  return runtime.http.putWithMsg<void>('/ai/skill-package/status', data);
}

/** 删除（逗号分隔 ID；被智能体引用的技能包会被后端拒绝） */
export function aiSkillPackageRemove(ids: ID[]) {
  return runtime.http.deleteWithMsg<void>(`${Api.root}/${ids.join(',')}`);
}
