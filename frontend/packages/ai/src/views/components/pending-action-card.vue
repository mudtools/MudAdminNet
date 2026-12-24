<script setup lang="ts">
import type { AiPendingAction } from '@mud/contracts/ai';

import OrchestrationPendingCard from './orchestration-pending-card.vue';
import ToolActionCard from './tool-action-card.vue';

/**
 * 待办卡片分流：编排挂起（runId 非空）走恢复端点专用卡片，
 * config 链路工具提案保持既有确认卡片（FR-B.2）。
 */
const props = defineProps<{
  action: AiPendingAction;
  loading?: boolean;
}>();

const emit = defineEmits<{
  cancel: [];
  confirm: [payload?: Record<string, unknown>];
}>();
</script>

<template>
  <OrchestrationPendingCard
    v-if="props.action.runId != null"
    :action="props.action"
    :loading="props.loading"
    @confirm="(payload) => emit('confirm', payload)"
    @reject="emit('cancel')"
  />
  <ToolActionCard
    v-else
    :action="props.action"
    :loading="props.loading"
    @cancel="emit('cancel')"
    @confirm="emit('confirm')"
  />
</template>
