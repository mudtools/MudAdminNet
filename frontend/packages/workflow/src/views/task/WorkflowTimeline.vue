<script setup lang="ts">
import type { WorkflowTimelineItemProjection } from '../../core/index.js';

import { Empty, Timeline, TimelineItem } from 'antdv-next';

import WorkflowTimelineItem from './WorkflowTimelineItem.vue';

defineProps<{
  items: WorkflowTimelineItemProjection[];
}>();
</script>

<template>
  <Empty
    v-if="items.length === 0"
    :description="items.length === 0 ? '暂无审批轨迹' : ''"
    :image="Empty.PRESENTED_IMAGE_SIMPLE"
  />
  <Timeline v-else class="mt-4">
    <TimelineItem v-for="item in items" :key="item.id" color="green">
      <WorkflowTimelineItem :item="item" />
    </TimelineItem>
  </Timeline>
</template>
