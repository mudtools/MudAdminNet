<script setup lang="ts">
import type { WorkflowApiResolver } from './api.js';

import { provide } from 'vue';

import { workflowContextKey } from './context.js';

const props = defineProps<{
  api: WorkflowApiResolver;
  hasAccess?: (codes: string[]) => boolean;
  namespace?: string;
}>();

provide(workflowContextKey, {
  api: props.api,
  hasAccess: (codes) => props.hasAccess?.(codes) ?? false,
  namespace: props.namespace || 'workflow',
});
</script>

<template>
  <slot />
</template>
