<script lang="ts" setup>
import type { WorkflowEditorApi } from '../../composables/workflow-editor-types';

import { computed } from 'vue';
import { useI18n } from 'vue-i18n';

import {
  ArrowLeftOutlined,
  CopyOutlined,
  DeleteOutlined,
} from '@antdv-next/icons';
import { Tooltip } from 'antdv-next';

import OrchestrationEdgeInspector from './orchestration-edge-inspector.vue';
import OrchestrationNodeInspector from './orchestration-node-inspector.vue';
import OrchestrationOverview from './orchestration-overview.vue';
import { duplicateWorkflowNode } from './workflow-canvas-ops';

defineOptions({ name: 'OrchestrationInspector' });

const props = defineProps<{ editor: WorkflowEditorApi }>();

const emit = defineEmits<{ focusNode: [nodeId: string] }>();

const { t } = useI18n();

const hasSelection = computed(
  () =>
    props.editor.selectedEdgeIndex.value >= 0 ||
    Boolean(props.editor.selectedNode.value),
);

const headerTitle = computed(() =>
  props.editor.selectedEdgeIndex.value >= 0
    ? t('pages.ai.agent.orchEdgeSettingsTitle')
    : t('pages.ai.agent.orchNodeSettingsTitle'),
);

function duplicateSelectedNode() {
  duplicateWorkflowNode(props.editor);
}

function removeSelectedNode() {
  const selected = props.editor.selectedNode.value;
  // Begin 为流程入口不可删除，与画布工具条、快捷键的删除规则保持一致
  if (!selected || selected.type === 'Begin') {
    return;
  }
  props.editor.removeNode(selected.nodeId);
}
</script>

<template>
  <div class="flex min-h-0 flex-1 flex-col overflow-hidden">
    <div
      v-if="hasSelection"
      class="flex h-9 shrink-0 items-center gap-1.5 border-b px-2.5"
    >
      <Tooltip>
        <template #title>{{ t('pages.ai.agent.orchBackOverview') }}</template>
        <a-button
          size="small"
          type="text"
          class="-ml-1"
          @click="editor.clearSelection()"
        >
          <ArrowLeftOutlined class="text-xs" />
        </a-button>
      </Tooltip>
      <span class="truncate text-xs font-semibold">{{ headerTitle }}</span>
      <div
        v-if="editor.selectedNode.value"
        class="ml-auto flex shrink-0 items-center gap-1"
      >
        <a-button size="small" type="text" @click="duplicateSelectedNode">
          <template #icon>
            <CopyOutlined />
          </template>
          {{ t('pages.ai.agent.orchDuplicateNode') }}
        </a-button>
        <a-button
          size="small"
          type="text"
          danger
          :disabled="editor.selectedNode.value.type === 'Begin'"
          @click="removeSelectedNode"
        >
          <template #icon>
            <DeleteOutlined />
          </template>
          {{ t('pages.ai.agent.nodeDelete') }}
        </a-button>
      </div>
    </div>
    <div class="min-h-0 flex-1 overflow-y-auto p-3">
      <OrchestrationEdgeInspector
        v-if="editor.selectedEdgeIndex.value >= 0"
        :editor="editor"
      />
      <OrchestrationNodeInspector
        v-else-if="editor.selectedNode.value"
        :editor="editor"
      />
      <OrchestrationOverview
        v-else
        :editor="editor"
        @focus-node="emit('focusNode', $event)"
      />
    </div>
  </div>
</template>
