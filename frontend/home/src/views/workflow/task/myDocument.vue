<script setup lang="ts">
import { MyApplicationsView } from '@mud/workflow/views';

import WorkflowTaskPage from './workflow-task-page.vue';

defineOptions({ name: 'BizMyApplications' });
</script>

<template>
  <WorkflowTaskPage
    :view="MyApplicationsView"
    :description="$t('pages.home.extra.workflow.task.myDescription')"
    icon="icon-[lucide--file-text]"
    panel="instances"
    :title="$t('pages.home.extra.workflow.task.myTitle')"
  />
</template>
