import type {
  AgentDraftSkillSubTab,
  AgentDraftTabKey,
} from './agent-draft-context';

import { nextTick } from 'vue';

/** 技能字段 → 子页：校验失败时同步切到出错字段所在子页 */
const FIELD_SKILL_TAB: Partial<Record<string, AgentDraftSkillSubTab>> = {
  toolNames: 'tools',
  skillVersionIds: 'skills',
  mcpServerIds: 'mcp',
};

/** 字段 → 所属 Tab：校验失败时自动切到首个出错字段所在页，避免"看不见的报错" */
const FIELD_TAB: Record<string, AgentDraftTabKey> = {
  agentKey: 'basic',
  name: 'basic',
  description: 'basic',
  status: 'basic',
  visibleDomains: 'basic',
  chatMode: 'interaction',
  modelKey: 'runtime',
  promptKey: 'runtime',
  promptVersion: 'runtime',
  temperature: 'runtime',
  topP: 'runtime',
  maxOutputTokens: 'runtime',
  reasoningEffort: 'runtime',
  reasoningOutput: 'runtime',
  knowledgeIds: 'knowledge',
  recallEnabled: 'knowledge',
  strictNoHit: 'knowledge',
  rerankModelKey: 'knowledge',
  topK: 'knowledge',
  threshold: 'knowledge',
  noHitReply: 'knowledge',
  toolNames: 'skills',
  mcpServerIds: 'skills',
  subAgentIds: 'skills',
  skillVersionIds: 'skills',
  mode: 'skills',
  orchestrationMode: 'orchestration',
  workflow: 'orchestration',
  maxMessages: 'skills',
  maxContextChars: 'skills',
  maxReferenceDepth: 'skills',
  openScript: 'interaction',
  backgroundImg: 'interaction',
  openQuestions: 'interaction',
  commands: 'interaction',
  questionRecommendEnabled: 'interaction',
  questionRecommendPrompt: 'interaction',
  memoryEnabled: 'interaction',
};

/**
 * 校验失败：切到首个出错字段所在页，给出失败摘要，并滚动聚焦到该字段，
 * 避免"点了保存但看不到哪里错了"。
 */
export function focusFirstFormError(
  error: unknown,
  deps: {
    activeTab: { value: AgentDraftTabKey };
    formBodyEl: { value: HTMLElement | undefined };
    skillSubTab: { value: AgentDraftSkillSubTab };
    translate: (key: string, args?: Record<string, unknown>) => string;
    validationError: { value: string };
  },
) {
  const fields =
    (error as { errorFields?: { name?: (number | string)[] }[] })
      ?.errorFields ?? [];
  deps.validationError.value = deps.translate(
    'pages.ai.agent.validationErrorTip',
    { count: fields.length },
  );
  const field = fields[0]?.name?.[0];
  const tab = typeof field === 'string' ? FIELD_TAB[field] : undefined;
  if (tab) {
    deps.activeTab.value = tab;
  }
  const skillSubTabKey =
    typeof field === 'string' ? FIELD_SKILL_TAB[field] : undefined;
  if (skillSubTabKey) {
    deps.skillSubTab.value = skillSubTabKey;
  }
  void nextTick(() => {
    const item = deps.formBodyEl.value?.querySelector(
      '.ant-form-item-has-error',
    );
    item?.scrollIntoView({ behavior: 'smooth', block: 'center' });
    item?.querySelector<HTMLElement>('input, textarea')?.focus();
  });
}
