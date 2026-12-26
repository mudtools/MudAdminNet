<script lang="ts" setup>
import type { WorkflowEditorApi } from '../../composables/workflow-editor-types';

import { useI18n } from 'vue-i18n';

import {
  AimOutlined,
  ApartmentOutlined,
  BlockOutlined,
  CheckCircleOutlined,
  DeleteOutlined,
  InfoCircleOutlined,
  LoadingOutlined,
  MinusOutlined,
  PlusOutlined,
  QuestionCircleOutlined,
  RedoOutlined,
  SafetyOutlined,
  UndoOutlined,
  WarningOutlined,
} from '@antdv-next/icons';
import { Popover, Tooltip } from 'antdv-next';

defineOptions({ name: 'OrchestrationToolbar' });

withDefaults(
  defineProps<{
    canRedo?: boolean;
    canUndo?: boolean;
    editor: WorkflowEditorApi;
    hasSelection: boolean;
    minimapVisible: boolean;
    zoom: number;
  }>(),
  {
    canRedo: false,
    canUndo: false,
  },
);

const emit = defineEmits<{
  autoLayout: [];
  deleteSelected: [];
  fitView: [];
  focusNode: [nodeId: string];
  redo: [];
  resetZoom: [];
  toggleMinimap: [];
  undo: [];
  zoomIn: [];
  zoomOut: [];
}>();

const { t } = useI18n();

function locateIssue(nodeId: string | undefined) {
  if (nodeId) {
    emit('focusNode', nodeId);
  }
}
</script>

<template>
  <div
    class="pointer-events-none flex items-start justify-between gap-3"
    @pointerdown.stop
  >
    <div
      class="bg-card/95 pointer-events-auto flex flex-wrap items-center gap-0.5 rounded-lg border px-1 py-0.5 shadow-sm backdrop-blur"
    >
      <Tooltip>
        <template #title>{{ t('pages.ai.agent.orchUndo') }} (Ctrl+Z)</template>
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
        <template #title>{{ t('pages.ai.agent.orchRedo') }} (Ctrl+Y)</template>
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
          >{{
            hasSelection
              ? t('pages.ai.agent.nodeDelete')
              : t('pages.ai.agent.nodeDeleteHint')
          }}
          (Delete)</template
        >
        <!-- 禁用态按钮不派发鼠标事件，需包一层才能稳定触发 Tooltip -->
        <span class="inline-flex">
          <a-button
            size="small"
            type="text"
            danger
            :disabled="!hasSelection"
            @click="emit('deleteSelected')"
          >
            <DeleteOutlined />
          </a-button>
        </span>
      </Tooltip>
      <span class="bg-border mx-0.5 h-4 w-px"></span>
      <Tooltip>
        <template #title>{{ t('pages.ai.agent.orchAutoLayout') }}</template>
        <a-button size="small" type="text" @click="emit('autoLayout')">
          <ApartmentOutlined />
        </a-button>
      </Tooltip>
      <span class="bg-border mx-0.5 h-4 w-px"></span>
      <Tooltip>
        <template #title>{{ t('pages.ai.agent.orchZoomOut') }}</template>
        <a-button size="small" type="text" @click="emit('zoomOut')">
          <MinusOutlined />
        </a-button>
      </Tooltip>
      <Tooltip>
        <template #title>{{ t('pages.ai.agent.orchResetZoom') }}</template>
        <button
          type="button"
          class="hover:bg-muted w-11 cursor-pointer rounded text-center text-xs"
          @click="emit('resetZoom')"
        >
          {{ Math.round(zoom * 100) }}%
        </button>
      </Tooltip>
      <Tooltip>
        <template #title>{{ t('pages.ai.agent.orchZoomIn') }}</template>
        <a-button size="small" type="text" @click="emit('zoomIn')">
          <PlusOutlined />
        </a-button>
      </Tooltip>
      <Tooltip>
        <template #title>{{ t('pages.ai.agent.orchFitView') }}</template>
        <a-button size="small" type="text" @click="emit('fitView')">
          <AimOutlined />
        </a-button>
      </Tooltip>
      <Tooltip>
        <template #title>{{ t('pages.ai.agent.orchMinimap') }}</template>
        <a-button
          size="small"
          type="text"
          :class="minimapVisible ? 'text-primary bg-primary/10' : ''"
          @click="emit('toggleMinimap')"
        >
          <BlockOutlined />
        </a-button>
      </Tooltip>
      <Popover trigger="hover" placement="bottomLeft">
        <template #content>
          <div class="w-72 space-y-2.5 text-xs">
            <div>
              <div class="mb-1.5 font-medium">
                {{ t('pages.ai.agent.orchLegendTitle') }}
              </div>
              <div
                class="text-muted-foreground flex flex-wrap items-center gap-3 text-[11px]"
              >
                <span class="inline-flex items-center gap-1">
                  <i class="inline-block h-0.5 w-4 bg-slate-400"></i>
                  {{ t('pages.ai.agent.edgeKindSequential') }}
                </span>
                <span class="inline-flex items-center gap-1">
                  <i class="inline-block h-0.5 w-4 bg-purple-600"></i>
                  {{ t('pages.ai.agent.edgeKindBranch') }}
                </span>
                <span class="inline-flex items-center gap-1">
                  <i class="inline-block h-0.5 w-4 bg-sky-600"></i>
                  {{ t('pages.ai.agent.edgeKindFanOut') }} /
                  {{ t('pages.ai.agent.edgeKindFanIn') }}
                </span>
              </div>
            </div>
            <div
              class="text-muted-foreground border-t pt-2 text-[11px] leading-5"
            >
              <div class="text-foreground mb-0.5 font-medium">
                {{ t('pages.ai.agent.orchDesignerTipsTitle') }}
              </div>
              <div>· {{ t('pages.ai.agent.orchTipDrag') }}</div>
              <div>· {{ t('pages.ai.agent.orchTipZoom') }}</div>
              <div>· {{ t('pages.ai.agent.orchTipShortcut') }}</div>
            </div>
          </div>
        </template>
        <a-button size="small" type="text">
          <QuestionCircleOutlined />
        </a-button>
      </Popover>
    </div>

    <div
      class="bg-card/95 pointer-events-auto flex shrink-0 items-center gap-0.5 rounded-lg border py-0.5 pr-1 pl-1.5 shadow-sm backdrop-blur"
    >
      <span
        v-if="editor.compiling.value"
        class="text-primary inline-flex items-center gap-1 rounded-full px-2 py-1 text-xs"
      >
        <LoadingOutlined />
        {{ t('pages.ai.agent.orchCompilingShort') }}
      </span>
      <Popover
        v-else-if="editor.issues.value.length > 0"
        trigger="click"
        placement="bottomRight"
      >
        <template #content>
          <div class="max-h-64 w-80 overflow-y-auto">
            <button
              v-for="(issue, index) in editor.issues.value"
              :key="`${issue.nodeId}-${index}`"
              type="button"
              class="hover:bg-muted block w-full cursor-pointer rounded px-2 py-1.5 text-left text-xs"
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
          class="inline-flex cursor-pointer items-center gap-1 rounded-full bg-red-500/10 px-2 py-1 text-xs font-medium text-red-500"
        >
          <WarningOutlined />
          {{
            t('pages.ai.agent.orchCompileIssuesShort', {
              count: editor.issues.value.length,
            })
          }}
        </button>
      </Popover>
      <Tooltip v-else-if="editor.compileError.value">
        <template #title>{{ editor.compileError.value }}</template>
        <span
          class="inline-flex items-center gap-1 rounded-full bg-red-500/10 px-2 py-1 text-xs text-red-500"
        >
          <WarningOutlined />
          {{ t('pages.ai.agent.orchValidateFailedShort') }}
        </span>
      </Tooltip>
      <span
        v-else-if="editor.lastResult.value?.success"
        class="inline-flex items-center gap-1 rounded-full bg-emerald-500/10 px-2 py-1 text-xs text-emerald-600"
      >
        <CheckCircleOutlined />
        {{ t('pages.ai.agent.orchCompilePassedShort') }}
      </span>
      <Tooltip v-else>
        <template #title>{{ t('pages.ai.agent.orchNoValidateHint') }}</template>
        <span
          class="text-muted-foreground inline-flex items-center gap-1 rounded-full px-2 py-1 text-xs"
        >
          <InfoCircleOutlined />
          {{ t('pages.ai.agent.orchNotValidatedShort') }}
        </span>
      </Tooltip>
      <span class="bg-border mx-0.5 h-4 w-px"></span>
      <Tooltip>
        <template #title>{{ t('pages.ai.agent.compileAction') }}</template>
        <a-button
          size="small"
          type="text"
          shape="circle"
          :loading="editor.compiling.value"
          @click="editor.compile()"
        >
          <template #icon>
            <SafetyOutlined v-if="!editor.compiling.value" />
          </template>
        </a-button>
      </Tooltip>
    </div>
  </div>
</template>
