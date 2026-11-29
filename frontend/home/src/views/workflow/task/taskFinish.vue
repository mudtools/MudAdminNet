<script setup lang="ts">
import { TaskFinishedView } from '@mud/workflow/views';

import WorkflowTaskPage from './workflow-task-page.vue';

defineOptions({ name: 'BizTaskFinished' });
</script>

<template>
  <WorkflowTaskPage
    :view="TaskFinishedView"
    description="查看您已处理完成的审批记录与处理意见"
    icon="icon-[lucide--circle-check-big]"
    panel="finished"
    title="已办任务"
  />
</template>
