import type { AiAgentDraftConfig } from '@/api/ai/agent/model';
import type { ID } from '@/api/common';
import type { AiOrchestrationMode, AiWorkflowDsl } from '@mud/contracts/ai';

import type { AgentDraftForm } from './agent-draft-context';

export function getDefaultValues(): AgentDraftForm {
  return {
    visibleDomains: ['admin'],
    mode: 'single',
    orchestrationMode: 'config',
    workflow: null,
    chatMode: 'default',
    subAgentIds: [],
    skillVersionIds: [],
    agentKey: '',
    backgroundImg: '',
    icon: '',
    name: '',
    description: '',
    status: '0',
    modelKey: '',
    promptKey: '',
    promptVersion: null,
    temperature: null,
    topP: null,
    maxOutputTokens: null,
    reasoningEffort: '',
    reasoningOutput: '',
    knowledgeIds: [],
    mcpServerIds: [],
    memoryEnabled: true,
    allowModelOverride: true,
    recallEnabled: true,
    strictNoHit: false,
    rerankModelKey: '',
    retrievalMode: 'prefetch',
    agenticDepth: 'medium',
    topK: 5,
    threshold: 0.2,
    noHitReply: '',
    toolNames: [],
    maxMessages: 20,
    maxContextChars: 24_000,
    maxReferenceDepth: 8,
    openScript: '',
    openQuestions: [],
    commands: [],
    questionRecommendEnabled: true,
    questionRecommendPrompt: '',
  };
}

/** 编排模式归一：仅 graph 视为图模式，其余（含缺省/未知）按 config 处理 */
function normalizeOrchestrationMode(
  value?: null | string,
): AiOrchestrationMode {
  return value === 'graph' ? 'graph' : 'config';
}

/**
 * DSL 深拷贝到表单：表单编辑直接改对象引用，必须与解析出的快照脱钩，
 * 避免「未保存就污染已加载配置」。layout/variables 一并复制。
 */
function cloneWorkflow(value?: AiWorkflowDsl | null): AiWorkflowDsl | null {
  if (!value) {
    return null;
  }
  return {
    schemaVersion: value.schemaVersion,
    nodes: value.nodes.map((node) => ({
      ...node,
      params: node.params ? { ...node.params } : (node.params ?? null),
    })),
    edges: value.edges.map((edge) => ({ ...edge })),
    variables: value.variables
      ? Object.fromEntries(
          Object.entries(value.variables).map(([key, item]) => [
            key,
            { ...item },
          ]),
        )
      : (value.variables ?? null),
    layout: value.layout
      ? Object.fromEntries(
          Object.entries(value.layout).map(([key, item]) => [key, { ...item }]),
        )
      : (value.layout ?? null),
  };
}

/** 逗号串 → 多选值；空/异常一律回落 admin（与后端默认一致） */
export function parseVisibleDomains(value?: null | string): string[] {
  const items = (value ?? '')
    .split(',')
    .map((item) => item.trim())
    .filter(Boolean);
  return items.length > 0 ? items : ['admin'];
}

/*
 * 快照/草稿 JSON → 扁平表单（缺字段回退默认值，避免历史配置缺键导致整表空白）
 * refs 以关系表回填值为准：快照 JSON 不保存知识/MCP/子智能体/技能版本 ID。
 */
export function applyAgentConfig(
  form: AgentDraftForm,
  json?: null | string,
  knowledgeIds?: ID[],
  mcpServerIds?: string[],
  subAgentIds?: ID[],
  skillVersionIds?: ID[],
) {
  const defaults = getDefaultValues();
  const parentFields = {
    agentKey: form.agentKey,
    name: form.name,
    description: form.description,
    // 图标是资产级字段（不随版本快照），应用快照时必须原样保留
    icon: form.icon,
    status: form.status,
    visibleDomains: form.visibleDomains,
  };
  const relationFields = {
    knowledgeIds: (knowledgeIds ?? form.knowledgeIds).map((id) => String(id)),
    mcpServerIds: mcpServerIds ?? form.mcpServerIds,
    subAgentIds: (subAgentIds ?? form.subAgentIds).map((id) => String(id)),
    skillVersionIds: (skillVersionIds ?? form.skillVersionIds).map((id) =>
      String(id),
    ),
  };
  if (!json) {
    Object.assign(form, defaults, parentFields, relationFields);
    return;
  }
  let config: AiAgentDraftConfig;
  try {
    const parsed: unknown = JSON.parse(json);
    if (!parsed || typeof parsed !== 'object' || Array.isArray(parsed)) {
      throw new Error('config must be a JSON object');
    }
    config = parsed as AiAgentDraftConfig;
  } catch {
    Object.assign(form, defaults, parentFields, relationFields);
    return;
  }
  Object.assign(form, {
    ...defaults,
    ...parentFields,
    modelKey: config.modelKey ?? '',
    promptKey: config.prompt?.promptKey ?? '',
    promptVersion: config.prompt?.version ?? null,
    temperature: config.parameters?.temperature ?? null,
    topP: config.parameters?.topP ?? null,
    maxOutputTokens: config.parameters?.maxOutputTokens ?? null,
    reasoningEffort: config.parameters?.reasoningEffort ?? '',
    reasoningOutput: config.parameters?.reasoningOutput ?? '',
    knowledgeIds: (knowledgeIds ?? config.knowledge?.ids ?? []).map((id) =>
      String(id),
    ),
    mcpServerIds: mcpServerIds ?? config.skills?.mcpServerIds ?? [],
    subAgentIds: (subAgentIds ?? []).map((id) => String(id)),
    skillVersionIds: (skillVersionIds ?? []).map((id) => String(id)),
    recallEnabled: config.knowledge?.recallEnabled ?? defaults.recallEnabled,
    strictNoHit: config.knowledge?.strictNoHit ?? defaults.strictNoHit,
    rerankModelKey: config.knowledge?.rerankModelKey ?? '',
    retrievalMode: config.knowledge?.retrievalMode ?? defaults.retrievalMode,
    agenticDepth: config.knowledge?.agenticDepth ?? defaults.agenticDepth,
    topK: config.knowledge?.topK ?? defaults.topK,
    threshold: config.knowledge?.threshold ?? defaults.threshold,
    noHitReply: config.knowledge?.noHitReply ?? '',
    toolNames: config.skills?.toolNames ?? [],
    mode: config.mode ?? 'single',
    orchestrationMode: normalizeOrchestrationMode(config.orchestrationMode),
    workflow: cloneWorkflow(config.workflow),
    maxMessages: config.orchestration?.maxMessages ?? defaults.maxMessages,
    maxContextChars:
      config.orchestration?.maxContextChars ?? defaults.maxContextChars,
    maxReferenceDepth:
      config.orchestration?.maxReferenceDepth ?? defaults.maxReferenceDepth,
    openScript: config.basic?.openScript ?? '',
    backgroundImg: config.basic?.backgroundImg ?? '',
    chatMode: config.basic?.chatMode ?? defaults.chatMode,
    openQuestions: config.basic?.openQuestions ?? [],
    commands: config.basic?.commands ?? [],
    questionRecommendEnabled: config.basic?.questionRecommend?.enabled ?? true,
    questionRecommendPrompt: config.basic?.questionRecommend?.prompt ?? '',
    memoryEnabled: config.basic?.memory?.enabled ?? true,
    allowModelOverride:
      config.governance?.allowModelOverride ?? defaults.allowModelOverride,
  });
}

/** 扁平表单 → 后端 AiAgentDraftConfig（编排模式 single / hierarchical 均原样提交） */
export function buildAgentConfig(form: AgentDraftForm): AiAgentDraftConfig {
  return {
    mode: form.mode || 'single',
    // graph 才携带 DSL；config 模式恒为 null，避免运行期分流误判
    orchestrationMode: form.orchestrationMode,
    workflow: form.orchestrationMode === 'graph' ? form.workflow : null,
    modelKey: form.modelKey,
    prompt: {
      promptKey: form.promptKey,
      version: form.promptVersion ?? null,
    },
    parameters: {
      temperature: form.temperature,
      topP: form.topP,
      maxOutputTokens: form.maxOutputTokens,
      reasoningEffort: form.reasoningEffort || null,
      reasoningOutput: form.reasoningOutput || null,
    },
    knowledge: {
      recallEnabled: form.recallEnabled,
      strictNoHit: form.strictNoHit,
      topK: form.topK,
      threshold: form.threshold,
      noHitReply: form.noHitReply.trim() || null,
      rerankModelKey: form.rerankModelKey.trim() || null,
      retrievalMode: form.retrievalMode,
      agenticDepth: form.agenticDepth,
      ids: form.knowledgeIds.map((id) => String(id)),
    },
    skills: {
      toolNames: form.toolNames,
      mcpServerIds: form.mcpServerIds,
      skillVersionIds: form.skillVersionIds.map((id) => String(id)),
    },
    orchestration: {
      maxMessages: form.maxMessages,
      maxContextChars: form.maxContextChars,
      maxReferenceDepth: form.maxReferenceDepth,
      subAgentIds: form.subAgentIds.map((id) => String(id)),
    },
    basic: {
      openScript: form.openScript.trim() || null,
      backgroundImg: form.backgroundImg.trim() || null,
      chatMode: form.chatMode,
      openQuestions: form.openQuestions,
      commands: form.commands,
      questionRecommend: {
        enabled: form.questionRecommendEnabled,
        prompt: form.questionRecommendPrompt.trim() || null,
      },
      memory: {
        enabled: form.memoryEnabled,
      },
    },
    governance: {
      allowModelOverride: form.allowModelOverride,
    },
  };
}
