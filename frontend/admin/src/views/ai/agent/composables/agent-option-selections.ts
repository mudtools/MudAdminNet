import type { ID } from '@/api/common';

import type { ComputedRef, Ref } from 'vue';

import type {
  AgentDraftForm,
  AgentDraftTranslate,
  AgentModelOption,
  AgentSubAgentOption,
} from './agent-draft-context';

import { computed } from 'vue';

/** 模型 / 提示词下拉与子智能体候选的公共形态 */
export interface AgentOptionSelections {
  readonly modelOptions: ComputedRef<AgentModelOption[]>;
  readonly promptOptions: ComputedRef<AgentModelOption[]>;
  readonly rerankOptions: ComputedRef<AgentModelOption[]>;
  readonly subAgentOptions: ComputedRef<{ label: string; value: string }[]>;
}

/**
 * 模型与提示词选择器：候选项来自加载阶段，已保存但当前不可用
 * （停用 / 已删除）的引用保留为占位，避免编辑时被静默清空。
 * 子智能体候选排除自身，已保存但不可选的引用同样保留占位。
 */
export function useAgentOptionSelections(deps: {
  chatModelList: Ref<AgentModelOption[]>;
  form: AgentDraftForm;
  getContext: () => { currentAgentId?: ID; isUpdate: boolean };
  promptList: Ref<AgentModelOption[]>;
  rerankModelOptions: Ref<AgentModelOption[]>;
  subAgents: Ref<AgentSubAgentOption[]>;
  t: AgentDraftTranslate;
}): AgentOptionSelections {
  const { chatModelList, form, promptList, rerankModelOptions, t } = deps;

  const withUnavailablePlaceholder = (
    options: AgentModelOption[],
    key: string,
    labelKey: 'modelUnavailable' | 'promptUnavailable',
  ) => {
    if (key && !options.some((item) => item.value === key)) {
      return [
        ...options,
        { label: t(`pages.ai.agent.${labelKey}`, { key }), value: key },
      ];
    }
    return options;
  };

  /** 对话模型：已停用模型不能只显示裸 key，否则用户以为还能用 */
  const modelOptions = computed(() =>
    withUnavailablePlaceholder(
      [...chatModelList.value],
      form.modelKey,
      'modelUnavailable',
    ),
  );

  /** 提示词同理：已删除的提示词要在下拉里显性提示，而不是等发布体检 */
  const promptOptions = computed(() =>
    withUnavailablePlaceholder(
      [...promptList.value],
      form.promptKey,
      'promptUnavailable',
    ),
  );

  /** 重排模型：同上，保持占位语义一致 */
  const rerankOptions = computed(() =>
    withUnavailablePlaceholder(
      [...rerankModelOptions.value],
      form.rerankModelKey,
      'modelUnavailable',
    ),
  );

  /** 子智能体选项排除自身；已保存但当前不可选的引用保留占位并提示需处理 */
  const subAgentOptions = computed(() => {
    const { currentAgentId, isUpdate } = deps.getContext();
    const selfId = isUpdate ? currentAgentId : undefined;
    const options: { label: string; value: string }[] = [];
    const seen = new Set<string>();
    for (const item of deps.subAgents.value) {
      if (selfId !== undefined && String(item.agentId) === String(selfId)) {
        continue;
      }
      const value = String(item.agentId);
      if (seen.has(value)) {
        continue;
      }
      seen.add(value);
      options.push({ label: item.name, value });
    }
    for (const id of form.subAgentIds) {
      const value = String(id);
      if (seen.has(value)) {
        continue;
      }
      seen.add(value);
      options.push({
        label: t('pages.ai.agent.subAgentUnavailable', { id: value }),
        value,
      });
    }
    return options;
  });

  return { modelOptions, promptOptions, rerankOptions, subAgentOptions };
}
