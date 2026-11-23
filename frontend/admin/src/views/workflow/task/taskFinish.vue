<!-- 已办任务：当前用户已办 + 审批区；撤回成功后重查本列表（不整页刷新） -->
<script setup lang="ts">
import { pageByTaskFinish } from '@/api/workflow/task';

import TaskWorkbench from './task-workbench.vue';
</script>

<template>
  <TaskWorkbench
    :fetcher="pageByTaskFinish"
    panel-type="finish"
    reload-mode="reload"
  />
</template>
