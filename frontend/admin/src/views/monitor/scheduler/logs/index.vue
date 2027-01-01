<script setup lang="ts">
import type { JobLogFilter } from '../shared';

import { computed } from 'vue';
import { useRoute, useRouter } from 'vue-router';

import { Page } from '@/components';

import JobLogPanel from '../components/job-log-panel.vue';

const route = useRoute();
const router = useRouter();

/** 路由 query 是执行历史任务预筛的唯一来源，刷新与分享可复现 */
const jobFilter = computed<JobLogFilter | undefined>(() => {
  const jobName =
    typeof route.query.jobName === 'string' ? route.query.jobName : '';
  const jobGroup =
    typeof route.query.jobGroup === 'string' ? route.query.jobGroup : '';
  if (!jobName && !jobGroup) {
    return undefined;
  }
  return {
    jobGroup: jobGroup || undefined,
    jobName: jobName || undefined,
  };
});

function updateFilter(filter?: JobLogFilter) {
  const query: Record<string, string> = {};
  if (filter?.jobName) {
    query.jobName = filter.jobName;
  }
  if (filter?.jobGroup) {
    query.jobGroup = filter.jobGroup;
  }
  void router.replace({ path: route.path, query });
}
</script>

<template>
  <Page :auto-content-height="true">
    <JobLogPanel
      :job-filter="jobFilter"
      @change-filter="updateFilter"
      @clear-filter="updateFilter()"
    />
  </Page>
</template>
