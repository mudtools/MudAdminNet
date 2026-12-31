<script lang="ts" setup>
import type {
  AiChatStreamChunk,
  AiWorkflowProjectionWarning,
} from '@mud/contracts/ai';

import type { WorkflowEditorApi } from '../../composables/workflow-editor-types';

import { computed, defineAsyncComponent, h, nextTick, ref, watch } from 'vue';

import { aiAgentProjectOrchestration } from '@/api/ai/agent';
import {
  BranchesOutlined,
  PlayCircleOutlined,
  SlidersOutlined,
} from '@antdv-next/icons';
import { Alert } from 'antdv-next';

import { useAgentDraftContext } from '../../composables/agent-draft-context';
import { useWorkflowEditor } from '../../composables/use-workflow-editor';
import OrchestrationCanvas from './orchestration-canvas.vue';
import OrchestrationEmptyIllustration from './orchestration-empty-illustration.vue';
import OrchestrationInspector from './orchestration-inspector.vue';
import OrchestrationPalette from './orchestration-palette.vue';
import {
  saveOrchestrationQuietly,
  useOrchestrationTrial,
} from './use-orchestration-trial';
import { useWorkflowDeleteToast } from './use-workflow-delete-toast';
import { useWorkflowHistory } from './use-workflow-history';
import { useWorkflowShortcuts } from './use-workflow-shortcuts';
import { warningSectionOf } from './workflow-canvas-ops';

defineOptions({ name: 'AgentOrchestrationWorkspace' });

const emit = defineEmits<{
  config: [];
  locate: [sectionKey: string];
  preview: [options?: { onTrialStream: (chunk: AiChatStreamChunk) => void }];
}>();

interface CanvasExpose {
  autoLayoutAndFit: () => void;
  centerNode: (nodeId: string) => void;
  fitView: () => void;
}

const OrchestrationTrialPanel = defineAsyncComponent(
  () => import('./orchestration-trial-panel.vue'),
);

const { draft, form, saveNow, t } = useAgentDraftContext();
const history = useWorkflowHistory(
  () => form.workflow,
  (dsl) => {
    form.workflow = dsl;
  },
);
// 删除提示的撤销复用画布历史栈；删除入口统一收敛在编辑器，包装一层即可覆盖全部删除路径
const { notifyDeleted } = useWorkflowDeleteToast(() => history.undo());
const workflowEditor = useWorkflowEditor({ form, t });
const editor: WorkflowEditorApi = {
  ...workflowEditor,
  removeEdge: (index) => {
    workflowEditor.removeEdge(index);
    notifyDeleted('edge');
  },
  removeNode: (nodeId) => {
    workflowEditor.removeNode(nodeId);
    notifyDeleted('node');
  },
};
useWorkflowShortcuts(editor, history);

const {
  activateTrialTab,
  handleTrialStreamChunk,
  openTrial,
  reloadTrial,
  resetTrial,
  sideTab,
  trialEverOpened,
  trialNodeStates,
  trialPayload,
  trialReloadKey,
} = useOrchestrationTrial({ draft, editor, saveNow, t });

const canvasRef = ref<CanvasExpose>();
const entering = ref(false);
const warnings = ref<AiWorkflowProjectionWarning[]>([]);
let compiledOnEntry = false;

const isGraph = computed(
  () => form.orchestrationMode === 'graph' && !!form.workflow,
);

async function loadGraphView() {
  await editor.loadComponents();
  // 加载组件期间可能已回滚为非图模式：不得再编译或补建空 DSL
  if (form.orchestrationMode !== 'graph' || !form.workflow) {
    return;
  }
  if (!compiledOnEntry) {
    compiledOnEntry = true;
    await editor.compile();
  }
  await nextTick();
  if (form.orchestrationMode !== 'graph' || !form.workflow) {
    return;
  }
  canvasRef.value?.fitView();
}

watch(
  () => [form.orchestrationMode, !!form.workflow] as const,
  ([mode, hasWorkflow]) => {
    if (mode === 'graph' && hasWorkflow) {
      void loadGraphView();
    }
  },
  { immediate: true },
);

// 会话身份变化（切换/重载智能体）时复位画布撤销栈、选中态、编译态、试跑态与投影告警
watch(
  () => [draft.sessionKey.value, draft.currentAgentId.value] as const,
  () => {
    history.reset();
    compiledOnEntry = false;
    editor.clearSelection();
    editor.resetCompileState();
    resetTrial();
    warnings.value = [];
    if (form.orchestrationMode === 'graph' && form.workflow) {
      void loadGraphView();
    }
  },
);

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
  const previousMode = form.orchestrationMode;
  const previousWorkflow = form.workflow;
  let projected = false;
  let persisted = false;
  try {
    const savedBefore = await saveOrchestrationQuietly(saveNow, t);
    const agentId = draft.currentAgentId.value;
    if (!savedBefore || !agentId) {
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
    projected = true;
    const saved = await saveOrchestrationQuietly(saveNow, t);
    if (!saved) {
      form.orchestrationMode = previousMode;
      form.workflow = previousWorkflow;
      warnings.value = [];
      return;
    }
    persisted = true;
    projected = false;
    history.reset();
    await editor.loadComponents();
    window.message.success(t('pages.ai.agent.orchestrationLoaded'));
    await editor.compile();
    await nextTick();
    canvasRef.value?.fitView();
  } catch (error) {
    console.error(error);
    // 仅本地投影尚未落库时回滚；已保存成功后的本地异常不再反写，避免前后端分叉
    if (projected && !persisted) {
      form.orchestrationMode = previousMode;
      form.workflow = previousWorkflow;
      warnings.value = [];
    }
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
      const previousMode = form.orchestrationMode;
      const previousWorkflow = form.workflow;
      const previousWarnings = warnings.value;
      form.orchestrationMode = 'config';
      form.workflow = null;
      warnings.value = [];
      history.reset();
      const saved = await saveOrchestrationQuietly(saveNow, t);
      if (!saved) {
        form.orchestrationMode = previousMode;
        form.workflow = previousWorkflow;
        warnings.value = previousWarnings;
        history.reset();
        return;
      }
      resetTrial();
      emit('config');
    },
  });
}

function focusNode(nodeId: string) {
  editor.selectNode(nodeId);
  nextTick(() => canvasRef.value?.centerNode(nodeId));
}

function locateWarning(field: string) {
  emit('locate', warningSectionOf(field));
}

defineExpose({ focusNode, openTrial, removeOrchestration });
</script>

<template>
  <div class="flex min-h-0 flex-1 flex-col gap-2 overflow-hidden">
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

      <div class="flex min-h-0 flex-1 gap-2.5 overflow-hidden">
        <OrchestrationPalette :editor="editor" @focus-node="focusNode" />

        <OrchestrationCanvas
          ref="canvasRef"
          class="min-h-0 min-w-0 flex-1"
          :can-redo="history.canRedo.value"
          :can-undo="history.canUndo.value"
          :editor="editor"
          :run-states="trialNodeStates"
          @redo="history.redo()"
          @undo="history.undo()"
        />

        <div
          class="bg-card flex w-[340px] shrink-0 flex-col overflow-hidden rounded-lg border"
        >
          <div class="flex h-10 shrink-0 items-center gap-1 border-b px-2">
            <button
              type="button"
              class="cursor-pointer rounded-md px-3 py-1 text-xs font-medium transition-colors"
              :class="
                sideTab === 'props'
                  ? 'bg-primary/10 text-primary'
                  : 'text-muted-foreground hover:bg-muted'
              "
              @click="sideTab = 'props'"
            >
              <span class="inline-flex items-center gap-1.5">
                <SlidersOutlined class="text-xs" />
                {{ t('pages.ai.agent.orchPropsTab') }}
              </span>
            </button>
            <button
              type="button"
              class="cursor-pointer rounded-md px-3 py-1 text-xs font-medium transition-colors"
              :class="
                sideTab === 'trial'
                  ? 'bg-primary/10 text-primary'
                  : 'text-muted-foreground hover:bg-muted'
              "
              @click="activateTrialTab"
            >
              <span class="inline-flex items-center gap-1.5">
                <PlayCircleOutlined class="text-xs" />
                {{ t('pages.ai.agent.orchestrationTryRun') }}
              </span>
            </button>
          </div>
          <div
            v-show="sideTab === 'props'"
            class="flex min-h-0 flex-1 flex-col overflow-hidden"
          >
            <OrchestrationInspector :editor="editor" @focus-node="focusNode" />
          </div>
          <div
            v-if="trialEverOpened"
            v-show="sideTab === 'trial'"
            class="flex min-h-0 flex-1 flex-col overflow-hidden"
          >
            <OrchestrationTrialPanel
              :agent-version-id="trialPayload?.agentVersionId"
              :preview-agent-basic="trialPayload?.previewAgentBasic"
              :reload-key="trialReloadKey"
              @open-modal="
                emit('preview', { onTrialStream: handleTrialStreamChunk })
              "
              @reload="reloadTrial()"
              @stream-chunk="handleTrialStreamChunk"
            />
          </div>
        </div>
      </div>
    </template>
  </div>
</template>
