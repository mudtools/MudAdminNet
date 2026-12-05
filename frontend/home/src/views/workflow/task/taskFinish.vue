<script setup lang="ts">
import { TaskFinishedView } from '@mud/workflow/views';

import WorkflowTaskPage from './workflow-task-page.vue';

defineOptions({ name: 'BizTaskFinished' });
</script>

<template>
  <WorkflowTaskPage
    :view="TaskFinishedView"
    :description="$t('pages.home.extra.workflow.task.finishedDescription')"
    icon="icon-[lucide--circle-check-big]"
    panel="finished"
    :title="$t('pages.home.extra.workflow.task.finishedTitle')"
  />
</template>
