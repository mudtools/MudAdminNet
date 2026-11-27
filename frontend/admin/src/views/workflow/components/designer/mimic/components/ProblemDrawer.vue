<script setup lang="ts">
import type { FlowIssue } from '@mud/workflow/core';

import { computed } from 'vue';

import {
  ExclamationCircleFilled,
  InfoCircleOutlined,
  WarningFilled,
} from '@antdv-next/icons';
import { groupIssues, issueLocationLabel } from '@mud/workflow/core';
import { Button, Drawer } from 'antdv-next';

defineOptions({ name: 'ProblemDrawer' });

const props = withDefaults(
  defineProps<{ issues?: FlowIssue[]; open?: boolean }>(),
  { open: false, issues: () => [] },
);

const emit = defineEmits<{
  close: [];
  locate: [issue: FlowIssue];
  revalidate: [];
}>();

const groups = computed(() => groupIssues(props.issues));
const total = computed(() => props.issues.length);

const sections = computed(() => [
  { key: 'flow', label: '流程', items: groups.value.flow },
  { key: 'nodes', label: '节点', items: groups.value.nodes },
  { key: 'conditions', label: '条件', items: groups.value.conditions },
]);

function iconOf(issue: FlowIssue) {
  if (issue.level === 'error') return ExclamationCircleFilled;
  if (issue.level === 'warning') return WarningFilled;
  return InfoCircleOutlined;
}

function colorOf(issue: FlowIssue): string {
  if (issue.level === 'error') return 'text-red-500';
  if (issue.level === 'warning') return 'text-amber-500';
  return 'text-blue-500';
}
</script>

<template>
  <Drawer
    :open="open"
    placement="right"
    title="流程问题"
    :width="360"
    @close="emit('close')"
  >
    <div class="flex h-full flex-col gap-3">
      <div class="flex items-center justify-between gap-2">
        <span class="text-muted-foreground text-xs">
          共 {{ total }} 个问题（{{ groups.errorCount }} 个错误）
        </span>
        <Button size="small" @click="emit('revalidate')">重新校验</Button>
      </div>

      <div
        v-if="total === 0"
        class="text-muted-foreground py-8 text-center text-sm"
      >
        暂无问题，流程配置完整。
      </div>

      <div v-else class="flex min-h-0 flex-1 flex-col gap-4 overflow-y-auto">
        <section
          v-for="section in sections"
          v-show="section.items.length > 0"
          :key="section.key"
          class="flex flex-col gap-1"
        >
          <div class="text-muted-foreground text-xs font-medium">
            {{ section.label }}（{{ section.items.length }}）
          </div>
          <button
            v-for="(issue, index) in section.items"
            :key="`${section.key}-${index}`"
            type="button"
            class="hover:bg-muted/60 flex items-start gap-2 rounded px-2 py-1.5 text-left"
            @click="emit('locate', issue)"
          >
            <component
              :is="iconOf(issue)"
              class="mt-0.5 shrink-0 text-xs"
              :class="colorOf(issue)"
            />
            <span class="min-w-0 flex-1">
              <span
                class="block text-xs"
                :class="issue.level === 'error' ? 'text-red-600' : ''"
              >
                {{ issue.message }}
              </span>
              <span class="text-muted-foreground block text-[11px]">
                {{ issueLocationLabel(issue) }}
                <template v-if="issue.field"> · {{ issue.field }}</template>
              </span>
            </span>
          </button>
        </section>
      </div>
    </div>
  </Drawer>
</template>
