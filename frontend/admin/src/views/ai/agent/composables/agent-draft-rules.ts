import type { ID } from '@/api/common';
import type { Rule } from 'antdv-next/dist/form/types';

import type { ComputedRef } from 'vue';

import type {
  AgentDraftForm,
  AgentDraftTranslate,
  AgentOptionsApi,
} from './agent-draft-context';

import { computed } from 'vue';

import { aiAgentList } from '@/api/ai/agent';

import { arrayLimitRule, numberLimitRule } from './agent-draft-rule-builders';

export interface AgentDraftRules {
  readonly contextRules: ComputedRef<Rule[]>;
  readonly formRules: ComputedRef<
    Partial<Record<keyof AgentDraftForm, Rule[]>>
  >;
  readonly numericRules: ComputedRef<Record<string, Rule[]>>;
}

/** 字段级校验规则：Schema 区间优先，跨字段约束（分层编排必须有子智能体）在此收口 */
export function useAgentDraftRules(
  form: AgentDraftForm,
  options: AgentOptionsApi,
  t: AgentDraftTranslate,
  isUpdate: { value: boolean },
  currentAgentId: { value: ID | undefined },
): AgentDraftRules {
  const numericRules = computed<Record<string, Rule[]>>(() => ({
    temperature: [
      numberLimitRule(
        t,
        options,
        ['parameters'],
        'temperature',
        { max: 2, min: 0 },
        t('pages.ai.agent.temperature'),
      ),
    ],
    topP: [
      numberLimitRule(
        t,
        options,
        ['parameters'],
        'topP',
        { max: 1, min: 0.01 },
        t('pages.ai.agent.topP'),
      ),
    ],
    maxOutputTokens: [
      numberLimitRule(
        t,
        options,
        ['parameters'],
        'maxOutputTokens',
        { max: 1_000_000, min: 1 },
        t('pages.ai.agent.maxOutputTokens'),
      ),
    ],
    promptVersion: [
      numberLimitRule(
        t,
        options,
        ['prompt'],
        'version',
        { max: 2_147_483_647, min: 1 },
        t('pages.ai.agent.promptVersion'),
        { integer: true },
      ),
    ],
    topK: [
      numberLimitRule(
        t,
        options,
        ['knowledge'],
        'topK',
        { max: 50, min: 1 },
        t('pages.ai.agent.topK'),
      ),
    ],
    threshold: [
      numberLimitRule(
        t,
        options,
        ['knowledge'],
        'threshold',
        { max: 1, min: 0 },
        t('pages.ai.agent.threshold'),
      ),
    ],
    maxMessages: [
      numberLimitRule(
        t,
        options,
        ['orchestration'],
        'maxMessages',
        { max: 200, min: 1 },
        t('pages.ai.agent.maxMessages'),
      ),
    ],
    maxReferenceDepth: [
      numberLimitRule(
        t,
        options,
        ['orchestration'],
        'maxReferenceDepth',
        { max: 8, min: 1 },
        t('pages.ai.agent.maxReferenceDepth'),
        { integer: true },
      ),
    ],
  }));

  const formRules = computed<Partial<Record<keyof AgentDraftForm, Rule[]>>>(
    () => ({
      agentKey: [
        { required: true, message: t('pages.ai.agent.agentKeyRequired') },
        {
          pattern: /^[a-z][a-z0-9._-]*$/,
          message: t('pages.ai.agent.agentKeyPattern'),
        },
        {
          // 唯一性在失焦时就给出结论，避免填完整张表单才被后端拒绝；
          // 列表接口不可用（无 list 权限 / 网络失败）时放行，由后端保存时唯一约束兜底
          validator: async (_rule: unknown, value: string) => {
            if (isUpdate.value || !value) {
              return;
            }
            try {
              const result = await aiAgentList({
                agentKey: value,
                pageNum: 1,
                pageSize: 1,
              });
              if ((result?.rows ?? []).some((row) => row.agentKey === value)) {
                throw new Error(t('pages.ai.agent.agentKeyExists'));
              }
            } catch (error) {
              if (
                error instanceof Error &&
                error.message === t('pages.ai.agent.agentKeyExists')
              ) {
                throw error;
              }
            }
          },
          trigger: 'blur',
        },
      ],
      backgroundImg: [
        {
          validator: async (_rule: unknown, value: string) => {
            const url = (value ?? '').trim();
            if (url && !/^(https?:\/\/|\/)/i.test(url)) {
              throw new Error(t('pages.ai.agent.backgroundImgInvalid'));
            }
          },
        },
      ],
      name: [
        { required: true, message: t('pages.ai.agent.nameRequired') },
        { max: 100, message: t('pages.ai.agent.nameMaxLength') },
      ],
      // graph 模式的编排图是运行期唯一分流依据：空图保存后必然被发布体检拒绝，
      // 在表单层提前拦截并引导用户到编排页补图（config 模式不受约束）
      orchestrationMode: [
        {
          validator: async (_rule: unknown, value: string) => {
            if (
              value === 'graph' &&
              (form.workflow?.nodes?.length ?? 0) === 0
            ) {
              throw new Error(t('pages.ai.agent.workflowRequired'));
            }
          },
        },
      ],
      modelKey: [
        { required: true, message: t('pages.ai.agent.modelRequired') },
      ],
      promptKey: [
        { required: true, message: t('pages.ai.agent.promptRequired') },
      ],
      visibleDomains: [
        {
          type: 'array',
          required: true,
          min: 1,
          message: t('pages.ai.agent.domainRequired'),
        },
      ],
      openQuestions: [
        arrayLimitRule(
          t,
          options,
          ['basic'],
          'openQuestions',
          { count: 20, length: 500 },
          t('pages.ai.agent.openQuestions'),
        ),
      ],
      commands: [
        arrayLimitRule(
          t,
          options,
          ['basic'],
          'commands',
          { count: 20, length: 100 },
          t('pages.ai.agent.commands'),
        ),
      ],
      toolNames: [
        arrayLimitRule(
          t,
          options,
          ['skills'],
          'toolNames',
          { count: 100, length: 100 },
          t('pages.ai.agent.toolNames'),
        ),
      ],
      mcpServerIds: [
        {
          validator: async (_rule: unknown, value: string[]) => {
            const maxItems = options.schemaLimit(
              ['skills'],
              'mcpServerIds',
              'maxItems',
              100,
            );
            if ((value?.length ?? 0) > maxItems) {
              throw new Error(
                t('pages.ai.agent.mcpMaxItems', { count: maxItems }),
              );
            }
            if (value?.some((item) => !/^[1-9][0-9]*$/.test(item))) {
              throw new Error(t('pages.ai.agent.mcpIdInvalid'));
            }
          },
        },
      ],
      subAgentIds: [
        {
          validator: async (_rule: unknown, value: ID[]) => {
            // 分层编排必须有可编排对象，否则保存出的配置运行期无从下手
            if (form.mode === 'hierarchical' && (value?.length ?? 0) === 0) {
              throw new Error(t('pages.ai.agent.subAgentRequired'));
            }
            const maxItems = options.schemaLimit(
              ['orchestration'],
              'subAgentIds',
              'maxItems',
              20,
            );
            if ((value?.length ?? 0) > maxItems) {
              throw new Error(
                t('pages.ai.agent.subAgentMaxItems', { count: maxItems }),
              );
            }
            const selfId = isUpdate.value ? currentAgentId.value : undefined;
            if (
              selfId !== undefined &&
              (value ?? []).some((id) => String(id) === String(selfId))
            ) {
              throw new Error(t('pages.ai.agent.subAgentSelfForbidden'));
            }
          },
        },
      ],
      skillVersionIds: [
        {
          validator: async (_rule: unknown, value: ID[]) => {
            const maxItems = options.schemaLimit(
              ['skills'],
              'skillVersionIds',
              'maxItems',
              50,
            );
            if ((value?.length ?? 0) > maxItems) {
              throw new Error(
                t('pages.ai.agent.skillMaxItems', { count: maxItems }),
              );
            }
          },
        },
      ],
    }),
  );

  const contextRules = computed<Rule[]>(() => {
    const min = options.schemaLimit(
      ['orchestration'],
      'maxContextChars',
      'minimum',
      1000,
    );
    const max = options.schemaLimit(
      ['orchestration'],
      'maxContextChars',
      'maximum',
      1_000_000,
    );
    return [
      {
        type: 'number',
        message: t('pages.ai.agent.contextRange', { min, max }),
        min,
        max,
        trigger: 'change',
      },
    ];
  });

  return { contextRules, formRules, numericRules };
}
