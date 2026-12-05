<script setup lang="ts">
import { TaskCopyView } from '@mud/workflow/views';

import WorkflowTaskPage from './workflow-task-page.vue';

defineOptions({ name: 'BizTaskCopy' });
</script>

<template>
  <WorkflowTaskPage
    :view="TaskCopyView"
    :description="$t('pages.home.extra.workflow.task.copyDescription')"
    icon="icon-[lucide--copy]"
    panel="copies"
    :title="$t('pages.home.extra.workflow.task.copyTitle')"
  />
</template>
