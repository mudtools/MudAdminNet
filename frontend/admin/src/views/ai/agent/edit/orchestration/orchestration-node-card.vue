<script lang="ts" setup>
import type { AiWorkflowNode } from '@mud/contracts/ai';

import { computed } from 'vue';
import { useI18n } from 'vue-i18n';

import {
  ApartmentOutlined,
  CheckCircleFilled,
  CloseCircleFilled,
  CopyOutlined,
  DeleteOutlined,
  LoadingOutlined,
  PlusOutlined,
} from '@antdv-next/icons';
import { Tooltip } from 'antdv-next';

import {
  nodeAccentColor,
  nodeTypeIcon,
  summarizeNode,
} from './workflow-node-style';

defineOptions({ name: 'OrchestrationNodeCard' });

const props = defineProps<{
  issueCount?: number;
  node: AiWorkflowNode;
  /** 试运行执行状态：running / done / failed，空值不展示标记 */
  runStatus?: '' | 'done' | 'failed' | 'running';
  selected?: boolean;
}>();

const emit = defineEmits<{
  connectStart: [event: PointerEvent];
  duplicate: [node: AiWorkflowNode];
  insertAfter: [node: AiWorkflowNode];
  remove: [node: AiWorkflowNode];
  select: [nodeId: string];
}>();

const { t } = useI18n();
const accent = computed(() => nodeAccentColor(props.node.type));
const icon = computed(() => nodeTypeIcon(props.node.type));
const summary = computed(() => summarizeNode(props.node));
const title = computed(
  () => props.node.displayName?.trim() || props.node.name || props.node.nodeId,
);
</script>

<template>
  <div
    class="group bg-card relative w-full cursor-grab rounded-xl border text-left select-none active:cursor-grabbing"
    :class="[
      issueCount || runStatus === 'failed'
        ? 'border-red-500 shadow-[0_0_0_2px_rgba(239,68,68,0.14)]'
        : runStatus === 'running'
          ? 'border-primary shadow-[0_0_0_4px_rgba(22,119,255,0.24)]'
          : runStatus === 'done'
            ? 'border-emerald-500 shadow-[0_0_0_2px_rgba(16,185,129,0.16)]'
            : selected
              ? 'border-primary shadow-[0_0_0_3px_rgba(22,119,255,0.18)]'
              : 'border-border hover:border-primary/60 shadow-xs hover:shadow-md',
    ]"
    @click.stop="emit('select', node.nodeId)"
  >
    <div class="flex items-center gap-2.5 px-3 pt-2.5 pb-1.5">
      <div
        class="flex size-8 shrink-0 items-center justify-center rounded-lg text-base text-white shadow-xs"
        :style="{ backgroundColor: accent }"
      >
        <component :is="icon" />
      </div>
      <div class="min-w-0 flex-1">
        <div class="truncate text-[13px] leading-5 font-medium" :title="title">
          {{ title }}
        </div>
        <div class="text-muted-foreground truncate font-mono text-[11px]">
          {{ node.type }} · {{ node.nodeId }}
        </div>
      </div>
      <LoadingOutlined
        v-if="runStatus === 'running' && !issueCount"
        class="text-primary shrink-0 text-sm"
      />
      <CheckCircleFilled
        v-else-if="runStatus === 'done' && !issueCount"
        class="shrink-0 text-sm text-emerald-500"
      />
      <CloseCircleFilled
        v-else-if="runStatus === 'failed' && !issueCount"
        class="shrink-0 text-sm text-red-500"
      />
      <span
        v-if="issueCount"
        class="inline-flex min-w-5 items-center justify-center rounded-full bg-red-500 px-1.5 text-[10px] font-semibold text-white"
      >
        {{ issueCount > 99 ? '99+' : issueCount }}
      </span>
    </div>

    <div class="px-3 pb-2.5">
      <div
        v-if="summary"
        class="text-muted-foreground truncate text-xs leading-5"
        :title="summary"
      >
        {{ summary }}
      </div>
      <div
        v-if="node.parentId"
        class="bg-muted text-muted-foreground mt-1 inline-flex max-w-full items-center gap-1 rounded px-1.5 py-0.5 text-[10px]"
      >
        <ApartmentOutlined class="shrink-0" />
        <span class="truncate font-mono">{{ node.parentId }}</span>
      </div>
    </div>

    <button
      type="button"
      class="border-primary bg-card absolute top-[41px] -left-2 h-3.5 w-3.5 cursor-crosshair rounded-full border-2 transition-transform hover:scale-125"
      tabindex="-1"
      @pointerdown.stop
    ></button>

    <button
      type="button"
      class="border-primary bg-primary/25 hover:bg-primary absolute top-[41px] -right-2 h-3.5 w-3.5 cursor-crosshair rounded-full border-2 transition-transform hover:scale-125"
      tabindex="-1"
      @pointerdown.stop="emit('connectStart', $event)"
    ></button>

    <div
      class="pointer-events-none absolute -bottom-3.5 left-1/2 z-10 -translate-x-1/2 opacity-0 transition-opacity group-hover:pointer-events-auto group-hover:opacity-100"
    >
      <Tooltip>
        <template #title>
          {{ t('pages.ai.agent.orchAddDownstream') }}
        </template>
        <button
          type="button"
          class="border-primary/60 bg-card text-primary hover:bg-primary flex size-6 items-center justify-center rounded-full border shadow-xs hover:text-white"
          @click.stop="emit('insertAfter', node)"
          @pointerdown.stop
        >
          <PlusOutlined class="text-xs" />
        </button>
      </Tooltip>
    </div>

    <div
      class="bg-card absolute -top-3 left-1/2 z-20 flex -translate-x-1/2 items-center gap-0.5 rounded-full border px-1 py-0.5 shadow-md transition-opacity"
      :class="
        selected
          ? 'pointer-events-auto opacity-100'
          : 'pointer-events-none opacity-0 group-hover:pointer-events-auto group-hover:opacity-100'
      "
      @click.stop
      @pointerdown.stop
    >
      <Tooltip>
        <template #title>{{ t('pages.ai.agent.orchDuplicateNode') }}</template>
        <button
          type="button"
          class="text-muted-foreground hover:bg-muted hover:text-primary flex size-5 cursor-pointer items-center justify-center rounded-full"
          @click.stop="emit('duplicate', node)"
        >
          <CopyOutlined class="text-[10px]" />
        </button>
      </Tooltip>
      <Tooltip v-if="node.type !== 'Begin'">
        <template #title>{{ t('pages.ai.agent.nodeDelete') }}</template>
        <button
          type="button"
          class="text-muted-foreground flex size-5 cursor-pointer items-center justify-center rounded-full hover:bg-red-500/10 hover:text-red-500"
          @click.stop="emit('remove', node)"
        >
          <DeleteOutlined class="text-[10px]" />
        </button>
      </Tooltip>
    </div>
  </div>
</template>
