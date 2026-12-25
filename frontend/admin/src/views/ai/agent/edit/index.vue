<script lang="ts" setup>
import type { AiAgent } from '@/api/ai/agent/model';

import type { AgentDraftCallbacks } from '../composables/agent-draft-context';

import { computed, h, onMounted, provide, reactive } from 'vue';

import { aiAgentInfo } from '@/api/ai/agent';
import { Page, useVbenModal } from '@/components';
import { useTabs } from '@/hooks';
import {
  BranchesOutlined,
  CloseOutlined,
  CloudUploadOutlined,
  HistoryOutlined,
  MessageOutlined,
  SaveOutlined,
  SlidersOutlined,
} from '@antdv-next/icons';
import { useI18n } from '@mud/ui/locales';
import { Alert, Form } from 'antdv-next';

import PromptModal from '../../prompt/prompt-modal.vue';
import AgentPreviewDialog from '../agent-preview-dialog.vue';
import AgentVersionModal from '../agent-version-modal.vue';
import AgentBasicTab from '../components/agent-draft/AgentBasicTab.vue';
import AgentInteractionTab from '../components/agent-draft/AgentInteractionTab.vue';
import AgentKnowledgeTab from '../components/agent-draft/AgentKnowledgeTab.vue';
import AgentRuntimeTab from '../components/agent-draft/AgentRuntimeTab.vue';
import AgentSkillsTab from '../components/agent-draft/AgentSkillsTab.vue';
import { getDefaultValues } from '../composables/agent-draft-config';
import { AGENT_DRAFT_CONTEXT_KEY } from '../composables/agent-draft-context';
import { useAgentAutosave } from '../composables/use-agent-autosave';
import {
  AGENT_DRAFT_LABEL_COL,
  useAgentDraft,
} from '../composables/use-agent-draft';
import {
  AGENT_EDIT_SECTION_ICONS,
  AGENT_EDIT_SECTIONS,
  AGENT_EDIT_TAKEN_OVER_KEYS,
  useAgentEditPage,
} from '../composables/use-agent-edit-page';
import { useAgentOptions } from '../composables/use-agent-options';
import { publishAgent } from '../publish-action';
import OrchestrationWorkspace from './orchestration/orchestration-workspace.vue';

import '../components/agent-draft/agent-draft.css';

defineOptions({ name: 'AgentEditPage' });

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};

const form = reactive(getDefaultValues());

const callbacks: AgentDraftCallbacks = {
  close: async () => {
    await page.router.push('/ai/agent');
  },
  lock: () => {},
  onPublish: () => {},
  onReload: () => {},
};

const options = useAgentOptions(
  form,
  () => ({
    currentAgentId: draft.currentAgentId.value,
    isUpdate: draft.isUpdate.value,
  }),
  t,
);
const draft = useAgentDraft(form, options, t, callbacks);
const page = useAgentEditPage(form, draft, t, callbacks);
const autosave = useAgentAutosave(form, draft, {
  canAutosave: () =>
    form.name.trim().length > 0 && form.agentKey.trim().length > 0,
  onCreated: async (outcome) => {
    if (outcome.agentId) {
      await page.syncRouteAfterCreate(outcome.agentId);
    }
  },
  t,
});

const {
  agentVersionId,
  bindForm,
  bindFormBody,
  dirty,
  isBuiltIn,
  loading,
  saving,
  validationError,
} = draft;
const { saveState, saveStateIcon, saveStateText } = autosave;

const {
  activeLabelKey,
  activeSection,
  router,
  setStep,
  setView,
  stepIndex,
  view,
  wizardMode,
} = page;

const SECTION_COMPONENTS: Record<string, unknown> = {
  basic: AgentBasicTab,
  interaction: AgentInteractionTab,
  knowledge: AgentKnowledgeTab,
  runtime: AgentRuntimeTab,
  skills: AgentSkillsTab,
};
const activeComponent = computed(() => SECTION_COMPONENTS[activeSection.value]);
const takenOver = computed(
  () =>
    form.orchestrationMode === 'graph' &&
    AGENT_EDIT_TAKEN_OVER_KEYS.has(activeSection.value),
);

const [PromptModalComponent, promptModalApi] = useVbenModal({
  connectedComponent: PromptModal,
});
const [PreviewDialog, previewApi] = useVbenModal({
  connectedComponent: AgentPreviewDialog,
});
const [AgentVersionModalComponent, versionModalApi] = useVbenModal({
  connectedComponent: AgentVersionModal,
});
const { closeCurrentTab } = useTabs();

function createPrompt() {
  promptModalApi.setData({});
  promptModalApi.open();
}

/** 切视图前先冲刷自动保存，避免未落盘修改在视图切换时被覆盖 */
async function changeView(next: 'config' | 'graph') {
  await autosave.flushAutosave();
  setView(next);
}

/** 未映射项定位：切回配置视图并跳到对应分节 */
async function handleLocate(sectionKey: string) {
  const index = AGENT_EDIT_SECTIONS.findIndex(
    (section) => section.key === sectionKey,
  );
  await changeView('config');
  if (index >= 0) {
    setStep(index);
  }
}

async function handleCloseTab() {
  await closeCurrentTab();
}

async function handleSave() {
  const outcome = await autosave.performSave(true);
  if (outcome?.ok) {
    window.message.success(t('pages.ai.agent.publishAfterSaveTitle'));
  }
}

async function handlePreview() {
  if (dirty.value && form.name.trim() && form.agentKey.trim()) {
    const outcome = await autosave.performSave(false);
    if (!outcome?.ok) {
      return;
    }
  }
  draft.openPreview((payload) => {
    previewApi.setData(payload);
    previewApi.open();
  });
}

async function handlePublish() {
  const outcome = await autosave.performSave(true);
  const agentId = outcome?.ok
    ? (outcome.agentId ?? draft.currentAgentId.value)
    : undefined;
  if (!agentId) {
    return;
  }
  const row: AiAgent | null = await aiAgentInfo(agentId);
  if (row) {
    await publishAgent(row, { refresh: async () => {}, router, t });
  }
}

function handleVersions() {
  const agentId = draft.currentAgentId.value;
  if (!agentId) {
    return;
  }
  versionModalApi.setData({ agentId, name: form.name });
  versionModalApi.open();
}

async function handleWizardFinish() {
  const outcome = await autosave.performSave(true);
  if (!outcome?.ok) {
    return;
  }
  window.message.success(t('pages.ai.agent.editorFinishHint'));
}

provide(AGENT_DRAFT_CONTEXT_KEY, { createPrompt, draft, form, options, t });

onMounted(async () => {
  await page.openFromRoute();
  autosave.markSaved();
});
</script>

<template>
  <Page
    auto-content-height
    icon="icon-[lucide--brain-circuit]"
    :description="t('pages.ai.agent.editPageBrief')"
    :title="form.name.trim() || t('pages.ai.agent.editorNewTabTitle')"
    content-class="flex min-h-0 flex-col gap-3"
    extra-class="max-lg:basis-full max-lg:flex max-lg:justify-end"
    header-class="flex-wrap gap-y-2"
  >
    <template #extra>
      <div class="flex flex-wrap items-center justify-end gap-2">
        <div class="flex items-center gap-1">
          <a-button
            :icon="h(SlidersOutlined)"
            :type="view === 'config' ? 'primary' : 'default'"
            @click="changeView('config')"
          >
            {{ t('pages.ai.agent.editorViewConfig') }}
          </a-button>
          <a-button
            :icon="h(BranchesOutlined)"
            :type="view === 'graph' ? 'primary' : 'default'"
            @click="changeView('graph')"
          >
            {{ t('pages.ai.agent.editorViewGraph') }}
          </a-button>
        </div>
        <span
          class="flex items-center gap-1 text-xs"
          :class="
            saveState === 'conflict' || saveState === 'failed'
              ? 'text-destructive'
              : 'text-muted-foreground'
          "
        >
          <component :is="saveStateIcon" />
          {{ saveStateText }}
        </span>
        <a-button
          v-access:code="['ai:agent:edit']"
          :disabled="loading || !agentVersionId"
          :icon="h(MessageOutlined)"
          :title="
            agentVersionId ? undefined : t('pages.ai.agent.previewNeedSave')
          "
          @click="handlePreview"
        >
          {{ t('pages.ai.agent.previewAction') }}
        </a-button>
        <a-button
          v-access:code="['ai:agent:edit']"
          :disabled="loading"
          :icon="h(SaveOutlined)"
          :loading="saving"
          @click="handleSave"
        >
          {{ t('pages.ai.agent.saveDraft') }}
        </a-button>
        <a-button
          v-access:code="['ai:agent:publish']"
          :disabled="loading || !agentVersionId"
          :icon="h(CloudUploadOutlined)"
          @click="handlePublish"
        >
          {{ t('pages.ai.agent.publish') }}
        </a-button>
        <a-button
          v-access:code="['ai:agent:query']"
          :disabled="!draft.currentAgentId.value"
          :icon="h(HistoryOutlined)"
          @click="handleVersions"
        >
          {{ t('pages.ai.agent.versionHistory') }}
        </a-button>
        <a-button :icon="h(CloseOutlined)" @click="handleCloseTab">
          {{ t('pages.ai.agent.editorCloseTab') }}
        </a-button>
      </div>
    </template>

    <Alert
      v-if="isBuiltIn"
      class="shrink-0"
      :message="t('pages.ai.agent.builtInTip')"
      show-icon
      type="info"
    />
    <Alert
      v-if="validationError"
      class="shrink-0"
      :message="validationError"
      show-icon
      type="error"
    />
    <div
      v-if="loading"
      class="text-muted-foreground flex flex-1 items-center justify-center text-sm"
    >
      {{ t('pages.ai.agent.loading') }}
    </div>
    <Form
      v-else
      :ref="bindForm"
      :label-col="AGENT_DRAFT_LABEL_COL"
      :model="form"
      class="flex min-h-0 flex-1 flex-col overflow-hidden"
    >
      <div
        class="agent-draft-form flex min-h-0 flex-1 flex-col overflow-hidden"
        :ref="bindFormBody"
      >
        <OrchestrationWorkspace
          v-if="view === 'graph'"
          @config="changeView('config')"
          @locate="handleLocate"
          @preview="handlePreview"
        />
        <template v-else>
          <div class="flex min-h-0 flex-1 flex-col gap-3">
            <div
              v-if="wizardMode"
              class="flex shrink-0 flex-wrap items-center gap-1"
            >
              <a-button
                v-for="(section, index) in AGENT_EDIT_SECTIONS"
                :key="section.key"
                :type="index === stepIndex ? 'primary' : 'default'"
                size="small"
                @click="setStep(index)"
              >
                {{ index + 1 }}. {{ t(`pages.ai.agent.${section.titleKey}`) }}
              </a-button>
            </div>
            <div
              :class="
                wizardMode
                  ? 'flex min-h-0 flex-1 flex-col'
                  : 'grid min-h-0 flex-1 grid-cols-[200px_minmax(0,1fr)] gap-4 overflow-hidden'
              "
            >
              <aside
                v-if="!wizardMode"
                class="bg-card border-border flex min-h-0 flex-col overflow-hidden rounded-lg border"
              >
                <div
                  class="text-muted-foreground border-border border-b px-3 py-2.5 text-xs font-medium"
                >
                  {{ t('pages.ai.agent.editorSectionNavTitle') }}
                </div>
                <nav class="min-h-0 flex-1 space-y-0.5 overflow-y-auto p-2">
                  <button
                    v-for="(section, index) in AGENT_EDIT_SECTIONS"
                    :key="section.key"
                    type="button"
                    :aria-current="index === stepIndex ? 'step' : undefined"
                    class="flex w-full items-center gap-2 rounded-md px-3 py-2 text-left text-sm transition-colors"
                    :class="
                      index === stepIndex
                        ? 'bg-primary/10 text-primary font-medium'
                        : 'text-muted-foreground hover:bg-muted/60 hover:text-foreground'
                    "
                    @click="setStep(index)"
                  >
                    <component
                      :is="AGENT_EDIT_SECTION_ICONS[section.key]"
                      class="text-sm"
                    />
                    <span class="truncate">
                      {{ t(`pages.ai.agent.${section.titleKey}`) }}
                    </span>
                  </button>
                </nav>
              </aside>

              <div
                class="bg-card flex min-h-0 min-w-0 flex-col overflow-hidden rounded-lg border"
              >
                <div class="shrink-0 space-y-3 border-b px-4 py-3">
                  <div class="flex flex-wrap items-center gap-2">
                    <div class="flex items-center gap-2 text-sm font-medium">
                      <component
                        :is="AGENT_EDIT_SECTION_ICONS[activeSection]"
                        class="text-primary"
                      />
                      {{ t(`pages.ai.agent.${activeLabelKey}`) }}
                    </div>
                    <a-button
                      v-if="takenOver"
                      size="small"
                      type="link"
                      @click="changeView('graph')"
                    >
                      {{ t('pages.ai.agent.editorViewGraph') }}
                    </a-button>
                  </div>
                  <div
                    v-if="takenOver"
                    class="border-primary/30 bg-primary/5 text-primary rounded-md border border-dashed px-3 py-2 text-xs"
                  >
                    {{ t('pages.ai.agent.orchestrationTakenOver') }}
                  </div>
                  <div
                    v-else-if="
                      form.orchestrationMode === 'graph' &&
                      activeSection === 'interaction'
                    "
                    class="border-primary/30 bg-primary/5 text-primary rounded-md border border-dashed px-3 py-2 text-xs"
                  >
                    {{ t('pages.ai.agent.orchestrationInteractionHint') }}
                  </div>
                </div>
                <div class="min-h-0 flex-1 overflow-y-auto p-4">
                  <div :class="{ 'pointer-events-none opacity-60': takenOver }">
                    <component :is="activeComponent" />
                  </div>
                </div>
              </div>
            </div>

            <div
              v-if="wizardMode"
              class="flex shrink-0 items-center justify-between gap-2"
            >
              <a-button
                :disabled="stepIndex === 0"
                @click="setStep(stepIndex - 1)"
              >
                {{ t('pages.ai.agent.editorPrevStep') }}
              </a-button>
              <span class="text-muted-foreground text-xs">
                {{ stepIndex + 1 }} / {{ AGENT_EDIT_SECTIONS.length }}
              </span>
              <div class="flex items-center gap-2">
                <a-button
                  v-if="stepIndex < AGENT_EDIT_SECTIONS.length - 1"
                  type="primary"
                  @click="setStep(stepIndex + 1)"
                >
                  {{ t('pages.ai.agent.editorNextStep') }}
                </a-button>
                <a-button
                  v-else
                  :loading="saving"
                  type="primary"
                  @click="handleWizardFinish"
                >
                  {{ t('pages.ai.agent.editorFinish') }}
                </a-button>
              </div>
            </div>
          </div>
        </template>
      </div>
    </Form>
    <PromptModalComponent @reload="draft.promptCreated" />
    <PreviewDialog />
    <AgentVersionModalComponent @reload="() => {}" />
  </Page>
</template>
