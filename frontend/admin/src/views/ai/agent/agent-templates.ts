/**
 * 预置智能体模板（docs/PRD/PRD-33 §8.5）：<b>只在前端</b>，不入库、不被运行时引用。
 *
 * 模板是「完整配置预设 + 可自由修改」的本地常量：套用后写进草稿表单，
 * 发布快照只会保存用户最终编辑的结果，模板本身不产生任何后端端点调用。
 * 文案全部走词条（`pages.ai.agent.templates.*` 与 `pages.ai.prompt.templates.*`）。
 */
import type { AiRetrievalToolName } from '@mud/contracts/ai';

import type {
  AgentDraftForm,
  AgentDraftTranslate,
} from './composables/agent-draft-context';

export interface AiAgentTemplatePrompt {
  /** 建议创建的提示词标识；已存在则直接选中 */
  key: string;
  nameKey: string;
  contentKey: string;
}

export interface AiAgentTemplate {
  /** 模板标识（前端内部用，稳定不翻译） */
  id: string;
  /** 卡片名称（复用提示词模板词条，避免同一文案两处维护） */
  nameKey: string;
  /** 场景说明（模板选择器副标题） */
  sceneKey: string;
  prompt: AiAgentTemplatePrompt;
  retrievalMode: 'agentic' | 'prefetch';
  agenticDepth: 'high' | 'low' | 'medium';
  toolNames: AiRetrievalToolName[];
  sampling?: {
    maxOutputTokens?: null | number;
    temperature?: null | number;
  };
  /** 模型选择建议文案（模板卡片展示，不写死具体模型标识） */
  modelHintKey: string;
  /** 暂缓模板：仅展示不可用 */
  pending?: boolean;
}

const prefix = 'pages.ai.prompt.templates';

export const agentTemplates: AiAgentTemplate[] = [
  {
    id: 'knowledge-qa',
    nameKey: `${prefix}.ragAnswer.name`,
    sceneKey: `${prefix}.ragAnswer.scene`,
    prompt: {
      key: 'rag.answer',
      nameKey: `${prefix}.ragAnswer.name`,
      contentKey: `${prefix}.ragAnswer.content`,
    },
    retrievalMode: 'agentic',
    agenticDepth: 'medium',
    toolNames: ['search_knowledge', 'read_chunk'],
    sampling: { temperature: 0.3 },
    modelHintKey: 'pages.ai.agent.templateModelHint',
  },
  {
    id: 'deep-research',
    nameKey: `${prefix}.deepResearch.name`,
    sceneKey: `${prefix}.deepResearch.scene`,
    prompt: {
      key: 'deep.research',
      nameKey: `${prefix}.deepResearch.name`,
      contentKey: `${prefix}.deepResearch.content`,
    },
    retrievalMode: 'agentic',
    agenticDepth: 'high',
    toolNames: [
      'search_knowledge',
      'read_chunk',
      'list_documents',
      'get_document_outline',
    ],
    sampling: { maxOutputTokens: 8192, temperature: 0.4 },
    modelHintKey: 'pages.ai.agent.templateModelHint',
  },
  {
    id: 'structured-extract',
    nameKey: `${prefix}.extract.name`,
    sceneKey: `${prefix}.extract.scene`,
    prompt: {
      key: 'extract.structured',
      nameKey: `${prefix}.extract.name`,
      contentKey: `${prefix}.extract.content`,
    },
    // 结构化抽取走预注入即可（PRD §8.5：prefetch 或 agentic·low，工具 read_chunk）；
    // 如资料分散可改「多步检索 · 低」，此时 read_chunk 会随 agentic 挂载生效
    retrievalMode: 'prefetch',
    agenticDepth: 'low',
    toolNames: ['read_chunk'],
    sampling: { temperature: 0.1 },
    modelHintKey: 'pages.ai.agent.templateModelHint',
  },
  {
    id: 'customer-service',
    nameKey: `${prefix}.service.name`,
    sceneKey: `${prefix}.service.scene`,
    prompt: {
      key: 'chat.service',
      nameKey: `${prefix}.service.name`,
      contentKey: `${prefix}.service.content`,
    },
    retrievalMode: 'agentic',
    agenticDepth: 'low',
    toolNames: ['search_knowledge'],
    sampling: { temperature: 0.6 },
    modelHintKey: 'pages.ai.agent.templateModelHint',
  },
];

export function findAgentTemplate(id?: null | string) {
  return id ? agentTemplates.find((item) => item.id === id) : undefined;
}

/**
 * 套用模板：只写草稿表单，不触碰资产字段（agentKey/icon/status 等）与关系字段
 * （知识库/工具授权由用户在对应 Tab 选择），套用后仍可被用户任意修改。
 */
export function applyAgentTemplate(
  form: AgentDraftForm,
  template: AiAgentTemplate,
  t: AgentDraftTranslate,
): void {
  Object.assign(form, {
    name: t(template.nameKey),
    description: t(template.sceneKey),
    retrievalMode: template.retrievalMode,
    agenticDepth: template.agenticDepth,
    toolNames: [...template.toolNames],
    temperature: template.sampling?.temperature ?? null,
    topP: null,
    maxOutputTokens: template.sampling?.maxOutputTokens ?? null,
    // 模板给出的提示词标识先占位；缺失时由调用方引导创建后再回填
    promptKey: template.prompt.key,
    promptVersion: null,
  });
}
