<script setup lang="ts">
import { TaskWaitingView } from '@mud/workflow/views';

import WorkflowTaskPage from './workflow-task-page.vue';

defineOptions({ name: 'BizTaskWaiting' });
</script>

<template>
  <WorkflowTaskPage :view="TaskWaitingView" title="待办任务" />
</template>
