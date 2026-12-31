import type { ID } from '@/api/common';

import type { Component } from 'vue';
import type { LocationQueryRaw } from 'vue-router';

import type {
  AgentDraftApi,
  AgentDraftForm,
  AgentDraftTabKey,
  AgentDraftTranslate,
} from './agent-draft-context';

import { computed, onActivated, onDeactivated, ref, watch } from 'vue';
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

/** 编辑页路由与视图状态：标签页、向导步骤、配置/编排视图切换与加载 */
export function useAgentEditPage(
  form: AgentDraftForm,
  draft: AgentDraftApi,
  t: AgentDraftTranslate,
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
    return replaceQuery({ view: next === 'graph' ? 'graph' : undefined });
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

  let loadedRouteId: string | undefined;
  let loadedTemplateKey = '';

  function routeTemplateKey() {
    return typeof route.query.templateKey === 'string'
      ? route.query.templateKey
      : '';
  }

  async function syncRouteAfterCreate(agentId: ID) {
    const query = { ...route.query };
    delete query.templateKey;
    await router.replace({ path: `/ai/agent-edit/index/${agentId}`, query });
    loadedRouteId = String(agentId);
    loadedTemplateKey = '';
  }

  let applyingTemplateKey: string | undefined;
  async function applyTemplate(templateKey: string) {
    if (applyingTemplateKey === templateKey) {
      return;
    }
    applyingTemplateKey = templateKey;
    try {
      const prefill = await aiAgentTemplateApply(templateKey);
      form.agentKey = prefill.agentKey ?? form.agentKey;
      form.name = prefill.name ?? form.name;
      form.description = prefill.description ?? form.description;
      draft.applyConfig(prefill.configJson, prefill.knowledgeIds ?? undefined);
      // 预填只是起点而非用户编辑：重置脏基线，避免自动保存把未保存的新草稿直接落库
      draft.markPristine();
      // 套用成功即消费模板参数，避免标签复用/重新激活时再次套用并生成新标识
      loadedTemplateKey = '';
      // graph 模板直接进入编排视图，避免用户找不到刚套用的图
      await replaceQuery({
        templateKey: undefined,
        ...(form.orchestrationMode === 'graph' ? { view: 'graph' } : {}),
      });
      window.message.success(
        t('pages.ai.agent.templateApplied', { name: prefill.name ?? '' }),
      );
    } catch (error) {
      console.error(error);
      window.message.error(t('pages.ai.agent.templateApplyFailed'));
    } finally {
      applyingTemplateKey = undefined;
    }
  }

  /** 加载失败态：保留错误页并可重试，不把失败身份记为已加载造成死缓存 */
  const loadFailed = ref(false);

  async function openFromRoute(): Promise<boolean> {
    const routeId = agentIdParam.value;
    const templateKey = routeTemplateKey();
    loadFailed.value = false;
    const ok = await draft.open(isNewRoute.value ? undefined : (routeId as ID));
    if (!ok) {
      loadedRouteId = undefined;
      loadedTemplateKey = '';
      loadFailed.value = true;
      updateTabTitle();
      return false;
    }
    loadedRouteId = routeId;
    loadedTemplateKey = isNewRoute.value ? templateKey : '';
    if (isNewRoute.value && templateKey) {
      await applyTemplate(templateKey);
    }
    updateTabTitle();
    return true;
  }

  /** 发布、版本历史操作后按当前实体重建会话，使草稿标识与乐观锁版本回到最新 */
  async function reloadSession(): Promise<boolean> {
    const routeId = agentIdParam.value;
    const targetId = isNewRoute.value
      ? draft.currentAgentId.value
      : (routeId as ID);
    const ok = await draft.open(targetId);
    if (!ok) {
      loadFailed.value = true;
      return false;
    }
    loadFailed.value = false;
    loadedRouteId = targetId === undefined ? routeId : String(targetId);
    loadedTemplateKey = '';
    updateTabTitle();
    return true;
  }

  /**
   * 按当前地址校正本实例草稿：KeepAlive 按路径缓存实例，后台实例被停用时
   * 不应响应其他路由；重新激活或参数/模板变化时再按需重载。
   */
  let active = true;
  let reconcileRunning = false;

  async function reconcileRoute() {
    if (!active || reconcileRunning) {
      return;
    }
    const rawAgentId = route.params.agentId;
    if (typeof rawAgentId !== 'string' || rawAgentId.length === 0) {
      return;
    }
    const templateKey = routeTemplateKey();
    const nextIdentity = `${rawAgentId}|${templateKey}`;
    if (nextIdentity === `${loadedRouteId ?? ''}|${loadedTemplateKey}`) {
      return;
    }
    reconcileRunning = true;
    try {
      await openFromRoute();
    } finally {
      reconcileRunning = false;
    }
  }

  onActivated(() => {
    active = true;
    void reconcileRoute();
  });
  onDeactivated(() => {
    active = false;
  });

  watch(
    () => [route.params.agentId, route.query.templateKey] as const,
    () => {
      void reconcileRoute();
    },
    { flush: 'post' },
  );

  return {
    activeLabelKey,
    activeSection,
    agentIdParam,
    isNewRoute,
    loadFailed,
    openFromRoute,
    reloadSession,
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
