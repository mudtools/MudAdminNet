<script setup lang="ts">
import type { NodeRuntime } from '../composables/use-preview-model';
import type { ApprovalStep } from '../model/types';

import { computed } from 'vue';

import {
  CheckCircleFilled,
  ClockCircleOutlined,
  UserOutlined,
} from '@antdv-next/icons';
import { Tag } from 'antdv-next';

import { approvalStepSummary } from '../model/summary';

defineOptions({ name: 'PreviewApprovalCard' });

const props = withDefaults(
  defineProps<{
    expanded?: boolean;
    runtime?: NodeRuntime;
    step: ApprovalStep;
  }>(),
  { expanded: true, runtime: undefined },
);

const summary = computed(() => approvalStepSummary(props.step));

const status = computed(() => props.runtime?.status ?? -1);

const statusMeta = computed(() => {
  if (status.value === 2) return { color: 'green', label: '已完成' };
  if (status.value === 1) return { color: 'orange', label: '审批中' };
  if (status.value === 0) return { color: 'default', label: '未开始' };
  return null;
});

const history = computed(() => props.runtime?.history ?? []);
const promptItems = computed(() => props.runtime?.promptContent?.info ?? []);
</script>

<template>
  <div class="bg-card border-border rounded-lg border px-3 py-2">
    <div class="flex items-center gap-2">
      <span
        class="bg-primary/10 text-primary flex size-7 items-center justify-center rounded-full"
      >
        <UserOutlined class="text-xs" />
      </span>
      <div class="min-w-0 flex-1">
        <div class="flex items-center gap-2">
          <span class="truncate text-sm font-medium">{{ step.name }}</span>
          <Tag v-if="statusMeta" :color="statusMeta.color" class="!m-0">
            {{ statusMeta.label }}
          </Tag>
        </div>
        <div class="text-muted-foreground truncate text-xs">{{ summary }}</div>
      </div>
      <CheckCircleFilled v-if="status === 2" class="text-sm text-emerald-500" />
      <ClockCircleOutlined
        v-else-if="status === 1"
        class="text-sm text-amber-500"
      />
    </div>

    <div v-if="expanded && promptItems.length > 0" class="mt-2 border-t pt-2">
      <div
        v-for="(item, index) in promptItems"
        :key="index"
        class="text-muted-foreground text-xs"
      >
        {{ item.prefix }}{{ item.content }}
      </div>
    </div>

    <div
      v-if="expanded && history.length > 0"
      class="mt-2 flex flex-col gap-2 border-t pt-2"
    >
      <div
        v-for="item in history"
        :key="item.id"
        class="bg-muted/30 rounded-md px-2 py-1.5"
      >
        <div class="flex items-center justify-between gap-2">
          <span class="text-xs font-medium">
            {{ item.approverName || item.approveName || item.approver }}
          </span>
          <span class="text-muted-foreground text-xs">{{
            item.createTime
          }}</span>
        </div>
        <div
          v-if="item.message || item.approveName"
          class="text-muted-foreground mt-1 text-xs"
        >
          {{ item.message || item.approveName }}
        </div>
      </div>
    </div>
  </div>
</template>
