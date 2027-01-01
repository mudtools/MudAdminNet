import type { AiAgentConfigSchema } from '@/api/ai/agent/model';
import type { AiSkill, AiSkillBindInfo } from '@/api/ai/skill/model';
import type { ID } from '@/api/common';

import type {
  AgentDraftForm,
  AgentDraftSchemaConstraint,
  AgentDraftTranslate,
  AgentMcpOption,
  AgentModelOption,
  AgentOptionsApi,
  AgentSubAgentOption,
  SkillToolItem,
} from './agent-draft-context';

import { computed, ref } from 'vue';

import { aiAgentConfigSchema, aiAgentList } from '@/api/ai/agent';
import { aiMcpServerList } from '@/api/ai/mcp-server';
import { aiModelList } from '@/api/ai/model';
import { aiPromptList } from '@/api/ai/prompt';
import { aiSkillBindInfo, aiSkillList } from '@/api/ai/skill';
import { getAiToolList } from '@/api/ai/tool';

import { useAgentOptionCards } from './agent-option-cards';
import { useAgentReferenceStatus } from './agent-reference-status';

/**
 * 7 组选项并行加载、派生卡片与绑定解析。
 * 加载失败不阻塞草稿打开：仅对应选择器显示错误/空态，最终由发布体检兜底。
 */
export function useAgentOptions(
  form: AgentDraftForm,
  getContext: () => { currentAgentId?: ID; isUpdate: boolean },
  t: AgentDraftTranslate,
): AgentOptionsApi {
  const chatModelList = ref<AgentModelOption[]>([]);
  /** 仅 Rerank 类型模型可作为重排模型；与对话模型下拉互不影响 */
  const rerankModelOptions = ref<AgentModelOption[]>([]);
  const promptList = ref<AgentModelOption[]>([]);
  const skillTools = ref<SkillToolItem[]>([]);
  /** 已授权工具键集合（roleIds 非空）：用于草稿弹窗标注"未授权技能" */
  const grantedSkillToolKeys = ref<Set<string>>(new Set());
  /** 工具授权数据是否已成功加载：未加载时不臆断"未授权"，避免误标 */
  const skillGrantReady = ref(false);
  const mcpServers = ref<AgentMcpOption[]>([]);
  const configSchema = ref<AiAgentConfigSchema>();
  /** 启用态技能候选：行 = 技能资产，绑定值为其最新版本 ID */
  const skills = ref<AiSkill[]>([]);
  /** 已绑定版本的解析结果（仅查询不在候选列表中的版本） */
  const skillBindInfos = ref<Record<string, AiSkillBindInfo>>({});
  /** 已成功解析过的绑定版本 ID，用于区分「解析失败」与「真正缺失」 */
  const resolvedSkillBindingIds = ref<string[]>([]);
  /** 可选子智能体：仅已发布、非自身的资产；循环引用由发布体检拦截 */
  const subAgents = ref<AgentSubAgentOption[]>([]);

  /** 选项是否已加载完成：加载期间不做失效判定，避免把正常引用误报为失效 */
  const optionsReady = ref(false);

  function schemaProperty(...path: string[]) {
    let current = configSchema.value;
    for (const key of path) {
      current = current?.properties?.[key];
    }
    return current;
  }

  /**
   * 读取后端 Schema 的数值约束，缺省回退本地兜底值。
   * 统一入口避免每个字段各写一份 `?.maximum ?? 默认值` 造成口径漂移。
   */
  function schemaLimit(
    path: string[],
    field: string,
    key: AgentDraftSchemaConstraint,
    fallback: number,
  ): number {
    const value = schemaProperty(...path, field)?.[key];
    return typeof value === 'number' ? value : fallback;
  }

  /** Schema 中数组项的长度上限（如 openQuestions / commands） */
  function schemaItemLimit(
    path: string[],
    field: string,
    key: 'maxLength',
    fallback: number,
  ): number {
    const value = schemaProperty(...path, field)?.items?.[key];
    return typeof value === 'number' ? value : fallback;
  }

  const toolMax = computed(() =>
    schemaLimit(['skills'], 'toolNames', 'maxItems', 100),
  );
  const mcpMax = computed(() =>
    schemaLimit(['skills'], 'mcpServerIds', 'maxItems', 100),
  );
  const skillMax = computed(() =>
    schemaLimit(['skills'], 'skillVersionIds', 'maxItems', 50),
  );

  const topPMin = computed(
    () => (schemaProperty('parameters', 'topP')?.exclusiveMinimum ?? 0) + 0.01,
  );

  /** 上下文预算说明与校验共用同一份 Schema 区间，避免文案写死后与校验漂移 */
  const maxContextExtra = computed(() =>
    t('pages.ai.agent.maxContextCharsExtra', {
      min: schemaLimit(['orchestration'], 'maxContextChars', 'minimum', 1000),
      max: schemaLimit(
        ['orchestration'],
        'maxContextChars',
        'maximum',
        1_000_000,
      ),
    }),
  );

  /**
   * 平台槽位是"平台内部指令"，与智能体提示词物理分离：不进入选择器。
   * 单独成函数，供弹窗打开与内联新建后复用同一口径。
   */
  function applyPromptRows(
    rows: { isSlot?: boolean; name: string; promptKey: string }[],
  ): void {
    promptList.value = rows
      .filter((item) => !item.isSlot)
      .map((item) => ({
        label: `${item.name}（${item.promptKey}）`,
        value: item.promptKey,
      }));
  }

  async function refreshPrompts() {
    const result = await aiPromptList({ isSlot: false, pageSize: 200 });
    applyPromptRows(result?.rows ?? []);
  }

  function resetSearch() {
    cards.toolKeyword.value = '';
    cards.skillKeyword.value = '';
    cards.mcpKeyword.value = '';
  }

  /** 解析已选但不在候选列表中的技能版本状态 */
  async function resolveSkillBindings() {
    const candidateIds = new Set(
      skills.value.map((item) => String(item.latestVersionId)),
    );
    const resolved = new Set(resolvedSkillBindingIds.value);
    const missing = [
      ...new Set(form.skillVersionIds.map((id) => String(id))),
    ].filter((id) => !candidateIds.has(id) && !resolved.has(id));
    if (missing.length === 0) {
      return;
    }
    try {
      const infos = await aiSkillBindInfo(missing);
      const next = { ...skillBindInfos.value };
      for (const info of infos) {
        next[String(info.versionId)] = info;
      }
      skillBindInfos.value = next;
      resolvedSkillBindingIds.value = [
        ...new Set([...resolvedSkillBindingIds.value, ...missing]),
      ];
    } catch (error) {
      console.error(error);
      window.message.warning(t('pages.ai.agent.skillBindingsLoadFailed'));
    }
  }

  async function loadOptions() {
    // 重开弹窗时先作废上一次的就绪标记，避免加载期间把正常引用误判为失效
    optionsReady.value = false;
    skillGrantReady.value = false;
    skills.value = [];
    skillBindInfos.value = {};
    resolvedSkillBindingIds.value = [];
    const [
      models,
      prompts,
      tools,
      mcpServersResult,
      skillsResult,
      agentsResult,
      schema,
    ] = await Promise.allSettled([
      aiModelList({ pageSize: 200, status: '0' }),
      aiPromptList({ isSlot: false, pageSize: 200 }),
      getAiToolList(),
      aiMcpServerList({ pageSize: 200, status: '0' }),
      // 技能列表已改为真分页：编排需要全量启用态技能，显式放大页大小
      aiSkillList({ pageSize: 200, status: '0' }),
      aiAgentList({ pageSize: 500, status: '0' }),
      aiAgentConfigSchema(),
    ]);
    if (schema.status === 'fulfilled') {
      configSchema.value = schema.value;
    }
    if (models.status === 'fulfilled') {
      const rows = models.value?.rows ?? [];
      // 智能体只能用 Chat 类型模型，先在前端收口，避免发布体检才被阻断
      chatModelList.value = rows
        .filter((item) => !item.modelType || item.modelType === 'Chat')
        .map((item) => ({
          label: `${item.displayName}（${item.modelKey}）`,
          value: item.modelKey,
        }));
      rerankModelOptions.value = rows
        .filter((item) => item.modelType === 'Rerank')
        .map((item) => ({
          label: `${item.displayName}（${item.modelKey}）`,
          value: item.modelKey,
        }));
    }
    if (prompts.status === 'fulfilled') {
      applyPromptRows(prompts.value?.rows ?? []);
    }
    if (tools.status === 'fulfilled') {
      const items = tools.value?.items ?? [];
      const hasEnabledGrant = (item: (typeof items)[number]) =>
        (item.roleGrants ?? []).some((grant) => grant.state === 'enabled');
      skillTools.value = items.map((item) => ({
        name: item.name,
        displayName: item.displayName ?? '',
        description: item.description ?? '',
        toolKey: item.toolKey ?? '',
        requiresGrant: item.requiresGrant === true,
        granted: item.requiresGrant !== true || hasEnabledGrant(item),
      }));
      // 记录已授权工具键（存在启用角色授权），供技能选项标注"未授权"
      grantedSkillToolKeys.value = new Set(
        items
          .filter((item) => hasEnabledGrant(item))
          .map((item) => item.toolKey),
      );
      skillGrantReady.value = true;
    }
    if (mcpServersResult.status === 'fulfilled') {
      mcpServers.value = mcpServersResult.value?.rows ?? [];
    }
    if (skillsResult.status === 'fulfilled') {
      // 技能列表已改为真分页（PageResult），这里取启用态技能资产供编排选择
      skills.value = skillsResult.value?.rows ?? [];
    }
    if (agentsResult.status === 'fulfilled') {
      // 只有已发布版本（或本身就是内置资产）才能作为子智能体被引用
      subAgents.value = (agentsResult.value?.rows ?? [])
        .filter((item) => item.isBuiltIn || item.publishedVersionId)
        .map((item) => ({ agentId: item.id, name: item.name }));
    }
    if (
      [
        models,
        prompts,
        tools,
        mcpServersResult,
        skillsResult,
        agentsResult,
        schema,
      ].some((result) => result.status === 'rejected')
    ) {
      window.message.warning(t('pages.ai.agent.optionsLoadFailed'));
    }
    optionsReady.value = true;
  }

  const cards = useAgentOptionCards({
    chatModelList,
    form,
    getContext,
    grantedSkillToolKeys,
    mcpServers,
    promptList,
    rerankModelOptions,
    skillBindInfos,
    skillGrantReady,
    skillTools,
    skills,
    subAgents,
    t,
  });
  const reference = useAgentReferenceStatus({
    form,
    mcpServers,
    optionsReady,
    resolvedSkillBindingIds,
    skillBindInfos,
    skills,
    subAgents,
  });

  return {
    chatModelList,
    configSchema,
    filteredMcpCards: cards.filteredMcpCards,
    filteredSkillCards: cards.filteredSkillCards,
    filteredToolCards: cards.filteredToolCards,
    grantedSkillToolKeys,
    invalidMcpIds: reference.invalidMcpIds,
    invalidReferenceCount: reference.invalidReferenceCount,
    invalidSkillVersionIds: reference.invalidSkillVersionIds,
    invalidSubAgentIds: reference.invalidSubAgentIds,
    maxContextExtra,
    mcpCards: cards.mcpCards,
    mcpKeyword: cards.mcpKeyword,
    mcpMax,
    mcpServers,
    modelOptions: cards.modelOptions,
    optionsReady,
    promptList,
    promptOptions: cards.promptOptions,
    rerankModelOptions,
    rerankOptions: cards.rerankOptions,
    resolvedSkillBindingIds,
    schemaItemLimit,
    schemaLimit,
    schemaProperty,
    skillBindInfos,
    skillCards: cards.skillCards,
    skillGrantReady,
    skillKeyword: cards.skillKeyword,
    skillKeys: cards.skillKeys,
    skillMax,
    skillSubTabOptions: cards.skillSubTabOptions,
    skillTabLabels: cards.skillTabLabels,
    skillTools,
    skillVersionSkillMap: cards.skillVersionSkillMap,
    skills,
    subAgentOptions: cards.subAgentOptions,
    subAgents,
    toolCards: cards.toolCards,
    toolKeyword: cards.toolKeyword,
    toolMax,
    topPMin,
    clearInvalidReferences: reference.clearInvalidReferences,
    loadOptions,
    refreshPrompts,
    resetSearch,
    resolveSkillBindings,
    upgradeSkill: cards.upgradeSkill,
  };
}
