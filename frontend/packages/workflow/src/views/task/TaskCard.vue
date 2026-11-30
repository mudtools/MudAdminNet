<script setup lang="ts">
import type { WorkflowListItem } from '../../core/index.js';

import { computed } from 'vue';

import { formatDateTime } from '@mud/foundation';
import { Checkbox, Tag, Tooltip } from 'antdv-next';

import { projectWorkflowTaskCard } from '../../core/index.js';

const props = defineProps<{
  active?: boolean;
  item: WorkflowListItem;
  selectable?: boolean;
  selected?: boolean;
}>();

const emit = defineEmits<{
  select: [id: string];
  toggle: [];
}>();

const card = computed(() => projectWorkflowTaskCard(props.item));

function open(): void {
  emit('select', props.item.id);
}
</script>

<template>
  <div
    class="group relative cursor-pointer rounded-lg border bg-[var(--ant-color-bg-container)] p-4 transition-all"
    :class="[
      active
        ? 'border-[var(--ant-color-primary)] shadow-[0_0_0_1px_var(--ant-color-primary)]'
        : 'border-[var(--ant-color-border-secondary)] hover:border-[var(--ant-color-primary-border-hover)] hover:shadow-md',
    ]"
    role="button"
    tabindex="0"
    @click="open"
    @keydown.enter.prevent="open"
    @keydown.space.prevent="open"
  >
    <span
      v-if="card.unread"
      class="absolute top-3 right-3 size-2 rounded-full bg-[var(--ant-color-error)]"
      title="未读抄送"
    />
    <div class="mb-3 flex items-start justify-between gap-3 pr-3">
      <div class="min-w-0">
        <div class="flex min-w-0 items-center gap-2">
          <Checkbox
            v-if="selectable"
            :checked="selected"
            class="shrink-0"
            @change="emit('toggle')"
            @click.stop
          />
          <Tooltip :title="card.title">
            <span
              class="truncate text-sm font-semibold text-[var(--ant-color-text)]"
            >
              {{ card.title }}
            </span>
          </Tooltip>
        </div>
        <div
          class="mt-1 truncate text-xs text-[var(--ant-color-text-tertiary)]"
        >
          {{ card.flowName }}
        </div>
      </div>
      <Tag :bordered="false" color="processing">{{ card.status }}</Tag>
    </div>

    <dl class="grid grid-cols-[64px_minmax(0,1fr)] gap-x-2 gap-y-1.5 text-xs">
      <dt class="text-[var(--ant-color-text-tertiary)]">当前节点</dt>
      <dd class="truncate text-[var(--ant-color-text-secondary)]">
        {{ card.nodeName || '—' }}
      </dd>
      <dt class="text-[var(--ant-color-text-tertiary)]">申请人</dt>
      <dd class="truncate text-[var(--ant-color-text-secondary)]">
        {{ card.applicant || '—' }}
      </dd>
      <dt class="text-[var(--ant-color-text-tertiary)]">提交时间</dt>
      <dd class="truncate text-[var(--ant-color-text-secondary)]">
        {{ formatDateTime(card.createTime ?? undefined) || '—' }}
      </dd>
    </dl>

    <div
      v-if="card.updateTime"
      class="mt-3 truncate text-[11px] text-[var(--ant-color-text-quaternary)]"
    >
      更新于 {{ formatDateTime(card.updateTime ?? undefined) }}
    </div>
  </div>
</template>
