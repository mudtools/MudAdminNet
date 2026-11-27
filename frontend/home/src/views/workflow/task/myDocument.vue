<script setup lang="ts">
import { MyApplicationsView } from '@mud/workflow/views';

import WorkflowTaskPage from './workflow-task-page.vue';

defineOptions({ name: 'BizMyApplications' });
</script>

<template>
  <WorkflowTaskPage :view="MyApplicationsView" title="我的申请" />
</template>
