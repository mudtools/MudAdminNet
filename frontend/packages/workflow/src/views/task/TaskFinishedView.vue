<script setup lang="ts">
import WorkflowTaskView from './WorkflowTaskView.vue';

defineOptions({ name: 'TaskFinishedView' });
</script>

<template>
  <WorkflowTaskView panel="finished">
    <template #form="slotProps">
      <slot name="form" v-bind="slotProps" />
    </template>
  </WorkflowTaskView>
</template>
