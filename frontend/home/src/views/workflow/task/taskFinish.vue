<script setup lang="ts">
import { TaskFinishedView } from '@mud/workflow/views';

import WorkflowTaskPage from './workflow-task-page.vue';

defineOptions({ name: 'BizTaskFinished' });
</script>

<template>
  <WorkflowTaskPage :view="TaskFinishedView" title="已办任务" />
</template>
