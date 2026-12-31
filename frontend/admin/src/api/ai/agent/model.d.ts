import type { ID } from '@/api/common';
import type { AiOrchestrationMode, AiWorkflowDsl } from '@mud/contracts/ai';

/** 智能体状态：0 启用 / 1 停用（与后端 SysAiAgent 一致） */
export type AiAgentStatus = '0' | '1';

/** 智能体版本状态（与后端 SysAiAgentVersion 常量一致） */
export type AiAgentVersionStatus = 'Archived' | 'Draft' | 'Published';

/** 草稿引用的提示词；version 为提示词乐观锁版本 */
export interface AiAgentPromptReference {
  promptKey: string;
  version?: null | number;
}

/** 冻结的模型采样参数；null / 缺省表示使用模型资产当前默认值 */
export interface AiAgentModelParameters {
  maxOutputTokens?: null | number;
  temperature?: null | number;
  topP?: null | number;
  /** 推理档位：none/low/medium/high/extra_high；null = 沿用模型默认 */
  reasoningEffort?: null | string;
  /** 思考输出粒度：none/summary/full；null = 沿用模型默认 */
  reasoningOutput?: null | string;
}

/** 知识召回配置；ids 仅用于草稿入参与已有引用保留，发布快照以关系表为准 */
export interface AiAgentKnowledgeConfig {
  ids?: ID[] | null;
  noHitReply?: null | string;
  /** 关闭后完全不检索，不注入任何提示 */
  recallEnabled: boolean;
  /** 严格无命中：直接返回兜底话术并跳过模型/工具；关闭则继续走通用回答 */
  strictNoHit: boolean;
  /** Rerank 模型标识（模型管理中类型为 Rerank 且启用）；空 = 不做重排 */
  rerankModelKey?: null | string;
  threshold: number;
  topK: number;
  /**
   * 检索模式：prefetch 准备阶段单次预注入（现状）/ agentic 检索工具化多步检索。
   * 缺省 prefetch；运行期受部署开关 Ai:Rag:AgenticRetrievalEnabled 总闸约束。
   */
  retrievalMode?: AiRetrievalMode | null;
  /** Agentic 检索深度 low/medium/high，缺省 medium，仅 agentic 模式生效 */
  agenticDepth?: AiAgenticDepth | null;
}

/** 检索模式（与后端 AiRetrievalModes 对齐） */
export type AiRetrievalMode = 'agentic' | 'prefetch';

/** Agentic 检索深度（与后端 AiAgenticDepths 对齐） */
export type AiAgenticDepth = 'high' | 'low' | 'medium';

export type AiAgentPublishIssueLevel = 'blocking' | 'warning';

/**
 * 发布体检问题（后端 AiAgentPublishIssue）：graph 编译问题携带节点 id + 字段，
 * 供前端按二元组回显定位；config 模式规则可能只给全局信息。
 */
export interface AiAgentPublishIssue {
  code: string;
  level: AiAgentPublishIssueLevel;
  message: string;
  nodeId?: null | string;
  field?: null | string;
}

export interface AiAgentPublishCheckResult {
  issues: AiAgentPublishIssue[];
}

/** 工具、MCP 服务与技能版本标识；不保存实时发现的工具明细 */
export interface AiAgentSkillsConfig {
  mcpServerIds?: null | string[];
  /** 技能版本 ID（草稿/快照），运行期按引用版本读取；空数组 = 未绑定 */
  skillVersionIds?: ID[] | null;
  toolNames?: null | string[];
}

/** 编排预算与子智能体引用 */
export interface AiAgentOrchestrationConfig {
  maxContextChars: number;
  maxMessages: number;
  /** 子智能体引用最大深度（1–8，缺省 8；仅 hierarchical 生效） */
  maxReferenceDepth?: null | number;
  /** 已发布子智能体 ID；禁止自身与循环引用（发布体检校验） */
  subAgentIds?: ID[] | null;
}

/**
 * 智能体基础交互配置、追问配置与治理配置的唯一来源在 `@mud/contracts/ai`
 * （对话页首屏卡片与服务端契约共用，禁止本地再声明一份）。
 */
export type {
  AiAgentBasicConfig,
  AiAgentGovernanceConfig,
  AiAgentQuestionRecommend,
} from '@mud/contracts/ai';

/** 智能体草稿配置（后端 AiAgentDraftConfig） */
export interface AiAgentDraftConfig {
  basic?: AiAgentBasicConfig | null;
  governance?: AiAgentGovernanceConfig | null;
  knowledge?: AiAgentKnowledgeConfig | null;
  /** 会话工作模式：single / hierarchical；与编排模式相互独立，不得复用 */
  mode: string;
  modelKey: string;
  /**
   * 编排模式：config 单 Agent 配置式 / graph 声明式 DAG。
   * 缺省 config；graph 时 workflow 必须非空，随草稿保存与发布快照冻结。
   */
  orchestrationMode?: AiOrchestrationMode | null;
  orchestration?: AiAgentOrchestrationConfig | null;
  parameters?: AiAgentModelParameters | null;
  prompt?: AiAgentPromptReference | null;
  skills?: AiAgentSkillsConfig | null;
  /** graph 模式 DSL；config 模式为 null */
  workflow?: AiWorkflowDsl | null;
}

/** 智能体视图（后端 SysAiAgentVo） */
export interface AiAgent {
  agentKey: string;
  createTime?: string;
  description?: null | string;
  /** 资产级图标（Iconify 名称）；null/缺省表示未设置，展示端回退统一机器人图标 */
  icon?: null | string;
  draftVersionId?: ID | null;
  id: ID;
  isBuiltIn: boolean;
  name: string;
  /** 编排模式摘要（草稿优先、否则已发布快照；缺省 config） */
  orchestrationMode?: AiOrchestrationMode | null;
  /** 编排图节点数摘要（非 graph 或未建图为 0） */
  workflowNodeCount?: null | number;
  publishedVersionId?: ID | null;
  publishedVersionNo?: null | number;
  status: string;
  updateTime?: string;
  version?: null | number;
  /** 适用端（逗号分隔：admin/biz/app）；发布后仍可调整，立即影响对话页可见性 */
  visibleDomains?: string;
}

/** 智能体版本视图（后端 SysAiAgentVersionVo） */
export interface AiAgentVersion {
  agentId: ID;
  configHash: string;
  configJson: string;
  createTime?: string;
  id: ID;
  knowledgeIds: ID[];
  /** 子智能体引用（关系表回填，升序）；快照 JSON 不保存 ID */
  subAgentIds: ID[];
  /** 技能版本引用（关系表回填，升序）；快照 JSON 不保存 ID */
  skillVersionIds: ID[];
  mcpServerIds: string[];
  publishedAt?: null | string;
  status: string;
  updateTime?: string;
  versionNo: number;
  version?: null | number;
}

/** 新增/修改智能体基础信息（agentKey 创建后不可修改） */
export interface AiAgentPayload {
  agentKey?: string;
  description?: null | string;
  icon?: null | string;
  id?: ID;
  name?: string;
  status?: string;
  version?: null | number;
  /** 适用端（逗号分隔：admin/biz/app） */
  visibleDomains?: null | string;
}

/** 保存草稿入参：config 与后端 SysAiAgentDraftBo 对齐 */
export interface AiAgentDraftPayload {
  agentId?: ID;
  agentKey?: string;
  agentVersionId?: ID | null;
  config?: AiAgentDraftConfig;
  description?: null | string;
  draftVersion?: null | number;
  icon?: null | string;
  knowledgeIds?: ID[] | null;
  name?: string;
  status?: string;
  version?: null | number;
  /** 适用端（逗号分隔：admin/biz/app；空值保持原值） */
  visibleDomains?: null | string;
}

/** 草稿保存结果（后端 SysAiAgentDraftResult）；draftVersion/assetVersion 为乐观锁版本 */
export interface AiAgentDraftResult {
  agentId: ID;
  agentVersionId: ID;
  versionNo: number;
  draftVersion?: number;
  assetVersion?: number;
}

/**
 * 「从模板创建」套用返回的预填载荷（后端 SysAiAgentDraftBo）。
 * 服务端不落库：前端携带该载荷调用既有 POST ai/agent/draft。
 */
export interface AiAgentDraftPrefill {
  agentId?: ID | null;
  agentKey?: null | string;
  name?: null | string;
  description?: null | string;
  icon?: null | string;
  status?: null | string;
  visibleDomains?: null | string;
  version?: null | number;
  agentVersionId?: ID | null;
  draftVersion?: null | number;
  config?: AiAgentDraftConfig | null;
  configJson?: null | string;
  knowledgeIds?: ID[] | null;
}

/** 发布入参：agentVersionId 指向要发布的草稿版本 */
export interface AiAgentPublishPayload {
  agentVersionId: ID;
  version?: null | number;
}

/** 删除入参：versions 必须与 ids 一一对应（后端强校验长度） */
export interface AiAgentDeletePayload {
  ids: ID[];
  versions: number[];
}

/** 版本配置语义差异；数组作为整体比较，路径使用稳定 JSON Path */
export interface AiAgentConfigDiff {
  path: string;
  type: 'added' | 'changed' | 'removed';
  before?: unknown;
  after?: unknown;
}

export interface AiAgentVersionCompareResult {
  baseVersionId: ID;
  baseVersionNo: number;
  baseConfigHash: string;
  targetVersionId: ID;
  targetVersionNo: number;
  targetConfigHash: string;
  differences: AiAgentConfigDiff[];
}

export interface AiAgentRollbackPayload {
  agentVersion: number;
  sourceVersionId: ID;
}

export interface AiAgentArchivePayload {
  agentVersionId: ID;
  version: number;
}

export interface AiAgentDiscardDraftPayload {
  agentVersionId: ID;
  version: number;
}

interface AiAgentJsonSchema {
  [key: string]: unknown;
  enum?: unknown[];
  exclusiveMinimum?: number;
  items?: AiAgentJsonSchema;
  maximum?: number;
  maxItems?: number;
  maxLength?: number;
  minimum?: number;
  minItems?: number;
  minLength?: number;
  properties?: Record<string, AiAgentJsonSchema>;
}

export type AiAgentConfigSchema = AiAgentJsonSchema;
