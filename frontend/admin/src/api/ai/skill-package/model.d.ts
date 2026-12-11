import type { PageQuery } from '@/api/common';

/** 技能包状态：0 启用 / 1 停用（与后端 SysAiSkillPackage 一致） */
export type AiSkillPackageStatus = '0' | '1';

/**
 * 技能包治理作用域（与后端 AiSkillScopes 一致）：
 * package = 整包（该技能名下全部未删除版本，列表/卡片默认）；version = 仅单个版本（版本抽屉）。
 */
export type AiSkillScope = 'package' | 'version';

/** 资源清单条目（路径 + 字节数 + 摘要；详情接口返回） */
export interface AiSkillResourceSummary {
  path: string;
  bytes: number;
  summary?: null | string;
}

/**
 * AI 技能包读模型（后端 AiSkillPackageVo）：一行 = 一个版本行。
 * Content / ResourceDetails 仅详情接口填充，列表场景为 undefined。
 */
export interface AiSkillPackage {
  id: string;
  name: string;
  /** 该行版本号；发布快照按引用版本行 ID 精确读取 */
  version: number;
  description: string;
  status: AiSkillPackageStatus;
  /** 资源路径清单 */
  resources: string[];
  createTime?: string;
  updateTime?: string;
  sha256: string;
  sizeBytes: number;
  /** 同名版本总数（列表聚合展示；详情场景为 1） */
  versionCount?: number;
  remark?: null | string;
  content?: null | string;
  resourceDetails?: AiSkillResourceSummary[];
}

/** 技能包列表筛选（真分页；时间区间走 params[beginTime] / params[endTime]，后端按半开 [begin, end) 解释） */
export interface AiSkillPackageListQuery extends PageQuery {
  name?: string;
  status?: '-1' | AiSkillPackageStatus;
  params?: { beginTime?: string; endTime?: string };
}

/** 技能包上传结果（后端 AiSkillUploadResult） */
export interface AiSkillUploadResult {
  id: string;
  name: string;
  version: number;
  /** false = 内容与既有版本一致（幂等命中，未新建版本行） */
  created: boolean;
  message: string;
}

/** 批量启停入参 */
export interface AiSkillPackageStatusPayload {
  ids: string[];
  status: AiSkillPackageStatus;
  /** 作用域：缺省 package（整包）；版本抽屉传 version */
  scope?: AiSkillScope;
}

/** 版本历史条目（同一技能名下的单个版本行） */
export interface AiSkillVersion {
  id: string;
  version: number;
  status: AiSkillPackageStatus;
  sizeBytes: number;
  sha256: string;
  remark?: null | string;
  createTime?: string;
  isLatest: boolean;
}

/** 引用影响面条目（哪些智能体的哪些版本绑定） */
export interface AiSkillReference {
  agentId: string;
  agentName: string;
  versionNo: number;
  status: string;
}
