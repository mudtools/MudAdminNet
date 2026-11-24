<!-- 抄送我的：只读查看抄送任务 -->
<script setup lang="ts">
import { pageByTaskCopy } from '@/api/workflow/task';

import TaskWorkbench from './task-workbench.vue';
</script>

<template>
  <TaskWorkbench
    :fetcher="pageByTaskCopy"
    :mark-read-on-open="true"
    panel-type="readonly"
    reload-mode="none"
  />
</template>
