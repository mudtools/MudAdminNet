import type { BaseEntity, ID, PageQuery } from '@/api/common';

/** 提示词资产；Version 用于修改/删除时的乐观锁校验。 */
export interface AiPrompt extends BaseEntity {
  id: ID;
  promptKey: string;
  name: string;
  content: string;
  remark?: null | string;
  version?: null | number;
  /** 平台槽位：保存即生效、不进智能体提示词选择器（后端按 key 判定） */
  isSlot?: boolean;
  /** 系统默认提示词（平台槽位或内置助手提示词；不支持删除，后端按 key 判定） */
  isSystemPrompt?: boolean;
  /** 草稿引用数（>0 时删除会被后端拦截） */
  referenceDraft?: number;
  /** 草稿锁定旧版本数（改版后这些草稿发布会被拦） */
  referenceDraftStale?: number;
  /** 已发布/归档快照引用数（正文已冻结，改删无影响） */
  referencePublished?: number;
  /** 引用明细：仅详情端点回填 */
  references?: AiPromptReference[];
}

export type AiPromptPayload = Partial<AiPrompt>;

/** 提示词分页筛选；isSlot 区分资产类别（true 仅平台槽位，false 仅提示词资产） */
export interface AiPromptListQuery extends PageQuery {
  isSlot?: boolean;
  keyword?: string;
  name?: string;
  promptKey?: string;
}

export interface AiPromptDeletePayload {
  ids: ID[];
  versions: number[];
}

/** 引用作用域：草稿 / 已发布 / 归档 */
export type AiPromptReferenceScope = 'Archived' | 'Draft' | 'Published';

export interface AiPromptReference {
  agentId: ID;
  agentKey: string;
  agentName: string;
  scope: AiPromptReferenceScope;
  /** 草稿锁定的提示词版本；已发布/归档为冻结版本号 */
  pinnedVersion?: null | number;
}

/** 平台槽位定义：列表打标、变量 chips、恢复内置正文的唯一来源 */
export interface AiPromptSlot {
  key: string;
  displayName: string;
  description: string;
  variables: string[];
  builtInContent: string;
}

/** 版本历史条目（正文仅最新版或点选版本回填） */
export interface AiPromptVersion {
  version: number;
  name: string;
  remark?: null | string;
  contentLength: number;
  createBy?: ID | null;
  createTime?: null | string;
  content?: null | string;
}

export interface AiPromptRollbackPayload {
  version: number;
  expectedVersion: number;
}
