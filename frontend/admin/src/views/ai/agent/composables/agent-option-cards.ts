import type { AiSkill, AiSkillBindInfo } from '@/api/ai/skill/model';
import type { ID } from '@/api/common';

import type { Ref } from 'vue';

import type { SkillCard } from '../skill-cards';
import type {
  AgentDraftForm,
  AgentDraftSkillSubTab,
  AgentDraftTranslate,
  AgentMcpOption,
  AgentModelOption,
  AgentOptionsApi,
  AgentSubAgentOption,
  SkillToolItem,
} from './agent-draft-context';

import { computed, ref } from 'vue';

import { matchesSkillKeyword } from '../skill-cards';
import { useAgentOptionSelections } from './agent-option-selections';

/** 技能 / 子智能体 / MCP 工具在授权页也会出现，这三类另有独立绑定入口 */
const separateToolKeyPrefixes = ['agent:', 'mcp:', 'skill:'];

export interface AgentOptionCardsDeps {
  chatModelList: Ref<AgentModelOption[]>;
  form: AgentDraftForm;
  getContext: () => { currentAgentId?: ID; isUpdate: boolean };
  grantedSkillToolKeys: Ref<Set<string>>;
  mcpServers: Ref<AgentMcpOption[]>;
  promptList: Ref<AgentModelOption[]>;
  rerankModelOptions: Ref<AgentModelOption[]>;
  skillBindInfos: Ref<Record<string, AiSkillBindInfo>>;
  skillGrantReady: Ref<boolean>;
  skillTools: Ref<SkillToolItem[]>;
  skills: Ref<AiSkill[]>;
  subAgents: Ref<AgentSubAgentOption[]>;
  t: AgentDraftTranslate;
}

export type AgentOptionCards = Pick<
  AgentOptionsApi,
  | 'filteredMcpCards'
  | 'filteredSkillCards'
  | 'filteredToolCards'
  | 'mcpCards'
  | 'mcpKeyword'
  | 'modelOptions'
  | 'promptOptions'
  | 'rerankOptions'
  | 'skillCards'
  | 'skillKeys'
  | 'skillKeyword'
  | 'skillSubTabOptions'
  | 'skillTabLabels'
  | 'skillVersionSkillMap'
  | 'subAgentOptions'
  | 'toolCards'
  | 'toolKeyword'
  | 'upgradeSkill'
>;

/** 选项卡片派生：工具/技能/MCP 共用同一渲染结构，关键词过滤与单版本约束在此收口 */
export function useAgentOptionCards(
  deps: AgentOptionCardsDeps,
): AgentOptionCards {
  const {
    form,
    grantedSkillToolKeys,
    mcpServers,
    skillBindInfos,
    skillGrantReady,
    skillTools,
    skills,
    t,
  } = deps;

  const { modelOptions, promptOptions, rerankOptions, subAgentOptions } =
    useAgentOptionSelections(deps);

  const toolKeyword = ref('');
  const skillKeyword = ref('');
  const mcpKeyword = ref('');

  /** 业务工具卡片：只列内置与业务工具，已保存但当前列表未返回的引用保留为失效占位 */
  const toolCards = computed<SkillCard[]>(() => {
    const cards: SkillCard[] = [];
    const seen = new Set<string>();
    for (const item of skillTools.value) {
      const isSeparateTool = separateToolKeyPrefixes.some((prefix) =>
        item.toolKey.startsWith(prefix),
      );
      if (isSeparateTool || seen.has(item.name)) {
        continue;
      }
      seen.add(item.name);
      const title = item.displayName.trim() || item.name;
      cards.push({
        value: item.name,
        title,
        subtitle: title === item.name ? '' : item.name,
        description: item.description,
        notGranted:
          skillGrantReady.value && item.requiresGrant && !item.granted,
      });
    }
    for (const name of form.toolNames) {
      const value = String(name);
      if (seen.has(value)) {
        continue;
      }
      seen.add(value);
      cards.push({
        value,
        title: t('pages.ai.agent.toolUnavailable', { name: value }),
        unavailable: true,
      });
    }
    return cards;
  });

  /** 版本 ID → 所属技能资产 ID，用于同一技能只允许绑定一个版本 */
  const skillVersionSkillMap = computed(() => {
    const map = new Map<string, string>();
    for (const item of skills.value) {
      map.set(String(item.latestVersionId), String(item.id));
    }
    for (const [versionId, info] of Object.entries(skillBindInfos.value)) {
      if (info.skillId) {
        map.set(versionId, String(info.skillId));
      }
    }
    return map;
  });

  /** 技能卡片：候选取技能最新版本，已绑定旧版本按 bind-info 区分可升级/停用/已删除 */
  const skillCards = computed<SkillCard[]>(() => {
    const cards: SkillCard[] = [];
    const seen = new Set<string>();
    for (const item of skills.value) {
      const value = String(item.latestVersionId);
      if (seen.has(value)) {
        continue;
      }
      seen.add(value);
      cards.push({
        value,
        title: item.name,
        subtitle: `v${item.latestVersionNo}`,
        description: item.description,
        skillId: String(item.id),
        // 未授权技能：普通用户运行期看不到该工具（超管旁路），在卡片上标注并引导去「工具授权」授权
        notGranted:
          skillGrantReady.value &&
          !grantedSkillToolKeys.value.has(`skill:${item.name}`),
      });
    }
    for (const id of form.skillVersionIds) {
      const value = String(id);
      if (seen.has(value)) {
        continue;
      }
      seen.add(value);
      const info = skillBindInfos.value[value];
      if (!info) {
        cards.push({
          value,
          title: t('pages.ai.agent.skillUnavailable', { id: value }),
          unavailable: true,
        });
        continue;
      }
      const deleted = info.deleted;
      const disabled = !deleted && info.skillStatus === '1';
      const outdated =
        !deleted &&
        !disabled &&
        Boolean(info.latestVersionId) &&
        String(info.latestVersionId) !== value;
      const title =
        info.skillName.trim() ||
        t('pages.ai.agent.skillUnknown', { id: value });
      cards.push({
        value,
        title,
        subtitle: info.versionNo > 0 ? `v${info.versionNo}` : undefined,
        description: info.description,
        skillId: info.skillId ? String(info.skillId) : undefined,
        notGranted:
          !deleted && Boolean(info.skillName) && skillGrantReady.value
            ? !grantedSkillToolKeys.value.has(`skill:${info.skillName}`)
            : undefined,
        deleted,
        disabled,
        outdated,
        latestVersionId: outdated ? String(info.latestVersionId) : undefined,
        latestVersionNo: outdated
          ? (info.latestVersionNo ?? undefined)
          : undefined,
        unavailable: deleted,
      });
    }
    return cards;
  });

  /** MCP 服务卡片：按字符串 ID 去重，不可用引用保留占位 */
  const mcpCards = computed<SkillCard[]>(() => {
    const cards: SkillCard[] = [];
    const seen = new Set<string>();
    for (const item of mcpServers.value) {
      const value = String(item.id);
      if (seen.has(value)) {
        continue;
      }
      seen.add(value);
      cards.push({
        value,
        title: item.name,
        subtitle: item.endpoint,
      });
    }
    for (const id of form.mcpServerIds) {
      const value = String(id);
      if (seen.has(value)) {
        continue;
      }
      seen.add(value);
      cards.push({
        value,
        title: t('pages.ai.agent.mcpUnavailable', { id: value }),
        unavailable: true,
      });
    }
    return cards;
  });

  const filteredToolCards = computed(() =>
    toolCards.value.filter((card) =>
      matchesSkillKeyword(
        toolKeyword.value,
        card.title,
        card.subtitle,
        card.description,
      ),
    ),
  );
  const filteredSkillCards = computed(() =>
    skillCards.value.filter((card) =>
      matchesSkillKeyword(
        skillKeyword.value,
        card.title,
        card.subtitle,
        card.description,
      ),
    ),
  );
  const filteredMcpCards = computed(() =>
    mcpCards.value.filter((card) =>
      matchesSkillKeyword(mcpKeyword.value, card.title, card.subtitle),
    ),
  );

  const skillTabLabels = computed(() => ({
    tools: `${t('pages.ai.agent.skillTabTools')} (${form.toolNames.length})`,
    skills: `${t('pages.ai.agent.skillTabSkills')} (${form.skillVersionIds.length})`,
    mcp: `${t('pages.ai.agent.skillTabMcp')} (${form.mcpServerIds.length})`,
  }));

  const skillSubTabOptions = computed<
    { label: string; value: AgentDraftSkillSubTab }[]
  >(() => [
    { label: skillTabLabels.value.tools, value: 'tools' },
    { label: skillTabLabels.value.skills, value: 'skills' },
    { label: skillTabLabels.value.mcp, value: 'mcp' },
  ]);

  /** 选择器以字符串主键工作，落库字段仍是 ID[]，在边界上做一次归一；同一技能只保留一个版本 */
  const skillKeys = computed<string[]>({
    get: () => form.skillVersionIds.map((id) => String(id)),
    set: (value: string[]) => {
      const previous = new Set(form.skillVersionIds.map(String));
      let next = value.map((id) => String(id));
      const added = next.filter((id) => !previous.has(id));
      for (const id of added) {
        const skillId = skillVersionSkillMap.value.get(id);
        if (!skillId) {
          continue;
        }
        next = next.filter(
          (candidate) =>
            candidate === id ||
            skillVersionSkillMap.value.get(candidate) !== skillId,
        );
      }
      form.skillVersionIds = next;
    },
  });

  /** 旧版本一键升级：替换为技能最新版本，并保持同一技能单版本约束 */
  function upgradeSkill(card: SkillCard) {
    const targetId = card.latestVersionId;
    if (!targetId || targetId === card.value) {
      return;
    }
    const next = form.skillVersionIds
      .map((id) => String(id))
      .filter((id) => {
        if (id === card.value) {
          return false;
        }
        if (
          card.skillId &&
          id !== targetId &&
          skillVersionSkillMap.value.get(id) === card.skillId
        ) {
          return false;
        }
        return true;
      });
    if (!next.includes(targetId)) {
      next.push(targetId);
    }
    form.skillVersionIds = [...new Set(next)];
  }

  return {
    filteredMcpCards,
    filteredSkillCards,
    filteredToolCards,
    mcpCards,
    mcpKeyword,
    modelOptions,
    promptOptions,
    rerankOptions,
    skillCards,
    skillKeyword,
    skillKeys,
    skillSubTabOptions,
    skillTabLabels,
    skillVersionSkillMap,
    subAgentOptions,
    toolCards,
    toolKeyword,
    upgradeSkill,
  };
}
