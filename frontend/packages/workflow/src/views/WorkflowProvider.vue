<script setup lang="ts">
import type { WorkflowApiResolver, WorkflowTaskListKind } from './api.js';

import { provide } from 'vue';

import { workflowContextKey } from './context.js';

const props = defineProps<{
  api: WorkflowApiResolver;
  hasAccess?: (codes: string[]) => boolean;
  namespace?: string;
  /** 任务列表跳转；管理端不传（共享包不得出现业务端路由）。 */
  openTaskList?: (kind: WorkflowTaskListKind) => void;
}>();

provide(workflowContextKey, {
  api: props.api,
  hasAccess: (codes) => props.hasAccess?.(codes) ?? false,
  namespace: props.namespace || 'workflow',
  openTaskList: props.openTaskList
    ? (kind: WorkflowTaskListKind) => props.openTaskList?.(kind)
    : undefined,
});
</script>

<template>
  <slot />
</template>
