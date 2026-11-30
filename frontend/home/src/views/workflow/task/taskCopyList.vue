<script setup lang="ts">
import { TaskCopyView } from '@mud/workflow/views';

import WorkflowTaskPage from './workflow-task-page.vue';

defineOptions({ name: 'BizTaskCopy' });
</script>

<template>
  <WorkflowTaskPage
    :view="TaskCopyView"
    description="查看抄送给您的审批，随时了解流程进展"
    icon="icon-[lucide--copy]"
    panel="copies"
    title="我的抄送"
  />
</template>
