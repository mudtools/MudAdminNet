<script setup lang="ts">
import type { JobLogFilter } from '../shared';

import { useRouter } from 'vue-router';

import { Page } from '@/components';

import JobTable from '../components/job-table.vue';

const router = useRouter();

/** 下钻执行历史页：任务名 + 分组走路由 query，刷新与分享可复现 */
function showJobLogs(filter: JobLogFilter) {
  const query: Record<string, string> = {};
  if (filter.jobName) {
    query.jobName = filter.jobName;
  }
  if (filter.jobGroup) {
    query.jobGroup = filter.jobGroup;
  }
  void router.push({ path: '/scheduler/logs', query });
}
</script>

<template>
  <Page :auto-content-height="true">
    <JobTable @filter-job="showJobLogs" />
  </Page>
</template>
