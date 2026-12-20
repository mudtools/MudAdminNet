import type { ID, PageQuery } from '@/api/common';

/** 技能状态：0 启用 / 1 停用（与后端 SysAiSkill 一致） */
export type AiSkillStatus = '0' | '1';

/** 技能版本来源：与后端 AiSkillVersionSources 一致 */
export type AiSkillVersionSource = 'Edit' | 'Rollback' | 'Upload';

/**
 * 技能结构化元数据（frontmatter 可选字段，随版本快照冻结）。
 * 与后端 AiSkillMetadataDto 对齐；空数组表示未声明。
 */
export interface AiSkillMetadata {
  boundTools: string[];
  intents: string[];
  mcpServerIds: string[];
  priority: number;
  requiredPermissions: string[];
  tags: string[];
  variables: string[];
  /** 技能自述版本（仅展示用，区别于平台 version_no） */
  version?: null | string;
}

/** 资源清单条目（路径 + 字节数 + 摘要） */
export interface AiSkillResourceSummary {
  bytes: number;
  path: string;
  summary?: null | string;
}

/** 文本资源预览（仅白名单文本扩展名） */
export interface AiSkillResourceContent {
  bytes: number;
  content: string;
  path: string;
}

/**
 * 版本依赖诊断（声明合法但当前不可用，只提示不拒绝）。
 * 与后端 AiSkillDependencyDiagnosticsDto 对齐。
 */
export interface AiSkillDependencyDiagnostics {
  missingTools: string[];
  missingPermissions: string[];
  unavailableMcpServers: string[];
}

/** 技能资产视图（行 = 技能 + 最新版本摘要） */
export interface AiSkill {
  activeReferenceCount: number;
  createTime?: string;
  description: string;
  id: ID;
  latestVersionId: ID;
  latestVersionNo: number;
  name: string;
  remark?: null | string;
  resourceCount: number;
  sha256: string;
  sizeBytes: number;
  status: AiSkillStatus;
  updateTime?: null | string;
  versionCount: number;
}

/** 技能列表查询（真分页；时间区间走 params，后端按半开 [begin, end) 解释） */
export interface AiSkillListQuery extends PageQuery {
  name?: string;
  params?: { beginTime?: string; endTime?: string };
  status?: '-1' | AiSkillStatus;
}

/** 技能上传结果 */
export interface AiSkillUploadResult {
  /** false = 内容与既有版本一致（幂等命中，未新建版本行） */
  created: boolean;
  message: string;
  name: string;
  skillId: ID;
  versionId: ID;
  versionNo: number;
}

/** 批量启停入参（只作用于技能资产） */
export interface AiSkillStatusPayload {
  ids: ID[];
  status: AiSkillStatus;
}

/** 在线编辑生成新版本入参 */
export interface AiSkillEditPayload {
  baseVersionId: ID;
  content: string;
  description: string;
  /** 元数据为空对象时清空声明；缺省表示继承基准版本 */
  metadata?: AiSkillMetadata;
  remark?: string;
}

/** 回滚生成新版本入参 */
export interface AiSkillRollbackPayload {
  baseVersionId: ID;
  remark?: string;
  targetVersionId: ID;
}

/** 版本历史条目（同一技能下的单个版本快照） */
export interface AiSkillVersion {
  activeReferenceCount: number;
  createBy?: null | string;
  createTime?: string;
  description: string;
  id: ID;
  isLatest: boolean;
  remark?: null | string;
  resourceCount: number;
  sha256: string;
  sizeBytes: number;
  source: AiSkillVersionSource;
  versionNo: number;
}

/** 版本详情（含正文与资源明细） */
export interface AiSkillVersionDetail {
  activeReferenceCount: number;
  content: string;
  createBy?: null | string;
  createTime?: string;
  description: string;
  id: ID;
  isLatest: boolean;
  remark?: null | string;
  metadata?: AiSkillMetadata | null;
  /** 依赖可用性诊断；全空数组表示无缺失 */
  dependency?: AiSkillDependencyDiagnostics | null;
  resourceDetails: AiSkillResourceSummary[];
  sha256: string;
  sizeBytes: number;
  skillId: ID;
  skillName: string;
  source: AiSkillVersionSource;
  versionNo: number;
}

/** 技能效果指标（区间 [begin, end)，会话按 ID 去重） */
export interface AiSkillMetrics {
  guidedToolCallCount: number;
  loadCount: number;
  sessionCount: number;
  skillId: ID;
  trimmedCount: number;
}

/** 技能指标查询（时间区间走 params，后端按半开 [begin, end) 解释） */
export interface AiSkillMetricsQuery {
  params?: { beginTime?: string; endTime?: string };
}

/** 引用影响面条目（含技能版本号与智能体版本状态） */
export interface AiSkillReference {
  agentId: ID;
  agentKey?: null | string;
  agentName: string;
  agentVersionId: ID;
  agentVersionNo: number;
  agentVersionStatus: string;
  skillVersionId: ID;
  skillVersionNo: number;
}

/** 已绑定技能版本解析结果 */
export interface AiSkillBindInfo {
  deleted: boolean;
  description: string;
  latestVersionId?: ID | null;
  latestVersionNo?: null | number;
  skillId: ID;
  skillName: string;
  skillStatus: '' | AiSkillStatus;
  versionId: ID;
  versionNo: number;
}
