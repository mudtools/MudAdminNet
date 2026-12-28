<script lang="ts" setup>
import type { WorkflowEditorApi } from '../../composables/workflow-editor-types';

import { computed, ref } from 'vue';
import { useI18n } from 'vue-i18n';

import { Alert, FormItem, Input, Select } from 'antdv-next';

import WorkflowParamForm from './params/workflow-param-form.vue';
import { nodeAccentColor, nodeTypeIcon } from './workflow-node-style';

defineOptions({ name: 'OrchestrationNodeInspector' });

const props = defineProps<{ editor: WorkflowEditorApi }>();

const { t } = useI18n();

const node = computed(() => props.editor.selectedNode.value);
const descriptor = computed(() =>
  node.value ? props.editor.descriptorOf(node.value.type) : undefined,
);

const nodeIssues = computed(() =>
  node.value
    ? props.editor.issues.value.filter(
        (issue) => issue.nodeId === node.value?.nodeId,
      )
    : [],
);

const macroOptions = computed(() =>
  (props.editor.workflow.value?.nodes ?? [])
    .filter(
      (item) =>
        item.nodeId !== node.value?.nodeId &&
        (item.type === 'Loop' || item.type === 'Parallel'),
    )
    .map((item) => ({
      label: `${item.displayName || item.name}（${item.nodeId}）`,
      value: item.nodeId,
    })),
);

const relatedEdges = computed(() => {
  const current = node.value;
  if (!current) {
    return [];
  }
  return (props.editor.workflow.value?.edges ?? [])
    .map((edge, index) => ({ edge, index }))
    .filter(
      ({ edge }) => edge.from === current.nodeId || edge.to === current.nodeId,
    )
    .map(({ edge, index }) => ({
      index,
      text: `${edge.from} → ${edge.to} (${edge.kind})`,
    }));
});

const paramFormRef = ref<InstanceType<typeof WorkflowParamForm>>();
const graphNodes = computed(() => props.editor.workflow.value?.nodes ?? []);
const graphEdges = computed(() => props.editor.workflow.value?.edges ?? []);
const graphVariables = computed(
  () => props.editor.workflow.value?.variables ?? null,
);

function focusIssueParam(field: string) {
  const matched = /^params\.([^.\[]+)/.exec(field ?? '');
  if (matched?.[1]) {
    void paramFormRef.value?.focusParam(matched[1]);
  }
}
</script>

<template>
  <div v-if="node" class="space-y-4">
    <div class="bg-muted/30 flex items-start gap-2.5 rounded-lg border p-2.5">
      <div
        class="flex size-9 shrink-0 items-center justify-center rounded-lg text-base text-white"
        :style="{ backgroundColor: nodeAccentColor(node.type) }"
      >
        <component :is="nodeTypeIcon(node.type)" />
      </div>
      <div class="min-w-0 flex-1">
        <div class="text-xs font-semibold">
          {{ descriptor?.displayName || node.type }}
          <span class="text-muted-foreground font-mono font-normal"
            >· {{ node.type }}</span
          >
        </div>
        <div
          v-if="descriptor?.description"
          class="text-muted-foreground mt-1 text-[11px] leading-4"
        >
          {{ descriptor.description }}
        </div>
      </div>
    </div>

    <Alert
      v-if="nodeIssues.length > 0"
      :message="
        t('pages.ai.agent.orchNodeIssuesTitle', { count: nodeIssues.length })
      "
      type="error"
      show-icon
    >
      <template #description>
        <ul class="space-y-1 pl-0 text-xs">
          <li v-for="(issue, i) in nodeIssues" :key="i">
            <button
              type="button"
              class="hover:text-primary w-full rounded text-left"
              :title="issue.field"
              @click="focusIssueParam(issue.field)"
            >
              <code class="font-mono">{{ issue.field || '-' }}</code>
              · {{ issue.message }}
            </button>
          </li>
        </ul>
      </template>
    </Alert>

    <FormItem
      layout="vertical"
      class="mb-0"
      :label="t('pages.ai.agent.nodeId')"
    >
      <Input :value="node.nodeId" readonly />
    </FormItem>

    <div class="grid grid-cols-1 gap-3">
      <FormItem
        layout="vertical"
        class="mb-0"
        :label="t('pages.ai.agent.nodeName')"
      >
        <Input
          :value="node.name"
          :maxlength="128"
          @update:value="editor.setNodeName(String($event))"
        />
      </FormItem>
      <FormItem
        layout="vertical"
        class="mb-0"
        :label="t('pages.ai.agent.nodeDisplayName')"
      >
        <Input
          :value="node.displayName ?? ''"
          :placeholder="node.name"
          :maxlength="64"
          @update:value="editor.setNodeDisplayName(String($event) || null)"
        />
      </FormItem>
      <FormItem
        layout="vertical"
        class="mb-0"
        :label="t('pages.ai.agent.orchParentNode')"
        :tooltip="t('pages.ai.agent.orchParentNodeHint')"
      >
        <Select
          :value="node.parentId || undefined"
          allow-clear
          :options="macroOptions"
          :placeholder="t('pages.ai.agent.orchNone')"
          @update:value="
            editor.setNodeParent(node.nodeId, $event ? String($event) : null)
          "
        />
      </FormItem>
    </div>

    <div class="border-border border-t pt-3">
      <div class="mb-2 text-xs font-semibold">
        {{ t('pages.ai.agent.orchNodeParamsTitle') }}
      </div>
      <WorkflowParamForm
        ref="paramFormRef"
        :schema="descriptor?.paramSchema"
        :model-value="node.params ?? null"
        :node-id="node.nodeId"
        :nodes="graphNodes"
        :edges="graphEdges"
        :variables="graphVariables"
        @update:model-value="editor.setNodeParams(node.nodeId, $event)"
      />
    </div>

    <div v-if="relatedEdges.length > 0" class="border-border border-t pt-3">
      <div class="mb-2 text-xs font-semibold">
        {{ t('pages.ai.agent.orchConnectedEdges') }}
      </div>
      <div class="space-y-1">
        <button
          v-for="item in relatedEdges"
          :key="item.index"
          type="button"
          class="hover:border-primary/50 hover:text-primary bg-muted/20 w-full truncate rounded border px-2 py-1 text-left font-mono text-[10px]"
          :title="item.text"
          @click="editor.selectEdge(item.index)"
        >
          {{ item.text }}
        </button>
      </div>
    </div>
  </div>
</template>
