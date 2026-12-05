<script setup lang="ts">
import { TaskWaitingView } from '@mud/workflow/views';

import WorkflowTaskPage from './workflow-task-page.vue';

defineOptions({ name: 'BizTaskWaiting' });
</script>

<template>
  <WorkflowTaskPage
    :view="TaskWaitingView"
    :description="$t('pages.home.extra.workflow.task.waitingDescription')"
    icon="icon-[lucide--list-todo]"
    panel="waiting"
    :title="$t('pages.home.extra.workflow.task.waitingTitle')"
  />
</template>
