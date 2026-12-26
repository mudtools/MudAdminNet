<script lang="ts" setup>
import type { AiWorkflowProjectionWarning } from '@mud/contracts/ai';

import type { AgentPreviewPayload } from '../../composables/agent-draft-context';

import {
  computed,
  defineAsyncComponent,
  h,
  nextTick,
  onBeforeUnmount,
  onMounted,
  ref,
  watch,
} from 'vue';

import { aiAgentProjectOrchestration } from '@/api/ai/agent';
import { BranchesOutlined } from '@antdv-next/icons';
import { Alert } from 'antdv-next';

import { useAgentDraftContext } from '../../composables/agent-draft-context';
import { useWorkflowEditor } from '../../composables/use-workflow-editor';
import OrchestrationCanvas from './orchestration-canvas.vue';
import OrchestrationEmptyIllustration from './orchestration-empty-illustration.vue';
import OrchestrationInspector from './orchestration-inspector.vue';
import OrchestrationPalette from './orchestration-palette.vue';
import OrchestrationToolbar from './orchestration-toolbar.vue';
import { useWorkflowHistory } from './use-workflow-history';
import { isTypingElement, warningSectionOf } from './workflow-canvas-ops';

defineOptions({ name: 'AgentOrchestrationWorkspace' });

const emit = defineEmits<{
  config: [];
  locate: [sectionKey: string];
  preview: [];
}>();

interface CanvasExpose {
  autoLayoutAndFit: () => void;
  centerNode: (nodeId: string) => void;
  fitView: () => void;
}

const OrchestrationTrialPanel = defineAsyncComponent(
  () => import('./orchestration-trial-panel.vue'),
);

const { draft, form, t } = useAgentDraftContext();
const editor = useWorkflowEditor({ form, t });
const history = useWorkflowHistory(
  () => form.workflow,
  (dsl) => {
    form.workflow = dsl;
  },
);

const canvasRef = ref<CanvasExpose>();
const entering = ref(false);
const warnings = ref<AiWorkflowProjectionWarning[]>([]);
const trialOpen = ref(false);
const trialReloadKey = ref(0);
const trialPayload = ref<AgentPreviewPayload | null>(null);
let compiledOnEntry = false;

const isGraph = computed(
  () => form.orchestrationMode === 'graph' && !!form.workflow,
);
const hasSelection = computed(
  () =>
    editor.selectedEdgeIndex.value >= 0 || Boolean(editor.selectedNode.value),
);

watch(
  () => [form.orchestrationMode, !!form.workflow] as const,
  ([mode, hasWorkflow]) => {
    if (mode === 'graph' && hasWorkflow) {
      void editor.loadComponents().then(async () => {
        if (!compiledOnEntry) {
          compiledOnEntry = true;
          await editor.compile();
        }
        await nextTick();
        canvasRef.value?.fitView();
      });
    }
  },
  { immediate: true },
);

function deleteSelected() {
  if (editor.selectedEdgeIndex.value >= 0) {
    editor.removeEdge(editor.selectedEdgeIndex.value);
    return;
  }
  const selected = editor.selectedNode.value;
  if (selected && selected.type !== 'Begin') {
    editor.removeNode(selected.nodeId);
  }
}

function onKeydown(event: KeyboardEvent) {
  if (isTypingElement(event.target)) {
    return;
  }
  const key = event.key.toLowerCase();
  if (key === 'delete' || key === 'backspace') {
    if (hasSelection.value) {
      event.preventDefault();
      deleteSelected();
    }
    return;
  }
  if ((event.ctrlKey || event.metaKey) && key === 'z') {
    event.preventDefault();
    if (event.shiftKey) {
      history.redo();
    } else {
      history.undo();
    }
  } else if ((event.ctrlKey || event.metaKey) && key === 'y') {
    event.preventDefault();
    history.redo();
  }
}

onMounted(() => window.addEventListener('keydown', onKeydown));
onBeforeUnmount(() => window.removeEventListener('keydown', onKeydown));

async function saveQuiet() {
  const outcome = await draft.saveDraft({
    close: false,
    publishGuide: false,
    validate: false,
  });
  if (!outcome.ok) {
    window.message.warning(t('pages.ai.agent.orchestrationRemoveNeedSave'));
    return null;
  }
  return outcome;
}

function precheck() {
  if (!form.modelKey.trim() || !form.promptKey.trim()) {
    window.message.warning(t('pages.ai.agent.orchestrationSetModelFirst'));
    emit('locate', 'runtime');
    return false;
  }
  return true;
}

async function enterOrchestration() {
  if (!precheck()) {
    return;
  }
  entering.value = true;
  try {
    const savedBefore = await saveQuiet();
    const agentId = savedBefore?.agentId ?? draft.currentAgentId.value;
    if (!agentId) {
      return;
    }
    const result = await aiAgentProjectOrchestration(agentId);
    if (!result?.workflow) {
      window.message.error(t('pages.ai.agent.orchestrationProjectFailed'));
      return;
    }
    form.orchestrationMode = 'graph';
    form.workflow = result.workflow;
    warnings.value = result.warnings ?? [];
    const saved = await draft.saveDraft({
      close: false,
      publishGuide: false,
      validate: false,
    });
    if (!saved.ok) {
      return;
    }
    history.reset();
    await editor.loadComponents();
    window.message.success(t('pages.ai.agent.orchestrationLoaded'));
    await editor.compile();
    await nextTick();
    canvasRef.value?.fitView();
  } catch (error) {
    console.error(error);
    window.message.error(t('pages.ai.agent.orchestrationProjectFailed'));
  } finally {
    entering.value = false;
  }
}

function removeOrchestration() {
  window.modal.confirm({
    title: t('pages.ai.agent.orchestrationRemoveTitle'),
    content: t('pages.ai.agent.orchestrationRemoveContent'),
    okText: t('pages.ai.agent.orchestrationRemoveOk'),
    okType: 'danger',
    onOk: async () => {
      trialOpen.value = false;
      form.orchestrationMode = 'config';
      form.workflow = null;
      warnings.value = [];
      history.reset();
      await saveQuiet();
      emit('config');
    },
  });
}

function focusNode(nodeId: string) {
  nextTick(() => canvasRef.value?.centerNode(nodeId));
}

async function reloadTrial() {
  await editor.compile();
  if (editor.issues.value.length > 0) {
    window.message.warning(t('pages.ai.agent.orchestrationCompileBeforeRun'));
    return;
  }
  const outcome = await saveQuiet();
  if (!outcome) {
    return;
  }
  draft.openPreview((payload) => {
    trialPayload.value = payload;
    trialOpen.value = true;
    trialReloadKey.value += 1;
  });
}

async function toggleTrial() {
  if (trialOpen.value) {
    trialOpen.value = false;
    return;
  }
  await reloadTrial();
}

function locateWarning(field: string) {
  emit('locate', warningSectionOf(field));
}
</script>

<template>
  <div class="flex min-h-0 flex-1 flex-col gap-2.5 overflow-hidden">
    <div
      v-if="!isGraph"
      class="bg-card flex flex-1 flex-col items-center justify-center gap-3 overflow-y-auto rounded-lg border p-6 text-center"
    >
      <OrchestrationEmptyIllustration
        class="mb-2 h-auto w-[640px] max-w-full"
      />
      <div class="text-base font-medium">
        {{ t('pages.ai.agent.orchestrationSummaryTitle') }}
      </div>
      <div class="text-muted-foreground max-w-xl text-sm leading-6">
        {{ t('pages.ai.agent.orchestrationSummaryDesc') }}
      </div>
      <div
        class="mt-1 flex flex-wrap items-center justify-center gap-2 text-xs"
      >
        <span class="bg-muted/60 rounded-md px-2.5 py-1">
          {{ t('pages.ai.agent.orchSummaryModel') }}:
          <b class="font-mono">{{ form.modelKey || '-' }}</b>
        </span>
        <span class="bg-muted/60 rounded-md px-2.5 py-1">
          {{ t('pages.ai.agent.orchSummaryKnowledgeLabel') }}:
          <b>{{ form.knowledgeIds.length }}</b>
        </span>
        <span class="bg-muted/60 rounded-md px-2.5 py-1">
          {{ t('pages.ai.agent.orchSummaryToolsLabel') }}:
          <b>{{ form.toolNames.length }}</b>
        </span>
      </div>
      <a-button
        :icon="h(BranchesOutlined)"
        :loading="entering"
        class="mt-2"
        type="primary"
        @click="enterOrchestration"
      >
        {{ t('pages.ai.agent.orchestrationEnter') }}
      </a-button>
    </div>

    <template v-else>
      <Alert
        v-if="warnings.length > 0"
        class="shrink-0"
        :message="
          t('pages.ai.agent.orchestrationWarningsTitle', {
            count: warnings.length,
          })
        "
        closable
        show-icon
        type="warning"
        @close="warnings = []"
      >
        <template #description>
          <div class="flex max-h-20 flex-col gap-0.5 overflow-y-auto">
            <button
              v-for="(warning, index) in warnings"
              :key="`${warning.field}-${index}`"
              type="button"
              class="text-left text-xs hover:underline"
              @click="locateWarning(warning.field)"
            >
              <span class="font-mono">{{ warning.field }}</span> ·
              {{ warning.message }}
              <span v-if="warning.suggestion" class="text-muted-foreground">
                （{{ t('pages.ai.agent.orchestrationWarningSuggestion') }}：{{
                  warning.suggestion
                }}）
              </span>
            </button>
          </div>
        </template>
      </Alert>

      <Alert
        v-if="editor.componentsLoadFailed.value"
        class="shrink-0"
        :message="t('pages.ai.agent.componentsLoadFailed')"
        show-icon
        type="warning"
      />

      <OrchestrationToolbar
        :can-redo="history.canRedo.value"
        :can-undo="history.canUndo.value"
        :editor="editor"
        :has-selection="hasSelection"
        :trial-open="trialOpen"
        @auto-layout="canvasRef?.autoLayoutAndFit()"
        @back-config="emit('config')"
        @delete-selected="deleteSelected"
        @focus-node="focusNode"
        @redo="history.redo()"
        @remove="removeOrchestration"
        @trial="toggleTrial"
        @undo="history.undo()"
      />

      <div class="flex min-h-0 flex-1 gap-3 overflow-hidden">
        <OrchestrationPalette
          class="w-[236px] shrink-0"
          :editor="editor"
          @focus-node="focusNode"
        />

        <div class="flex min-h-0 min-w-0 flex-1 flex-col">
          <OrchestrationCanvas
            ref="canvasRef"
            class="min-h-0 flex-1"
            :editor="editor"
          />
          <div
            class="text-muted-foreground flex shrink-0 items-center justify-between px-1 pt-1.5 text-[11px]"
          >
            <span>
              {{ t('pages.ai.agent.orchNodeCountLabel') }}
              {{ form.workflow?.nodes?.length ?? 0 }} ·
              {{ t('pages.ai.agent.orchEdgeCountLabel') }}
              {{ form.workflow?.edges?.length ?? 0 }}
            </span>
            <span>{{ t('pages.ai.agent.orchestrationSavedHint') }}</span>
          </div>
        </div>

        <OrchestrationTrialPanel
          v-if="trialOpen"
          class="w-[380px] shrink-0"
          :agent-version-id="trialPayload?.agentVersionId"
          :preview-agent-basic="trialPayload?.previewAgentBasic"
          :reload-key="trialReloadKey"
          @close="trialOpen = false"
          @open-modal="emit('preview')"
          @reload="reloadTrial"
        />
        <OrchestrationInspector
          v-else
          class="w-[320px] shrink-0"
          :editor="editor"
          @focus-node="focusNode"
        />
      </div>
    </template>
  </div>
</template>
