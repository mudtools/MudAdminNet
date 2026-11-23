<!-- 待办任务：当前用户待办 + 审批区（审批成功刷新当前页签） -->
<script setup lang="ts">
import { pageByTaskWait } from '@/api/workflow/task';

import TaskWorkbench from './task-workbench.vue';
</script>

<template>
  <TaskWorkbench :fetcher="pageByTaskWait" panel-type="approve" />
</template>
