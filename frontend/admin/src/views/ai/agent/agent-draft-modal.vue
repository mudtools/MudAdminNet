<script lang="ts" setup>
import type { ID } from '@/api/common';

import type { AgentDraftCallbacks } from './composables/agent-draft-context';

import { provide, reactive } from 'vue';

import { aiAgentTemplateApply } from '@/api/ai/orchestration';
import { useVbenModal } from '@/components';
import { useI18n } from '@mud/ui/locales';
import { Form, TabPane, Tabs } from 'antdv-next';

import PromptModal from '../prompt/prompt-modal.vue';
import AgentPreviewDialog from './agent-preview-dialog.vue';
import AgentBasicTab from './components/agent-draft/AgentBasicTab.vue';
import AgentInteractionTab from './components/agent-draft/AgentInteractionTab.vue';
import AgentKnowledgeTab from './components/agent-draft/AgentKnowledgeTab.vue';
import AgentOrchestrationTab from './components/agent-draft/AgentOrchestrationTab.vue';
import AgentRuntimeTab from './components/agent-draft/AgentRuntimeTab.vue';
import AgentSkillsTab from './components/agent-draft/AgentSkillsTab.vue';
import { getDefaultValues } from './composables/agent-draft-config';
import { AGENT_DRAFT_CONTEXT_KEY } from './composables/agent-draft-context';
import {
  AGENT_DRAFT_LABEL_COL,
  useAgentDraft,
} from './composables/use-agent-draft';
import { useAgentOptions } from './composables/use-agent-options';

import './components/agent-draft/agent-draft.css';

defineOptions({ name: 'AgentDraftModal' });

const emit = defineEmits<{ publish: [agentId: ID]; reload: [] }>();

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};

/** 表单用 reactive 对象而非 ref：provide/inject 后所有 Tab 共享同一引用 */
const form = reactive(getDefaultValues());

// draft 由回调读取，避免 options ↔ draft 相互依赖（getContext 仅在事件期调用）
function getContext() {
  return {
    currentAgentId: draft.currentAgentId.value,
    isUpdate: draft.isUpdate.value,
  };
}

const options = useAgentOptions(form, getContext, t);

const callbacks: AgentDraftCallbacks = {
  close: async () => {
    await modalApi.close();
  },
  lock: (locked: boolean) => modalApi.lock(locked),
  onPublish: (agentId) => emit('publish', agentId),
  onReload: () => emit('reload'),
};

const draft = useAgentDraft(form, options, t, callbacks);

const {
  activeTab,
  agentVersionId,
  bindForm,
  bindFormBody,
  confirm,
  dirty,
  isBuiltIn,
  loading,
  saving,
  title,
  validationError,
} = draft;

const [BasicModal, modalApi] = useVbenModal({
  /** 隐藏弹窗内容区滚动条：技能列表在固定高度容器内独立滚动，小屏仍可滚轮浏览 */
  contentClass:
    'overflow-y-auto [scrollbar-width:none] [&::-webkit-scrollbar]:hidden',
  /** 有未保存修改时关闭需二次确认，避免误丢整页配置 */
  async onBeforeClose() {
    if (!dirty.value) {
      return true;
    }
    return new Promise<boolean>((resolve) => {
      window.modal.confirm({
        title: t('pages.ai.agent.discardChangesTitle'),
        content: t('pages.ai.agent.discardChangesContent'),
        okText: t('pages.ai.agent.discardChangesOk'),
        cancelText: t('pages.ai.agent.continueEditing'),
        onCancel: () => resolve(false),
        onOk: () => resolve(true),
      });
    });
  },
  async onOpenChange(isOpen) {
    if (!isOpen) {
      return null;
    }
    modalApi.modalLoading(true);
    try {
      const { agentId, templateKey } = modalApi.getData() as {
        agentId?: ID;
        templateKey?: string;
      };
      await draft.open(agentId, async () => {
        await modalApi.close();
      });
      // 模板只在「新建」入口套用；编辑既有草稿时绝不覆盖用户配置
      if (templateKey && !agentId) {
        await applyTemplate(templateKey);
      }
    } finally {
      modalApi.modalLoading(false);
    }
    return null;
  },
});

/**
 * 内联新建提示词：新建智能体时往往还没有可用提示词（默认部署只有内置助手那一条），
 * 先离开弹窗去提示词中心会丢掉整页编辑，所以在这里就地创建并选中。
 */
const [PromptModalComponent, promptModalApi] = useVbenModal({
  connectedComponent: PromptModal,
});

/** 草稿试聊抽屉：只在存在草稿版本后可用 */
const [PreviewDialog, previewApi] = useVbenModal({
  connectedComponent: AgentPreviewDialog,
});

function createPrompt() {
  promptModalApi.setData({});
  promptModalApi.open();
}

function handlePreview() {
  // 面板内没有选中的真实智能体，基础交互配置直接用当前表单值快照
  draft.openPreview((payload) => {
    previewApi.setData(payload);
    previewApi.open();
  });
}

/** 套用内置模板：预填草稿（含编排 DSL），服务端不落库，仍需保存草稿。 */
async function applyTemplate(templateKey: string) {
  try {
    const prefill = await aiAgentTemplateApply(templateKey);
    form.agentKey = prefill.agentKey ?? form.agentKey;
    form.name = prefill.name ?? form.name;
    form.description = prefill.description ?? form.description;
    draft.applyConfig(prefill.configJson, prefill.knowledgeIds ?? undefined);
    // graph 模板直接切到编排页，避免用户找不到刚套用的图
    if (form.orchestrationMode === 'graph') {
      draft.activeTab.value = 'orchestration';
    }
    window.message.success(
      t('pages.ai.agent.templateApplied', { name: prefill.name ?? '' }),
    );
  } catch (error) {
    console.error(error);
    window.message.error(t('pages.ai.agent.templateApplyFailed'));
  }
}

provide(AGENT_DRAFT_CONTEXT_KEY, {
  createPrompt,
  draft,
  form,
  options,
  t,
});
</script>

<template>
  <BasicModal :title="title" width="min(960px, 94vw)">
    <div v-if="loading" class="text-muted-foreground py-6 text-center text-sm">
      {{ t('pages.ai.agent.loading') }}
    </div>
    <Form
      v-else
      :ref="bindForm"
      :label-col="AGENT_DRAFT_LABEL_COL"
      :model="form"
    >
      <div
        v-if="isBuiltIn"
        class="text-muted-foreground mb-3 rounded-md border border-dashed px-3 py-2 text-xs"
      >
        {{ t('pages.ai.agent.builtInTip') }}
      </div>
      <div
        v-if="validationError"
        class="border-destructive/40 text-destructive mb-3 rounded-md border border-dashed px-3 py-2 text-xs"
      >
        {{ validationError }}
      </div>
      <div class="agent-draft-form" :ref="bindFormBody">
        <Tabs v-model:active-key="activeTab" size="small">
          <TabPane key="basic" :tab="t('pages.ai.agent.tabBasic')" force-render>
            <AgentBasicTab />
          </TabPane>
          <TabPane
            key="runtime"
            :tab="t('pages.ai.agent.tabRuntime')"
            force-render
          >
            <AgentRuntimeTab />
          </TabPane>
          <TabPane
            key="knowledge"
            :tab="t('pages.ai.agent.tabKnowledge')"
            force-render
          >
            <AgentKnowledgeTab />
          </TabPane>
          <TabPane
            key="orchestration"
            :tab="t('pages.ai.agent.tabOrchestration')"
            force-render
          >
            <AgentOrchestrationTab />
          </TabPane>
          <TabPane
            key="skills"
            :tab="t('pages.ai.agent.tabSkills')"
            force-render
          >
            <AgentSkillsTab />
          </TabPane>
          <TabPane
            key="interaction"
            :tab="t('pages.ai.agent.tabInteraction')"
            force-render
          >
            <AgentInteractionTab />
          </TabPane>
        </Tabs>
      </div>
    </Form>
    <PromptModalComponent @reload="draft.promptCreated" />
    <PreviewDialog />
    <template #footer>
      <div class="flex w-full items-center justify-between gap-3">
        <div class="flex min-w-0 items-center gap-3">
          <a-button
            :disabled="loading || !agentVersionId"
            :title="
              agentVersionId ? undefined : t('pages.ai.agent.previewNeedSave')
            "
            @click="handlePreview"
          >
            {{ t('pages.ai.agent.previewAction') }}
          </a-button>
          <span class="text-muted-foreground text-left text-xs">
            {{ t('pages.ai.agent.draftOnlyHint') }}
          </span>
        </div>
        <div class="flex shrink-0 gap-2">
          <a-button @click="modalApi.close()">{{
            t('pages.common.cancel')
          }}</a-button>
          <a-button
            :disabled="loading"
            :loading="saving"
            type="primary"
            @click="confirm"
          >
            {{ t('pages.ai.agent.saveDraft') }}
          </a-button>
        </div>
      </div>
    </template>
  </BasicModal>
</template>
