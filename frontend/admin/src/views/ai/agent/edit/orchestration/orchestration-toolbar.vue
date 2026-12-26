<script lang="ts" setup>
import type { WorkflowEditorApi } from '../../composables/workflow-editor-types';

import { h } from 'vue';
import { useI18n } from 'vue-i18n';

import {
  ApartmentOutlined,
  ArrowLeftOutlined,
  CheckCircleOutlined,
  DeleteOutlined,
  PlayCircleOutlined,
  RedoOutlined,
  RollbackOutlined,
  SafetyOutlined,
  UndoOutlined,
  WarningOutlined,
} from '@antdv-next/icons';
import { Popover, Tooltip } from 'antdv-next';

defineOptions({ name: 'OrchestrationToolbar' });

const props = defineProps<{
  canRedo: boolean;
  canUndo: boolean;
  editor: WorkflowEditorApi;
  hasSelection: boolean;
  trialOpen: boolean;
}>();

const emit = defineEmits<{
  autoLayout: [];
  backConfig: [];
  deleteSelected: [];
  focusNode: [nodeId: string];
  redo: [];
  remove: [];
  trial: [];
  undo: [];
}>();

const { t } = useI18n();

function locateIssue(nodeId: string) {
  if (nodeId) {
    props.editor.selectNode(nodeId);
    emit('focusNode', nodeId);
  }
}
</script>

<template>
  <div
    class="bg-card flex shrink-0 flex-wrap items-center justify-between gap-2 rounded-lg border px-2.5 py-1.5"
  >
    <div class="flex flex-wrap items-center gap-0.5">
      <a-button size="small" type="text" @click="emit('backConfig')">
        <template #icon>
          <ArrowLeftOutlined />
        </template>
        {{ t('pages.ai.agent.orchBackConfig') }}
      </a-button>
      <span class="bg-border mx-1 h-4 w-px"></span>
      <Tooltip>
        <template #title>{{ t('pages.ai.agent.orchUndo') }}</template>
        <a-button
          size="small"
          type="text"
          :disabled="!canUndo"
          @click="emit('undo')"
        >
          <UndoOutlined />
        </a-button>
      </Tooltip>
      <Tooltip>
        <template #title>{{ t('pages.ai.agent.orchRedo') }}</template>
        <a-button
          size="small"
          type="text"
          :disabled="!canRedo"
          @click="emit('redo')"
        >
          <RedoOutlined />
        </a-button>
      </Tooltip>
      <Tooltip>
        <template #title
          >{{ t('pages.ai.agent.nodeDelete') }} (Delete)</template
        >
        <a-button
          size="small"
          type="text"
          danger
          :disabled="!hasSelection"
          @click="emit('deleteSelected')"
        >
          <DeleteOutlined />
        </a-button>
      </Tooltip>
      <span class="bg-border mx-1 h-4 w-px"></span>
      <Tooltip>
        <template #title>{{ t('pages.ai.agent.orchAutoLayout') }}</template>
        <a-button size="small" type="text" @click="emit('autoLayout')">
          <ApartmentOutlined />
        </a-button>
      </Tooltip>
    </div>

    <div class="flex flex-wrap items-center gap-1.5">
      <Popover
        v-if="editor.issues.value.length > 0"
        trigger="click"
        placement="bottomRight"
      >
        <template #content>
          <div class="max-h-64 w-80 overflow-y-auto">
            <button
              v-for="(issue, index) in editor.issues.value"
              :key="`${issue.nodeId}-${index}`"
              type="button"
              class="hover:bg-muted block w-full rounded px-2 py-1.5 text-left text-xs"
              @click="locateIssue(issue.nodeId)"
            >
              <span class="font-mono font-medium text-red-500">{{
                issue.nodeId || '-'
              }}</span>
              <span class="text-muted-foreground ml-1 font-mono text-[11px]">{{
                issue.field
              }}</span>
              <div class="mt-0.5">{{ issue.message }}</div>
            </button>
          </div>
        </template>
        <button
          type="button"
          class="mr-1 inline-flex cursor-pointer items-center gap-1 rounded-full bg-red-500/10 px-2.5 py-1 text-xs font-medium text-red-500"
        >
          <WarningOutlined />
          {{
            t('pages.ai.agent.orchCompileIssuesShort', {
              count: editor.issues.value.length,
            })
          }}
        </button>
      </Popover>
      <span
        v-else-if="editor.lastResult.value?.success"
        class="mr-1 inline-flex items-center gap-1 rounded-full bg-emerald-500/10 px-2.5 py-1 text-xs text-emerald-600"
      >
        <CheckCircleOutlined />
        {{ t('pages.ai.agent.orchCompilePassedShort') }}
      </span>

      <a-button
        size="small"
        :loading="editor.compiling.value"
        @click="editor.compile()"
      >
        <template #icon>
          <SafetyOutlined />
        </template>
        {{ t('pages.ai.agent.compileAction') }}
      </a-button>
      <a-button
        size="small"
        :type="trialOpen ? 'primary' : 'default'"
        :icon="h(PlayCircleOutlined)"
        @click="emit('trial')"
      >
        {{ t('pages.ai.agent.orchestrationTryRun') }}
      </a-button>
      <a-button
        size="small"
        danger
        type="text"
        :icon="h(RollbackOutlined)"
        @click="emit('remove')"
      >
        {{ t('pages.ai.agent.orchestrationRemove') }}
      </a-button>
    </div>
  </div>
</template>
