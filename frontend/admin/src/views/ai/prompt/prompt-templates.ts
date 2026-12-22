/**
 * 起步模板（docs/需求说明-05-AI.md §5.3.2）：<b>只在前端</b>，不入库、不被引用。
 *
 * 模板是「示例」不是「资产」：入库会产生没有消费者的僵尸行（I-4）。
 * 文案全部走词条（`pages.ai.prompt.templates.*`），既满足 i18n 门禁，也让英文部署拿到英文示例。
 */
export interface AiPromptTemplate {
  /** 模板标识（前端内部用，稳定不翻译） */
  id: string;
  /** 建议的提示词标识 */
  promptKey: string;
  /** 建议的展示名称 */
  nameKey: string;
  /** 场景说明（模板选择器副标题） */
  sceneKey: string;
  /** 正文（预填到内容框） */
  contentKey: string;
  /** 暂缓模板：仅展示不可用（如文档摘要，见 PRD §0.2） */
  pending?: boolean;
}

const prefix = 'pages.ai.prompt.templates';

export const promptTemplates: AiPromptTemplate[] = [
  {
    id: 'rag-answer',
    promptKey: 'rag.answer',
    nameKey: `${prefix}.ragAnswer.name`,
    sceneKey: `${prefix}.ragAnswer.scene`,
    contentKey: `${prefix}.ragAnswer.content`,
  },
  {
    id: 'extract-structured',
    promptKey: 'extract.structured',
    nameKey: `${prefix}.extract.name`,
    sceneKey: `${prefix}.extract.scene`,
    contentKey: `${prefix}.extract.content`,
  },
  {
    id: 'chat-service',
    promptKey: 'chat.service',
    nameKey: `${prefix}.service.name`,
    sceneKey: `${prefix}.service.scene`,
    contentKey: `${prefix}.service.content`,
  },
  {
    id: 'deep-research',
    promptKey: 'deep.research',
    nameKey: `${prefix}.deepResearch.name`,
    sceneKey: `${prefix}.deepResearch.scene`,
    contentKey: `${prefix}.deepResearch.content`,
  },
  {
    id: 'document-summary',
    promptKey: 'document.summary',
    nameKey: `${prefix}.document.name`,
    sceneKey: `${prefix}.document.scene`,
    contentKey: `${prefix}.document.content`,
    pending: true,
  },
];

export function findPromptTemplate(id?: null | string) {
  return id ? promptTemplates.find((item) => item.id === id) : undefined;
}

/** 提示词分类 = `promptKey` 首段（零迁移的分类维度，I-6）。 */
export function promptDomain(promptKey?: null | string) {
  const key = (promptKey ?? '').trim();
  const index = key.indexOf('.');
  return index > 0 ? key.slice(0, index) : key;
}
