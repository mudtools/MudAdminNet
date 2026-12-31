<script lang="ts" setup>
import type { AgentPreviewPayload } from '../composables/agent-draft-context';
import type { AgentEditOrchestrationHandle } from '../composables/use-agent-edit-actions';

import { computed, h, onMounted, provide, reactive, ref } from 'vue';

import { Page, useVbenModal } from '@/components';
import { useTabs } from '@/hooks';
import {
  BranchesOutlined,
  CloseOutlined,
  CloudUploadOutlined,
  HistoryOutlined,
  MessageOutlined,
  MoreOutlined,
  PlayCircleOutlined,
  SaveOutlined,
  SlidersOutlined,
} from '@antdv-next/icons';
import { useI18n } from '@mud/ui/locales';
import { Alert, Dropdown, Form, Tag, Tooltip } from 'antdv-next';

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
import { useAgentEditActions } from '../composables/use-agent-edit-actions';
import {
  AGENT_EDIT_SECTION_ICONS,
  AGENT_EDIT_SECTIONS,
  useAgentEditPage,
} from '../composables/use-agent-edit-page';
import { useAgentOptions } from '../composables/use-agent-options';
import OrchestrationWorkspace from './orchestration/orchestration-workspace.vue';

import '../components/agent-draft/agent-draft.css';

defineOptions({ name: 'AgentEditPage' });

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};

const form = reactive(getDefaultValues());

const options = useAgentOptions(
  form,
  () => ({
    currentAgentId: draft.currentAgentId.value,
    isUpdate: draft.isUpdate.value,
  }),
  t,
);
const draft = useAgentDraft(form, options, t);
const page = useAgentEditPage(form, draft, t);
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
  isBuiltIn,
  loading,
  saving,
  validationError,
} = draft;
const { saveState, saveStateIcon, saveStateText } = autosave;

/** 保存统一入口：供编排工作区与发布/版本流程复用同一队列 */
function saveNow(validate: boolean) {
  return autosave.performSave(validate);
}

const {
  activeLabelKey,
  activeSection,
  loadFailed,
  setStep,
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

const orchestrationRef = ref<AgentEditOrchestrationHandle>();

const {
  changeView,
  handleLocate,
  handlePreview,
  handlePreviewEntry,
  handlePublish,
  handleRemoveOrchestration,
  handleRetryLoad,
  handleSave,
  handleVersionReload,
  handleVersions,
  handleWizardFinish,
  publishing,
} = useAgentEditActions({
  autosave,
  draft,
  form,
  orchestrationRef,
  page,
  previewOpen: (payload: AgentPreviewPayload) => {
    previewApi.setData(payload);
    previewApi.open();
  },
  t,
  versionModalApi,
});

async function handleCloseTab() {
  await closeCurrentTab();
}

provide(AGENT_DRAFT_CONTEXT_KEY, {
  createPrompt,
  draft,
  form,
  options,
  saveNow,
  t,
});

onMounted(async () => {
  await page.openFromRoute();
  autosave.markSaved();
});
</script>

<template>
  <Page
    auto-content-height
    :title="form.name.trim() || t('pages.ai.agent.editorNewTabTitle')"
    :content-class="
      view === 'graph'
        ? 'flex min-h-0 flex-col gap-2'
        : 'flex min-h-0 flex-col gap-3'
    "
    extra-class="max-lg:basis-full max-lg:flex max-lg:justify-end"
    header-class="items-center flex-wrap gap-y-2 px-4 py-2.5"
  >
    <template #title>
      <div class="flex min-w-0 items-center gap-2">
        <span
          aria-hidden="true"
          class="icon-[lucide--brain-circuit] text-primary size-5 shrink-0"
        ></span>
        <span class="truncate text-lg font-semibold">
          {{ form.name.trim() || t('pages.ai.agent.editorNewTabTitle') }}
        </span>
        <Tooltip v-if="isBuiltIn">
          <template #title>{{ t('pages.ai.agent.builtInTip') }}</template>
          <Tag color="blue" class="mr-0 shrink-0">
            {{ t('pages.ai.agent.orchBuiltInTag') }}
          </Tag>
        </Tooltip>
      </div>
    </template>
    <template #extra>
      <div class="flex flex-wrap items-center justify-end gap-1.5">
        <div class="flex items-center gap-1">
          <a-button
            size="small"
            :icon="h(SlidersOutlined)"
            :type="view === 'config' ? 'primary' : 'default'"
            @click="changeView('config')"
          >
            {{ t('pages.ai.agent.editorViewConfig') }}
          </a-button>
          <a-button
            size="small"
            :icon="h(BranchesOutlined)"
            :type="view === 'graph' ? 'primary' : 'default'"
            @click="changeView('graph')"
          >
            {{ t('pages.ai.agent.editorViewGraph') }}
          </a-button>
        </div>
        <Tooltip>
          <template #title>{{ t('pages.ai.agent.editPageBrief') }}</template>
          <span
            class="mr-1 ml-1 flex items-center gap-1 text-xs"
            :class="
              saveState === 'conflict' || saveState === 'failed'
                ? 'text-destructive'
                : 'text-muted-foreground'
            "
          >
            <component :is="saveStateIcon" />
            {{ saveStateText }}
          </span>
        </Tooltip>
        <a-button
          v-access:code="['ai:agent:edit']"
          size="small"
          :disabled="loading || (view === 'config' && !agentVersionId)"
          :icon="h(view === 'graph' ? PlayCircleOutlined : MessageOutlined)"
          @click="handlePreviewEntry"
        >
          {{
            view === 'graph'
              ? t('pages.ai.agent.orchestrationTryRun')
              : t('pages.ai.agent.previewAction')
          }}
        </a-button>
        <a-button
          v-access:code="['ai:agent:edit']"
          size="small"
          :disabled="loading"
          :icon="h(SaveOutlined)"
          :loading="saving"
          @click="handleSave"
        >
          {{ t('pages.ai.agent.saveDraft') }}
        </a-button>
        <a-button
          v-access:code="['ai:agent:publish']"
          size="small"
          type="primary"
          :disabled="loading || publishing || !agentVersionId"
          :icon="h(CloudUploadOutlined)"
          :loading="publishing"
          @click="handlePublish"
        >
          {{ t('pages.ai.agent.publish') }}
        </a-button>
        <Tooltip>
          <template #title>{{ t('pages.ai.agent.versionHistory') }}</template>
          <a-button
            v-access:code="['ai:agent:query']"
            size="small"
            :icon="h(HistoryOutlined)"
            :disabled="!draft.currentAgentId.value"
            @click="handleVersions"
          />
        </Tooltip>
        <Dropdown
          v-if="view === 'graph'"
          placement="bottomRight"
          :menu="{
            items: [
              {
                key: 'remove',
                label: t('pages.ai.agent.orchestrationRemove'),
                danger: true,
              },
            ],
            onClick: handleRemoveOrchestration,
          }"
          :trigger="['click']"
        >
          <a-button
            v-access:code="['ai:agent:edit']"
            size="small"
            :icon="h(MoreOutlined)"
          />
        </Dropdown>
        <Tooltip>
          <template #title>{{ t('pages.ai.agent.editorCloseTab') }}</template>
          <a-button
            size="small"
            :icon="h(CloseOutlined)"
            @click="handleCloseTab"
          />
        </Tooltip>
      </div>
    </template>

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
    <div
      v-else-if="loadFailed"
      class="flex flex-1 flex-col items-center justify-center gap-3"
    >
      <Alert
        :message="t('pages.ai.agent.editorLoadFailed')"
        show-icon
        type="error"
      />
      <a-button type="primary" @click="handleRetryLoad">
        {{ t('pages.ai.agent.editorRetryLoad') }}
      </a-button>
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
          ref="orchestrationRef"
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
                  </div>
                  <div
                    v-if="
                      form.orchestrationMode === 'graph' &&
                      activeSection === 'interaction'
                    "
                    class="border-primary/30 bg-primary/5 text-primary rounded-md border border-dashed px-3 py-2 text-xs"
                  >
                    {{ t('pages.ai.agent.orchestrationInteractionHint') }}
                  </div>
                </div>
                <div class="min-h-0 flex-1 overflow-y-auto p-4">
                  <component :is="activeComponent" />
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
    <AgentVersionModalComponent @reload="handleVersionReload" />
  </Page>
</template>
