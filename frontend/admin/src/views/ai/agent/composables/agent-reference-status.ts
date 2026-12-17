import type { AiSkill, AiSkillBindInfo } from '@/api/ai/skill/model';

import type { Ref } from 'vue';

import type {
  AgentDraftForm,
  AgentMcpOption,
  AgentOptionsApi,
  AgentSubAgentOption,
} from './agent-draft-context';

import { computed } from 'vue';

export interface AgentReferenceStatusDeps {
  form: AgentDraftForm;
  mcpServers: Ref<AgentMcpOption[]>;
  optionsReady: Ref<boolean>;
  resolvedSkillBindingIds: Ref<string[]>;
  skillBindInfos: Ref<Record<string, AiSkillBindInfo>>;
  skills: Ref<AiSkill[]>;
  subAgents: Ref<AgentSubAgentOption[]>;
}

export type AgentReferenceStatus = Pick<
  AgentOptionsApi,
  | 'clearInvalidReferences'
  | 'invalidMcpIds'
  | 'invalidReferenceCount'
  | 'invalidSkillVersionIds'
  | 'invalidSubAgentIds'
>;

/**
 * 已保存但当前不可用的引用：仅在选项就绪后参与判定与提示，
 * 避免加载期间把正常引用误报为失效。
 */
export function useAgentReferenceStatus(
  deps: AgentReferenceStatusDeps,
): AgentReferenceStatus {
  const {
    form,
    mcpServers,
    optionsReady,
    resolvedSkillBindingIds,
    skillBindInfos,
    skills,
    subAgents,
  } = deps;

  const invalidMcpIds = computed(() =>
    optionsReady.value
      ? form.mcpServerIds.filter(
          (id) =>
            !mcpServers.value.some((item) => String(item.id) === String(id)),
        )
      : [],
  );

  const invalidSkillVersionIds = computed(() => {
    if (!optionsReady.value) {
      return [];
    }
    const candidateIds = new Set(
      skills.value.map((item) => String(item.latestVersionId)),
    );
    const resolved = new Set(resolvedSkillBindingIds.value);
    return form.skillVersionIds.filter((id) => {
      const value = String(id);
      if (candidateIds.has(value) || !resolved.has(value)) {
        return false;
      }
      const info = skillBindInfos.value[value];
      return !info || info.deleted || info.skillStatus === '1';
    });
  });

  const invalidSubAgentIds = computed(() =>
    optionsReady.value
      ? form.subAgentIds.filter(
          (id) =>
            !subAgents.value.some(
              (item) => String(item.agentId) === String(id),
            ),
        )
      : [],
  );

  const invalidReferenceCount = computed(
    () =>
      invalidMcpIds.value.length +
      invalidSkillVersionIds.value.length +
      invalidSubAgentIds.value.length,
  );

  /** 一键移除失效引用：只清理已删除/已停用/不存在项，不误清可升级的旧版本绑定 */
  function clearInvalidReferences() {
    const validMcp = new Set(mcpServers.value.map((item) => String(item.id)));
    const invalidSkill = new Set(
      invalidSkillVersionIds.value.map((id) => String(id)),
    );
    const validSubAgent = new Set(
      subAgents.value.map((item) => String(item.agentId)),
    );
    form.mcpServerIds = form.mcpServerIds.filter((id) =>
      validMcp.has(String(id)),
    );
    form.skillVersionIds = form.skillVersionIds.filter(
      (id) => !invalidSkill.has(String(id)),
    );
    form.subAgentIds = form.subAgentIds.filter((id) =>
      validSubAgent.has(String(id)),
    );
  }

  return {
    clearInvalidReferences,
    invalidMcpIds,
    invalidReferenceCount,
    invalidSkillVersionIds,
    invalidSubAgentIds,
  };
}
