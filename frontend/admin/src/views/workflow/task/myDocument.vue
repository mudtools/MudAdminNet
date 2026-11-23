<!-- 我发起的：仅本人实例；无申请人与分类筛选（与服务端入参一致） -->
<script setup lang="ts">
import { pageByCurrent } from '@/api/workflow/instance';

import TaskWorkbench from './task-workbench.vue';
</script>

<template>
  <TaskWorkbench
    :fetcher="pageByCurrent"
    :show-applicant="false"
    :show-category="false"
    panel-type="myself"
  />
</template>
