<script setup lang="ts">
import { TaskCopyView } from '@mud/workflow/views';

import WorkflowTaskPage from './workflow-task-page.vue';

defineOptions({ name: 'BizTaskCopy' });
</script>

<template>
  <WorkflowTaskPage :view="TaskCopyView" title="我的抄送" />
</template>
