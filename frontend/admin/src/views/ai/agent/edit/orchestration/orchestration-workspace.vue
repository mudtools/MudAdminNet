<script lang="ts" setup>
import type { ID } from '@/api/common';
import type {
  AiEdgeKind,
  AiWorkflowProjectionWarning,
} from '@mud/contracts/ai';

import { computed, h, reactive, ref, watch } from 'vue';

import { aiAgentProjectOrchestration } from '@/api/ai/agent';
import { FormInput, FormSelect } from '@/components/global/form';
import { BranchesOutlined } from '@antdv-next/icons';
import { Alert, FormItem } from 'antdv-next';

import AgentWorkflowParams from '../../components/agent-draft/AgentWorkflowParams.vue';
import { useAgentDraftContext } from '../../composables/agent-draft-context';
import { useWorkflowEditor } from '../../composables/use-workflow-editor';
import OrchestrationEmptyIllustration from './orchestration-empty-illustration.vue';

defineOptions({ name: 'AgentOrchestrationWorkspace' });

const emit = defineEmits<{
  config: [];
  locate: [sectionKey: string];
  preview: [];
}>();

const { draft, form, t } = useAgentDraftContext();
const editor = useWorkflowEditor({ form, t });

const entering = ref(false);
const warnings = ref<AiWorkflowProjectionWarning[]>([]);

const isGraph = computed(
  () => form.orchestrationMode === 'graph' && !!form.workflow,
);

watch(
  () => [form.orchestrationMode, !!form.workflow] as const,
  ([mode, hasWorkflow]) => {
    if (mode === 'graph' && hasWorkflow) {
      void editor.loadComponents();
    }
  },
  { immediate: true },
);

const selectedNode = computed(() => editor.selectedNode.value);
const selectedDescriptor = computed(() =>
  selectedNode.value ? editor.descriptorOf(selectedNode.value.type) : undefined,
);

const edgeForm = reactive<{ from: string; kind: AiEdgeKind; to: string }>({
  from: '',
  kind: 'sequential',
  to: '',
});

function addEdgeRow() {
  const added = editor.addEdge(edgeForm.from, edgeForm.to, edgeForm.kind);
  if (!added) {
    window.message.warning(t('pages.ai.agent.edgeAddFailed'));
    return;
  }
  edgeForm.from = '';
  edgeForm.to = '';
  edgeForm.kind = 'sequential';
}

async function saveQuiet(): Promise<ID | undefined> {
  const outcome = await draft.saveDraft({
    close: false,
    publishGuide: false,
    validate: false,
  });
  if (!outcome.ok) {
    window.message.warning(t('pages.ai.agent.orchestrationRemoveNeedSave'));
    return undefined;
  }
  return outcome.agentId ?? draft.currentAgentId.value;
}

function precheck(): boolean {
  if (!form.modelKey.trim() || !form.promptKey.trim()) {
    window.message.warning(t('pages.ai.agent.orchestrationSetModelFirst'));
    emit('config');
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
    // 首次进入：先保存草稿拿到版本与草稿 ID，再让后端投影初始图
    const agentId = (await saveQuiet()) ?? draft.currentAgentId.value;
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
    await editor.loadComponents();
    window.message.success(t('pages.ai.agent.orchestrationLoaded'));
    await editor.compile();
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
      form.orchestrationMode = 'config';
      form.workflow = null;
      warnings.value = [];
      await saveQuiet();
      emit('config');
    },
  });
}

function dismissWarnings() {
  warnings.value = [];
}

function warningSection(field: string): string {
  if (field.startsWith('prompt.')) {
    return 'runtime';
  }
  if (field.startsWith('knowledge.')) {
    return 'knowledge';
  }
  if (field.startsWith('skills.')) {
    return 'skills';
  }
  return 'basic';
}

function locateWarning(field: string) {
  emit('locate', warningSection(field));
}

function nodeLabel(index: number, nodeId: string, name: string) {
  return `${index + 1}. ${name}（${nodeId}）`;
}
</script>

<template>
  <div class="flex min-h-0 flex-1 flex-col gap-3 overflow-hidden">
    <div
      v-if="!isGraph"
      class="bg-card flex flex-1 flex-col items-center justify-center gap-3 rounded-lg border p-6 text-center"
    >
      <OrchestrationEmptyIllustration
        class="mb-4 h-auto w-[520px] max-w-full"
      />
      <div class="text-base font-medium">
        {{ t('pages.ai.agent.orchestrationSummaryTitle') }}
      </div>
      <div class="text-muted-foreground max-w-xl text-sm leading-6">
        {{ t('pages.ai.agent.orchestrationSummaryDesc') }}
      </div>
      <a-button
        :icon="h(BranchesOutlined)"
        :loading="entering"
        class="mt-1"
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
        show-icon
        type="warning"
      >
        <template #description>
          <div class="flex flex-col gap-1">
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
            <div>
              <a-button size="small" @click="dismissWarnings">
                {{ t('pages.ai.agent.orchestrationWarningsDismiss') }}
              </a-button>
            </div>
          </div>
        </template>
      </Alert>

      <div class="flex shrink-0 flex-wrap items-center gap-2">
        <a-button @click="emit('config')">
          {{ t('pages.ai.agent.editorViewConfig') }}
        </a-button>
        <a-button @click="emit('preview')">
          {{ t('pages.ai.agent.orchestrationTryRun') }}
        </a-button>
        <a-button :loading="editor.compiling.value" @click="editor.compile()">
          {{ t('pages.ai.agent.compileAction') }}
        </a-button>
        <a-button danger @click="removeOrchestration">
          {{ t('pages.ai.agent.orchestrationRemove') }}
        </a-button>
        <span class="text-muted-foreground ml-auto text-xs">
          {{ t('pages.ai.agent.orchestrationSavedHint') }}
        </span>
      </div>

      <Alert
        v-if="editor.componentsLoadFailed.value"
        class="shrink-0"
        :message="t('pages.ai.agent.componentsLoadFailed')"
        type="warning"
      />

      <div
        class="grid min-h-0 flex-1 grid-cols-[240px_minmax(0,1fr)_340px] gap-3 overflow-hidden"
      >
        <div
          class="bg-card flex min-h-0 flex-col overflow-y-auto rounded-lg border p-3"
        >
          <div class="mb-2 text-sm font-medium">
            {{ t('pages.ai.agent.paletteTitle') }}
          </div>
          <div
            v-for="group in editor.categories.value"
            :key="group.category"
            class="mb-3"
          >
            <div class="text-muted-foreground mb-1 text-xs">
              {{ group.category }}
            </div>
            <div class="flex flex-wrap gap-1">
              <a-button
                v-for="item in group.items"
                :key="item.type"
                size="small"
                @click="editor.addNode(item.type)"
              >
                {{ item.displayName }}
              </a-button>
            </div>
          </div>
          <div
            v-if="editor.categories.value.length === 0"
            class="text-muted-foreground text-xs"
          >
            {{ t('pages.ai.agent.componentsLoading') }}
          </div>

          <div class="border-border mt-4 border-t pt-3">
            <div class="mb-2 text-sm font-medium">
              {{ t('pages.ai.agent.nodeListTitle') }}
            </div>
            <div
              v-if="(editor.workflow.value?.nodes?.length ?? 0) === 0"
              class="text-muted-foreground text-xs"
            >
              {{ t('pages.ai.agent.nodeListEmpty') }}
            </div>
            <div
              v-for="(node, index) in editor.workflow.value?.nodes ?? []"
              :key="node.nodeId"
              class="hover:bg-muted/60 mb-1 flex items-center justify-between rounded px-2 py-1"
              :class="{
                'bg-muted': editor.selectedNodeId.value === node.nodeId,
              }"
            >
              <button
                type="button"
                class="min-w-0 flex-1 truncate text-left text-xs"
                @click="editor.selectNode(node.nodeId)"
              >
                {{ nodeLabel(index, node.nodeId, node.name) }}
              </button>
              <a-button
                size="small"
                type="link"
                @click="editor.removeNode(node.nodeId)"
              >
                {{ t('pages.ai.agent.nodeDelete') }}
              </a-button>
            </div>
          </div>
        </div>

        <div class="flex min-h-0 min-w-0 flex-col gap-3 overflow-y-auto pr-1">
          <div class="bg-card shrink-0 rounded-lg border p-3">
            <div class="mb-2 flex items-center gap-3">
              <div class="text-sm font-medium">
                {{ t('pages.ai.agent.compileTitle') }}
              </div>
            </div>
            <div
              v-if="!editor.lastResult.value && !editor.compileError.value"
              class="text-muted-foreground text-xs"
            >
              {{ t('pages.ai.agent.compileEmpty') }}
            </div>
            <Alert
              v-if="editor.compileError.value"
              type="error"
              :message="editor.compileError.value"
            />
            <Alert
              v-else-if="editor.lastResult.value?.success"
              type="success"
              :message="
                t('pages.ai.agent.compilePassed', {
                  hash: editor.lastResult.value.semanticHash ?? '-',
                })
              "
            />
            <div
              v-else-if="editor.issues.value.length > 0"
              class="flex flex-col gap-1"
            >
              <div class="text-xs font-medium">
                {{ t('pages.ai.agent.compileIssuesTitle') }}
              </div>
              <button
                v-for="(issue, index) in editor.issues.value"
                :key="`${issue.nodeId}-${issue.field}-${index}`"
                type="button"
                class="text-left text-xs text-red-500 hover:underline"
                @click="issue.nodeId && editor.selectNode(issue.nodeId)"
              >
                {{ t('pages.ai.agent.issueNode', { nodeId: issue.nodeId }) }}
                {{ issue.field }} · {{ issue.message }}
              </button>
            </div>
          </div>

          <div class="bg-card shrink-0 rounded-lg border p-3">
            <div class="mb-2 text-sm font-medium">
              {{ t('pages.ai.agent.edgesTitle') }}
            </div>
            <div
              v-if="(editor.workflow.value?.edges?.length ?? 0) === 0"
              class="text-muted-foreground text-xs"
            >
              {{ t('pages.ai.agent.edgeEmpty') }}
            </div>
            <div
              v-for="(edge, index) in editor.workflow.value?.edges ?? []"
              :key="`${edge.from}-${edge.to}-${index}`"
              class="mb-2 flex flex-wrap items-end gap-2"
            >
              <FormItem :label="t('pages.ai.agent.edgeFrom')" class="mb-0">
                <FormSelect
                  style="width: 150px"
                  :value="edge.from"
                  :options="editor.nodeOptions.value"
                  @update:value="
                    editor.updateEdge(index, { from: $event as string })
                  "
                />
              </FormItem>
              <FormItem :label="t('pages.ai.agent.edgeTo')" class="mb-0">
                <FormSelect
                  style="width: 150px"
                  :value="edge.to"
                  :options="editor.nodeOptions.value"
                  @update:value="
                    editor.updateEdge(index, { to: $event as string })
                  "
                />
              </FormItem>
              <FormItem :label="t('pages.ai.agent.edgeKind')" class="mb-0">
                <FormSelect
                  style="width: 120px"
                  :value="edge.kind"
                  :options="editor.edgeKindOptions.value"
                  @update:value="
                    editor.updateEdge(index, { kind: $event as AiEdgeKind })
                  "
                />
              </FormItem>
              <FormItem
                v-if="edge.kind === 'branch'"
                :label="t('pages.ai.agent.edgeCondition')"
                class="mb-0"
              >
                <FormInput
                  style="width: 180px"
                  :value="edge.condition ?? ''"
                  :tooltip="t('pages.ai.agent.edgeConditionExtra')"
                  @update:value="
                    editor.updateEdge(index, { condition: $event || null })
                  "
                />
              </FormItem>
              <FormItem
                v-if="edge.kind === 'fan_in'"
                :label="t('pages.ai.agent.edgeDataFrom')"
                class="mb-0"
              >
                <FormSelect
                  style="width: 150px"
                  allow-clear
                  :value="edge.dataFrom ?? undefined"
                  :options="editor.nodeOptions.value"
                  :tooltip="t('pages.ai.agent.edgeDataFromExtra')"
                  @update:value="
                    editor.updateEdge(index, {
                      dataFrom: ($event || null) as string | null,
                    })
                  "
                />
              </FormItem>
              <a-button
                size="small"
                type="link"
                @click="editor.removeEdge(index)"
              >
                {{ t('pages.ai.agent.edgeRemove') }}
              </a-button>
            </div>
            <div class="mt-3 flex flex-wrap items-end gap-2 border-t pt-3">
              <FormItem :label="t('pages.ai.agent.edgeFrom')" class="mb-0">
                <FormSelect
                  style="width: 150px"
                  v-model:value="edgeForm.from"
                  :options="editor.nodeOptions.value"
                />
              </FormItem>
              <FormItem :label="t('pages.ai.agent.edgeTo')" class="mb-0">
                <FormSelect
                  style="width: 150px"
                  v-model:value="edgeForm.to"
                  :options="editor.nodeOptions.value"
                />
              </FormItem>
              <FormItem :label="t('pages.ai.agent.edgeKind')" class="mb-0">
                <FormSelect
                  style="width: 120px"
                  v-model:value="edgeForm.kind"
                  :options="editor.edgeKindOptions.value"
                />
              </FormItem>
              <a-button size="small" type="primary" @click="addEdgeRow">
                {{ t('pages.ai.agent.edgeAdd') }}
              </a-button>
            </div>
          </div>

          <div class="bg-card shrink-0 rounded-lg border p-3">
            <div class="mb-2 text-sm font-medium">
              {{ t('pages.ai.agent.variablesTitle') }}
            </div>
            <div class="text-muted-foreground mb-2 text-xs">
              {{ t('pages.ai.agent.variablesReadonly') }}
            </div>
            <div
              v-if="editor.variablesEntries.value.length === 0"
              class="text-muted-foreground text-xs"
            >
              {{ t('pages.ai.agent.variablesEmpty') }}
            </div>
            <div
              v-for="variable in editor.variablesEntries.value"
              :key="variable.key"
              class="text-xs"
            >
              {{ variable.key }}：{{ variable.type ?? 'string' }}
            </div>
          </div>
        </div>

        <div
          class="bg-card flex min-h-0 flex-col overflow-y-auto rounded-lg border p-3"
        >
          <div v-if="!selectedNode" class="text-muted-foreground text-xs">
            {{ t('pages.ai.agent.selectedNodeEmpty') }}
          </div>
          <template v-else>
            <div class="mb-3 grid grid-cols-2 gap-3">
              <FormItem :label="t('pages.ai.agent.nodeId')">
                <FormInput :value="selectedNode?.nodeId" readonly />
                <div class="text-muted-foreground mt-1 text-xs">
                  {{ t('pages.ai.agent.nodeIdExtra') }}
                </div>
              </FormItem>
              <FormItem :label="t('pages.ai.agent.nodeName')">
                <FormInput
                  :value="selectedNode?.name"
                  @update:value="editor.setNodeName($event)"
                />
              </FormItem>
            </div>
            <div class="mb-3">
              <FormItem :label="t('pages.ai.agent.nodeDisplayName')">
                <FormInput
                  :value="selectedNode?.displayName ?? ''"
                  :placeholder="selectedNode?.name"
                  @update:value="editor.setNodeDisplayName($event || null)"
                />
              </FormItem>
            </div>
            <div
              v-if="selectedDescriptor?.description"
              class="text-muted-foreground mb-3 text-xs"
            >
              {{ selectedDescriptor.description }}
            </div>
            <AgentWorkflowParams
              :schema="selectedDescriptor?.paramSchema"
              :model-value="selectedNode?.params ?? null"
              @update:model-value="
                editor.setNodeParams(editor.selectedNodeId.value, $event)
              "
            />
          </template>
        </div>
      </div>
    </template>
  </div>
</template>
