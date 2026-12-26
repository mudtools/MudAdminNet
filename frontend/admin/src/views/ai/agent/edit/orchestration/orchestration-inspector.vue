<script lang="ts" setup>
import type { WorkflowEditorApi } from '../../composables/workflow-editor-types';

import { computed } from 'vue';
import { useI18n } from 'vue-i18n';

import { ArrowLeftOutlined } from '@antdv-next/icons';
import { Tooltip } from 'antdv-next';

import OrchestrationEdgeInspector from './orchestration-edge-inspector.vue';
import OrchestrationNodeInspector from './orchestration-node-inspector.vue';
import OrchestrationOverview from './orchestration-overview.vue';

defineOptions({ name: 'OrchestrationInspector' });

const props = defineProps<{ editor: WorkflowEditorApi }>();

const emit = defineEmits<{ focusNode: [nodeId: string] }>();

const { t } = useI18n();

const hasSelection = computed(
  () =>
    props.editor.selectedEdgeIndex.value >= 0 ||
    Boolean(props.editor.selectedNode.value),
);

const headerTitle = computed(() => {
  if (props.editor.selectedEdgeIndex.value >= 0) {
    return t('pages.ai.agent.orchEdgeSettingsTitle');
  }
  if (props.editor.selectedNode.value) {
    return t('pages.ai.agent.orchNodeSettingsTitle');
  }
  return t('pages.ai.agent.orchGraphOverviewTitle');
});
</script>

<template>
  <aside
    class="bg-card flex min-h-0 flex-col overflow-hidden rounded-lg border"
  >
    <div class="flex h-11 shrink-0 items-center gap-1.5 border-b px-3">
      <Tooltip v-if="hasSelection">
        <template #title>
          {{ t('pages.ai.agent.orchBackOverview') }}
        </template>
        <a-button
          size="small"
          type="text"
          class="-ml-1.5"
          @click="editor.clearSelection()"
        >
          <template #icon>
            <ArrowLeftOutlined class="text-xs" />
          </template>
        </a-button>
      </Tooltip>
      <span class="truncate text-xs font-semibold">{{ headerTitle }}</span>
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
  </aside>
</template>
