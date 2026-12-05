<script setup lang="ts">
import { computed } from 'vue';

import { CloseOutlined, HolderOutlined } from '@antdv-next/icons';
import { Tooltip } from 'antdv-next';

defineOptions({ name: 'NodeCardShell' });

const props = withDefaults(
  defineProps<{
    badge?: string;
    /** 用于拖拽排序的节点标识 */
    dataId?: string;
    disabled?: boolean;
    /** 错误摘要（红边 + 红点 + Tooltip） */
    error?: string;
    removable?: boolean;
    selected?: boolean;
    /** 是否显示拖拽手柄 */
    showHandle?: boolean;
    title: string;
    /** 节点类型色 */
    tone?: NodeCardTone;
  }>(),
  {
    tone: 'approval',
    badge: '',
    error: '',
    selected: false,
    disabled: false,
    removable: false,
    dataId: undefined,
    showHandle: false,
  },
);

const emit = defineEmits<{
  dblclick: [];
  remove: [];
  select: [];
}>();

type NodeCardTone =
  | 'applicant'
  | 'approval'
  | 'automation'
  | 'cc'
  | 'condition'
  | 'recipient'
  | 'subProcess';

const TONE_COLOR: Record<NodeCardTone, string> = {
  applicant: '#3B5B9A',
  approval: '#F59E0B',
  cc: '#3B82F6',
  condition: '#6B7280',
  automation: '#8B5CF6',
  recipient: '#0EA5E9',
  subProcess: '#0D9488',
};

const toneColor = computed(() => TONE_COLOR[props.tone]);

const ariaLabel = computed(() =>
  props.badge ? `${props.title}，${props.badge}` : props.title,
);
</script>

<template>
  <div
    class="bg-card group relative rounded-lg border transition-all duration-150"
    :class="[
      selected
        ? 'border-primary ring-primary/20 ring-2'
        : 'border-border hover:shadow-sm',
      error && !selected ? '!border-red-500' : '',
      disabled ? 'cursor-default' : 'cursor-pointer',
    ]"
    :data-step-id="dataId"
    role="button"
    tabindex="0"
    :aria-label="ariaLabel"
    :aria-selected="selected"
    @click="emit('select')"
    @keydown.enter="emit('select')"
    @dblclick="emit('dblclick')"
  >
    <div
      class="flex h-7 items-center gap-1.5 rounded-t-lg px-2.5 text-xs font-medium text-white"
      :style="{ backgroundColor: toneColor }"
    >
      <span
        v-if="showHandle && !disabled"
        class="drag-handle cursor-grab opacity-0 transition group-hover:opacity-70"
        aria-hidden="true"
      >
        <HolderOutlined />
      </span>
      <span class="truncate">{{ title }}</span>
      <slot name="title-extra" />
      <span
        v-if="badge"
        class="shrink-0 rounded bg-white/20 px-1.5 py-0.5 text-[11px] leading-none"
      >
        {{ badge }}
      </span>
      <div class="flex-1" />
      <slot name="actions" />
      <Tooltip v-if="error" :title="error">
        <span
          class="size-2 shrink-0 rounded-full bg-red-500 ring-1 ring-white/60"
          aria-hidden="true"
        />
      </Tooltip>
      <Tooltip
        v-if="removable && !disabled"
        :title="$t('pages.workflow.mimic.nodeCard.remove')"
      >
        <button
          type="button"
          class="flex size-5 shrink-0 items-center justify-center rounded text-white/80 opacity-0 transition group-hover:opacity-100 hover:bg-white/15 hover:text-white focus-visible:opacity-100"
          :aria-label="$t('pages.workflow.mimic.nodeCard.remove')"
          @click.stop="emit('remove')"
        >
          <CloseOutlined class="text-[11px]" />
        </button>
      </Tooltip>
    </div>
    <div class="min-h-[44px] px-3 py-2">
      <slot />
    </div>
  </div>
</template>
