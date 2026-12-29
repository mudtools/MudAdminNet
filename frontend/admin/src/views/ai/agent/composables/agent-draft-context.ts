import type {
  AiAgentConfigSchema,
  AiAgentDraftConfig,
  AiAgenticDepth,
  AiRetrievalMode,
} from '@/api/ai/agent/model';
import type { AiSkill, AiSkillBindInfo } from '@/api/ai/skill/model';
import type { ID } from '@/api/common';
import type {
  AiAgentBasicConfig,
  AiChatMode,
  AiChatStreamChunk,
  AiOrchestrationMode,
  AiWorkflowDsl,
} from '@mud/contracts/ai';
import type { Rule } from 'antdv-next/dist/form/types';

import type { ComputedRef, InjectionKey, Ref, WritableComputedRef } from 'vue';

import type { SkillCard } from '../skill-cards';

import { inject } from 'vue';

export type AgentDraftTranslate = (
  key: string,
  args?: Record<string, unknown>,
) => string;

/** 表单分组 Tab；字段较多，单页纵向滚动难以定位 */
export type AgentDraftTabKey =
  | 'basic'
  | 'interaction'
  | 'knowledge'
  | 'orchestration'
  | 'runtime'
  | 'skills';

/** 技能分类子页：业务工具 / 技能 / MCP 服务 */
export type AgentDraftSkillSubTab = 'mcp' | 'skills' | 'tools';

/** 草稿扁平表单：与后端 AiAgentDraftConfig 互转，关系字段全程保持字符串 ID */
export interface AgentDraftForm {
  agentKey: string;
  /** Agentic 检索深度 low/medium/high；仅 retrievalMode=agentic 生效 */
  agenticDepth: AiAgenticDepth;
  /** 治理配置：是否允许用户在对话页切换模型（默认允许） */
  allowModelOverride: boolean;
  backgroundImg: string;
  /** 会话工作模式：default / plan / ask（与编排 mode 相互独立） */
  chatMode: AiChatMode;
  commands: string[];
  description: string;
  /** 资产级图标（Iconify 名称，如 lucide:bot）；空串表示未设置 */
  icon: string;
  knowledgeIds: ID[];
  maxContextChars: number;
  maxMessages: number;
  maxOutputTokens: null | number;
  /** 子智能体引用最大深度（1–8；仅 hierarchical 生效，缺省 8） */
  maxReferenceDepth: null | number;
  mcpServerIds: string[];
  /** 智能体级长期记忆开关（与部署级开关取 AND） */
  memoryEnabled: boolean;
  /** 会话工作模式：single / hierarchical（与编排模式相互独立，不得复用） */
  mode: string;
  /** 编排模式：config 配置式（现状）/ graph 声明式 DAG */
  orchestrationMode: AiOrchestrationMode;
  /** graph 模式的编排图 DSL；config 模式为 null */
  workflow: AiWorkflowDsl | null;
  modelKey: string;
  name: string;
  noHitReply: string;
  openQuestions: string[];
  openScript: string;
  promptKey: string;
  promptVersion: null | number;
  questionRecommendEnabled: boolean;
  questionRecommendPrompt: string;
  /** 推理档位；空 = 不配置（沿用模型默认） */
  reasoningEffort: string;
  /** 思考输出粒度；空 = 不配置 */
  reasoningOutput: string;
  recallEnabled: boolean;
  /** 重排模型标识；空 = 不启用重排，直接使用融合顺序 */
  rerankModelKey: string;
  /** 检索模式：prefetch 预注入 / agentic 多步检索（默认 prefetch） */
  retrievalMode: AiRetrievalMode;
  /** 技能版本 ID（运行期按引用版本注入 skill_{name} 工具） */
  skillVersionIds: ID[];
  status: string;
  /** 严格无命中：true=返回兜底话术并短路模型/工具；false=继续通用回答 */
  strictNoHit: boolean;
  /** 已发布子智能体 ID（仅 hierarchical 生效；禁止自身/循环） */
  subAgentIds: ID[];
  temperature: null | number;
  threshold: number;
  toolNames: string[];
  topK: number;
  topP: null | number;
  /** 适用端（admin/biz/app 多选；落库为逗号串） */
  visibleDomains: string[];
}

export interface AgentModelOption {
  label: string;
  value: string;
}

export interface AgentMcpOption {
  endpoint: string;
  id: ID;
  name: string;
}

export interface AgentSubAgentOption {
  agentId: ID;
  name: string;
}

export interface SkillToolItem {
  description: string;
  displayName: string;
  granted: boolean;
  name: string;
  requiresGrant: boolean;
  toolKey: string;
}

export interface AgentPreviewPayload {
  agentVersionId: ID;
  previewAgentBasic: AiAgentBasicConfig;
  /** 编排试跑附加回调：把预览流式节点帧回传给画布做节点状态高亮 */
  onTrialStream?: (chunk: AiChatStreamChunk) => void;
}

/** Schema 约束键：数值区间与数组长度统一从后端 Schema 读取 */
export type AgentDraftSchemaConstraint =
  'maximum' | 'maxItems' | 'maxLength' | 'minimum';

/** 7 组选项的加载结果、派生卡片与绑定解析：只读状态 + 刷新动作 */
export interface AgentOptionsApi {
  readonly chatModelList: Ref<AgentModelOption[]>;
  readonly configSchema: Ref<AiAgentConfigSchema | undefined>;
  readonly filteredMcpCards: ComputedRef<SkillCard[]>;
  readonly filteredSkillCards: ComputedRef<SkillCard[]>;
  readonly filteredToolCards: ComputedRef<SkillCard[]>;
  readonly grantedSkillToolKeys: Ref<Set<string>>;
  readonly invalidMcpIds: ComputedRef<ID[]>;
  readonly invalidReferenceCount: ComputedRef<number>;
  readonly invalidSkillVersionIds: ComputedRef<ID[]>;
  readonly invalidSubAgentIds: ComputedRef<ID[]>;
  readonly maxContextExtra: ComputedRef<string>;
  readonly mcpCards: ComputedRef<SkillCard[]>;
  readonly mcpKeyword: Ref<string>;
  readonly mcpMax: ComputedRef<number>;
  readonly mcpServers: Ref<AgentMcpOption[]>;
  readonly modelOptions: ComputedRef<AgentModelOption[]>;
  readonly optionsReady: Ref<boolean>;
  readonly promptList: Ref<AgentModelOption[]>;
  readonly promptOptions: ComputedRef<AgentModelOption[]>;
  readonly rerankModelOptions: Ref<AgentModelOption[]>;
  readonly rerankOptions: ComputedRef<AgentModelOption[]>;
  readonly resolvedSkillBindingIds: Ref<string[]>;
  readonly schemaItemLimit: (
    path: string[],
    field: string,
    key: 'maxLength',
    fallback: number,
  ) => number;
  readonly schemaLimit: (
    path: string[],
    field: string,
    key: AgentDraftSchemaConstraint,
    fallback: number,
  ) => number;
  readonly schemaProperty: (
    ...path: string[]
  ) => AiAgentConfigSchema | undefined;
  readonly skillBindInfos: Ref<Record<string, AiSkillBindInfo>>;
  readonly skillCards: ComputedRef<SkillCard[]>;
  readonly skillGrantReady: Ref<boolean>;
  readonly skillKeyword: Ref<string>;
  readonly skillKeys: WritableComputedRef<string[]>;
  readonly skillMax: ComputedRef<number>;
  readonly skillSubTabOptions: ComputedRef<
    { label: string; value: AgentDraftSkillSubTab }[]
  >;
  readonly skillTabLabels: ComputedRef<{
    mcp: string;
    skills: string;
    tools: string;
  }>;
  readonly skillTools: Ref<SkillToolItem[]>;
  readonly skillVersionSkillMap: ComputedRef<Map<string, string>>;
  readonly skills: Ref<AiSkill[]>;
  readonly subAgentOptions: ComputedRef<{ label: string; value: string }[]>;
  readonly subAgents: Ref<AgentSubAgentOption[]>;
  readonly toolCards: ComputedRef<SkillCard[]>;
  readonly toolKeyword: Ref<string>;
  readonly toolMax: ComputedRef<number>;
  readonly topPMin: ComputedRef<number>;
  readonly clearInvalidReferences: () => void;
  readonly loadOptions: () => Promise<void>;
  readonly refreshPrompts: () => Promise<void>;
  readonly resetSearch: () => void;
  readonly resolveSkillBindings: () => Promise<void>;
  readonly upgradeSkill: (card: SkillCard) => void;
}

/** 壳注入的外部动作：草稿 composable 只回调，不持有弹窗 API */
export interface AgentDraftCallbacks {
  close: () => Promise<unknown>;
  lock: (locked: boolean) => void;
  onPublish: (agentId: ID) => void;
  onReload: () => void;
}

/** 草稿保存结果：页面自动保存与手动保存共用，不吞掉结果 */
export interface AgentDraftSaveOutcome {
  agentId?: ID;
  agentVersionId?: ID;
  /** 乐观锁冲突（601） */
  conflict: boolean;
  created: boolean;
  ok: boolean;
}

/** 保存选项：向导/自动保存可跳过整表校验或关闭动作 */
export interface AgentDraftSaveOptions {
  close?: boolean;
  publishGuide?: boolean;
  validate?: boolean;
}

/** 草稿状态与动作：Tab 组件与壳共用同一份实例 */
export interface AgentDraftApi {
  readonly activeTab: Ref<AgentDraftTabKey>;
  readonly agentVersionId: Ref<ID | undefined>;
  readonly assetVersion: Ref<number | undefined>;
  /** 当前编辑的资产主键（新建为 undefined），供选项过滤自身引用 */
  readonly currentAgentId: Ref<ID | undefined>;
  readonly draftVersion: Ref<number | undefined>;
  readonly applyConfig: (
    json?: null | string,
    knowledgeIds?: ID[],
    mcpServerIds?: string[],
    subAgentIds?: ID[],
    skillVersionIds?: ID[],
  ) => void;
  // 模板 ref 回调入参是 Vue VNodeRef 联合类型，这里用 unknown 承接后在实现内收敛
  readonly bindForm: (instance: unknown) => void;
  readonly bindFormBody: (element: unknown) => void;
  readonly buildConfig: () => AiAgentDraftConfig;
  readonly confirm: () => Promise<void>;
  readonly saveDraft: (
    options?: AgentDraftSaveOptions,
  ) => Promise<AgentDraftSaveOutcome>;
  readonly contextRules: ComputedRef<Rule[]>;
  readonly dirty: ComputedRef<boolean>;
  readonly domainOptions: ComputedRef<{ label: string; value: string }[]>;
  readonly form: AgentDraftForm;
  readonly formRules: ComputedRef<
    Partial<Record<keyof AgentDraftForm, Rule[]>>
  >;
  readonly handleRecallChange: (checked: boolean) => void;
  readonly isBuiltIn: Ref<boolean>;
  readonly isUpdate: Ref<boolean>;
  readonly loading: Ref<boolean>;
  /** 把当前表单视为已保存基线：模板预填等程序写入不应触发自动保存 */
  readonly markPristine: () => void;
  readonly numericRules: ComputedRef<Record<string, Rule[]>>;
  readonly open: (
    agentId: ID | undefined,
    close: () => Promise<unknown>,
  ) => Promise<void>;
  readonly openPreview: (sink: (payload: AgentPreviewPayload) => void) => void;
  readonly orchestrationAdvancedOpen: Ref<string[]>;
  readonly promptCreated: (promptKey?: string) => Promise<void>;
  readonly resetPromptVersion: () => void;
  readonly runtimeAdvancedOpen: Ref<string[]>;
  readonly saving: Ref<boolean>;
  readonly setKnowledgeIds: (
    value: null | string | string[] | undefined,
  ) => void;
  readonly skillSubTab: Ref<AgentDraftSkillSubTab>;
  readonly title: ComputedRef<string>;
  readonly validationError: Ref<string>;
}

/** 弹窗同树上下文：Tab 组件只注入这里，不直接依赖壳的装配顺序 */
export interface AgentDraftContextValue {
  createPrompt: () => void;
  draft: AgentDraftApi;
  form: AgentDraftForm;
  options: AgentOptionsApi;
  t: AgentDraftTranslate;
}

export const AGENT_DRAFT_CONTEXT_KEY: InjectionKey<AgentDraftContextValue> =
  Symbol('mud-admin-agent-draft');

export function useAgentDraftContext(): AgentDraftContextValue {
  const context = inject(AGENT_DRAFT_CONTEXT_KEY);
  if (!context) {
    throw new Error(
      'AgentDraft context missing; use draft Tab components inside AgentDraftModal.',
    );
  }
  return context;
}
