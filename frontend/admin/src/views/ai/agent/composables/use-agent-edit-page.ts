import type { ID } from '@/api/common';

import type { Component } from 'vue';
import type { LocationQueryRaw } from 'vue-router';

import type {
  AgentDraftApi,
  AgentDraftCallbacks,
  AgentDraftForm,
  AgentDraftTabKey,
  AgentDraftTranslate,
} from './agent-draft-context';

import { computed, watch } from 'vue';
import { useRoute, useRouter } from 'vue-router';

import { aiAgentTemplateApply } from '@/api/ai/orchestration';
import { useTabs } from '@/hooks';
import {
  BookOutlined,
  CommentOutlined,
  IdcardOutlined,
  SettingOutlined,
  ToolOutlined,
} from '@antdv-next/icons';

/** 配置视图的分节顺序：向导与分节导航共用 */
export interface AgentEditSection {
  key: Exclude<AgentDraftTabKey, 'orchestration'>;
  titleKey: string;
}

export const AGENT_EDIT_SECTIONS: readonly AgentEditSection[] = [
  { key: 'basic', titleKey: 'tabBasic' },
  { key: 'runtime', titleKey: 'tabRuntime' },
  { key: 'knowledge', titleKey: 'tabKnowledge' },
  { key: 'skills', titleKey: 'tabSkills' },
  { key: 'interaction', titleKey: 'tabInteraction' },
];

/** 图模式下由编排图接管的配置分节：表单只读并提示去编排视图修改 */
export const AGENT_EDIT_SECTION_ICONS: Record<
  AgentEditSection['key'],
  Component
> = {
  basic: IdcardOutlined,
  interaction: CommentOutlined,
  knowledge: BookOutlined,
  runtime: SettingOutlined,
  skills: ToolOutlined,
};

export const AGENT_EDIT_TAKEN_OVER_KEYS = new Set([
  'knowledge',
  'runtime',
  'skills',
]);

/** 编辑页路由与视图状态：标签页、向导步骤、配置/编排视图切换与加载 */
export function useAgentEditPage(
  form: AgentDraftForm,
  draft: AgentDraftApi,
  t: AgentDraftTranslate,
  callbacks: AgentDraftCallbacks,
) {
  const route = useRoute();
  const router = useRouter();
  const { setTabTitle } = useTabs();

  const agentIdParam = computed(() => String(route.params.agentId ?? 'new'));
  const isNewRoute = computed(() => agentIdParam.value === 'new');
  const view = computed(() =>
    route.query.view === 'graph' ? 'graph' : 'config',
  );
  const wizardMode = computed(
    () => isNewRoute.value || route.query.wizard === '1',
  );
  const stepIndex = computed(() => {
    const raw = Number(route.query.step ?? 0);
    const index = Number.isFinite(raw) ? Math.trunc(raw) : 0;
    return Math.min(Math.max(index, 0), AGENT_EDIT_SECTIONS.length - 1);
  });
  const activeStep = computed(
    () => AGENT_EDIT_SECTIONS[stepIndex.value] ?? AGENT_EDIT_SECTIONS[0],
  );
  const activeSection = computed(() => activeStep.value?.key ?? 'basic');
  const activeLabelKey = computed(
    () => activeStep.value?.titleKey ?? 'tabBasic',
  );

  async function replaceQuery(patch: Record<string, string | undefined>) {
    const query: LocationQueryRaw = {};
    for (const [key, value] of Object.entries(route.query)) {
      if (key in patch && patch[key] === undefined) {
        continue;
      }
      if (value !== null && value !== undefined) {
        query[key] = value;
      }
    }
    for (const [key, value] of Object.entries(patch)) {
      if (value !== undefined) {
        query[key] = value;
      }
    }
    await router.replace({ path: route.path, query });
  }

  function setView(next: 'config' | 'graph') {
    void replaceQuery({ view: next === 'graph' ? 'graph' : undefined });
  }

  function setStep(next: number) {
    const bounded = Math.min(Math.max(next, 0), AGENT_EDIT_SECTIONS.length - 1);
    void replaceQuery({ step: String(bounded) });
  }

  watch(
    activeSection,
    (key) => {
      draft.activeTab.value = key;
    },
    { immediate: true },
  );

  function updateTabTitle() {
    void setTabTitle(
      computed(() => {
        const name = form.name.trim();
        const hasAgent = !isNewRoute.value || !!draft.currentAgentId.value;
        return hasAgent && name
          ? t('pages.ai.agent.editorTabTitle', { name })
          : t('pages.ai.agent.editorNewTabTitle');
      }),
    );
  }

  async function syncRouteAfterCreate(agentId: ID) {
    const query = { ...route.query };
    delete query.templateKey;
    await router.replace({ path: `/ai/agent-edit/index/${agentId}`, query });
  }

  async function applyTemplate(templateKey: string) {
    try {
      const prefill = await aiAgentTemplateApply(templateKey);
      form.agentKey = prefill.agentKey ?? form.agentKey;
      form.name = prefill.name ?? form.name;
      form.description = prefill.description ?? form.description;
      draft.applyConfig(prefill.configJson, prefill.knowledgeIds ?? undefined);
      // graph 模板直接进入编排视图，避免用户找不到刚套用的图
      if (form.orchestrationMode === 'graph') {
        setView('graph');
      }
      window.message.success(
        t('pages.ai.agent.templateApplied', { name: prefill.name ?? '' }),
      );
    } catch (error) {
      console.error(error);
      window.message.error(t('pages.ai.agent.templateApplyFailed'));
    }
  }

  let loadedRouteId: string | undefined;
  async function openFromRoute() {
    const routeId = agentIdParam.value;
    loadedRouteId = routeId;
    await draft.open(
      isNewRoute.value ? undefined : (routeId as ID),
      callbacks.close,
    );
    const templateKey =
      typeof route.query.templateKey === 'string'
        ? route.query.templateKey
        : '';
    if (isNewRoute.value && templateKey) {
      await applyTemplate(templateKey);
    }
    updateTabTitle();
  }

  watch(
    () => route.params.agentId,
    async () => {
      const next = agentIdParam.value;
      const current = draft.currentAgentId.value
        ? String(draft.currentAgentId.value)
        : 'new';
      if (next === current || next === loadedRouteId) {
        return;
      }
      await openFromRoute();
    },
  );

  return {
    activeLabelKey,
    activeSection,
    agentIdParam,
    isNewRoute,
    openFromRoute,
    router,
    setStep,
    setView,
    stepIndex,
    syncRouteAfterCreate,
    updateTabTitle,
    view,
    wizardMode,
  };
}
