<!-- 流程监控：待办/已办切换（监控视角，已办只读） -->
<script setup lang="ts">
import type { ApprovalType } from '../components/type';

import { computed, ref } from 'vue';

import { pageByAllTaskFinish, pageByAllTaskWait } from '@/api/workflow/task';
import { useI18n } from '@mud/ui/locales';
import { Segmented } from 'antdv-next';

import TaskWorkbench from './task-workbench.vue';

const { t } = useI18n() as unknown as {
  t: (key: string, args?: Record<string, unknown>) => string;
};

const typeOptions = computed(() => [
  { label: t('pages.workflow.task.todo'), value: 'todo' },
  { label: t('pages.workflow.task.done'), value: 'done' },
]);
const currentType = ref('todo');
const currentApi = computed(() =>
  currentType.value === 'todo' ? pageByAllTaskWait : pageByAllTaskFinish,
);
const approvalType = computed<ApprovalType>(() =>
  currentType.value === 'done' ? 'readonly' : 'admin',
);
</script>

<template>
  <TaskWorkbench :fetcher="currentApi" :panel-type="approvalType">
    <template #header>
      <Segmented
        v-model:value="currentType"
        :options="typeOptions"
        block
        :style="{ marginBottom: '8px' }"
      />
    </template>
  </TaskWorkbench>
</template>
