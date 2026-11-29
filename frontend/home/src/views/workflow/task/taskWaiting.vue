<script setup lang="ts">
import { TaskWaitingView } from '@mud/workflow/views';

import WorkflowTaskPage from './workflow-task-page.vue';

defineOptions({ name: 'BizTaskWaiting' });
</script>

<template>
  <WorkflowTaskPage
    :view="TaskWaitingView"
    description="处理分配给您的审批任务，按提交时间优先办理"
    icon="icon-[lucide--list-todo]"
    panel="waiting"
    title="待办任务"
  />
</template>
