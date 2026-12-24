<script lang="ts" setup>
import type { AiEdgeKind } from '@mud/contracts/ai';

import { computed, reactive, watch } from 'vue';

import { FormInput, FormSelect } from '@/components/global/form';
import { Alert, FormItem, RadioGroup } from 'antdv-next';

import { useAgentDraftContext } from '../../composables/agent-draft-context';
import { useWorkflowEditor } from '../../composables/use-workflow-editor';
import AgentWorkflowParams from './AgentWorkflowParams.vue';

defineOptions({ name: 'AgentOrchestrationTab' });

const { draft, form, t } = useAgentDraftContext();
const { formRules } = draft;
const editor = useWorkflowEditor({ form, t });

// 只有进入 graph 才拉组件清单：config 用户不产生无谓请求
watch(
  () => form.orchestrationMode,
  (mode) => {
    if (mode === 'graph') {
      void editor.loadComponents();
    }
  },
  { immediate: true },
);

const modeOptions = computed(() => [
  { label: t('pages.ai.agent.orchestrationModeConfig'), value: 'config' },
  { label: t('pages.ai.agent.orchestrationModeGraph'), value: 'graph' },
]);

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

function nodeLabel(index: number, nodeId: string, name: string) {
  return `${index + 1}. ${name}（${nodeId}）`;
}
</script>

<template>
  <div class="flex flex-col gap-4">
    <FormItem
      :label="t('pages.ai.agent.orchestrationMode')"
      name="orchestrationMode"
      :rules="formRules.orchestrationMode"
      :tooltip="t('pages.ai.agent.orchestrationModeExtra')"
    >
      <RadioGroup
        v-model:value="form.orchestrationMode"
        :options="modeOptions"
      />
    </FormItem>

    <Alert
      v-if="form.orchestrationMode === 'config'"
      type="info"
      :message="t('pages.ai.agent.configHint')"
    />

    <template v-else>
      <Alert
        v-if="editor.componentsLoadFailed.value"
        type="warning"
        :message="t('pages.ai.agent.componentsLoadFailed')"
      />

      <div class="grid grid-cols-[300px_minmax(0,1fr)] gap-4">
        <!-- 调色板：分类与节点类型全部来自后端组件描述符，前端不持有副本 -->
        <div class="rounded-lg border p-3">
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

        <!-- 属性面板：节点基础信息 + paramSchema 动态参数 -->
        <div class="rounded-lg border p-3">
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

      <!-- 边编辑：拓扑显式声明，避免隐式串行造成语义歧义 -->
      <div class="rounded-lg border p-3">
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
              style="width: 180px"
              :value="edge.from"
              :options="editor.nodeOptions.value"
              @update:value="
                editor.updateEdge(index, { from: $event as string })
              "
            />
          </FormItem>
          <FormItem :label="t('pages.ai.agent.edgeTo')" class="mb-0">
            <FormSelect
              style="width: 180px"
              :value="edge.to"
              :options="editor.nodeOptions.value"
              @update:value="editor.updateEdge(index, { to: $event as string })"
            />
          </FormItem>
          <FormItem :label="t('pages.ai.agent.edgeKind')" class="mb-0">
            <FormSelect
              style="width: 140px"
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
              style="width: 220px"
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
              style="width: 180px"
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
          <a-button size="small" type="link" @click="editor.removeEdge(index)">
            {{ t('pages.ai.agent.edgeRemove') }}
          </a-button>
        </div>
        <div class="mt-3 flex flex-wrap items-end gap-2 border-t pt-3">
          <FormItem :label="t('pages.ai.agent.edgeFrom')" class="mb-0">
            <FormSelect
              style="width: 180px"
              v-model:value="edgeForm.from"
              :options="editor.nodeOptions.value"
            />
          </FormItem>
          <FormItem :label="t('pages.ai.agent.edgeTo')" class="mb-0">
            <FormSelect
              style="width: 180px"
              v-model:value="edgeForm.to"
              :options="editor.nodeOptions.value"
            />
          </FormItem>
          <FormItem :label="t('pages.ai.agent.edgeKind')" class="mb-0">
            <FormSelect
              style="width: 140px"
              v-model:value="edgeForm.kind"
              :options="editor.edgeKindOptions.value"
            />
          </FormItem>
          <a-button size="small" type="primary" @click="addEdgeRow">
            {{ t('pages.ai.agent.edgeAdd') }}
          </a-button>
        </div>
      </div>

      <!-- 编译回显：与保存/发布体检共用同一后端编译器，问题按 nodeId + field 定位 -->
      <div class="rounded-lg border p-3">
        <div class="mb-2 flex items-center gap-3">
          <div class="text-sm font-medium">
            {{ t('pages.ai.agent.compileTitle') }}
          </div>
          <a-button
            size="small"
            type="primary"
            :loading="editor.compiling.value"
            @click="editor.compile"
          >
            {{ t('pages.ai.agent.compileAction') }}
          </a-button>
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

      <div class="rounded-lg border p-3">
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
    </template>
  </div>
</template>
