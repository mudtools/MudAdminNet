<script setup lang="ts">
import { MyApplicationsView } from '@mud/workflow/views';

import WorkflowTaskPage from './workflow-task-page.vue';

defineOptions({ name: 'BizMyApplications' });
</script>

<template>
  <WorkflowTaskPage
    :view="MyApplicationsView"
    description="跟踪您发起的流程审批进度与当前节点"
    icon="icon-[lucide--file-text]"
    panel="instances"
    title="我的申请"
  />
</template>
