<script setup lang="ts">
import { computed } from 'vue';
import { useRoute, useRouter } from 'vue-router';

import { Page } from '@/components';

import AgentRunRecords from './agent-run-records.vue';

const route = useRoute();
const router = useRouter();

/** 任务预筛走路由 query，刷新与分享可复现；推送直达的 ?id= 由运行记录页自行消费 */
const runsJobId = computed(() => {
  const value = route.query.jobId;
  return value ? String(value) : undefined;
});
const runsJobName = computed(() => {
  const value = route.query.jobName;
  return value ? String(value) : undefined;
});

function clearRunsFilter() {
  const query = { ...route.query };
  delete query.jobId;
  delete query.jobName;
  void router.replace({ path: route.path, query });
}

/** 手动改填任务 ID 时同步路由 query，未知任务名回退为任务 ID 展示 */
function changeRunsFilter(jobId: string) {
  void router.replace({
    path: route.path,
    query: { ...route.query, jobId, jobName: undefined },
  });
}
</script>

<template>
  <Page :auto-content-height="true">
    <AgentRunRecords
      :job-id="runsJobId"
      :job-name="runsJobName"
      @change-filter="changeRunsFilter"
      @clear-filter="clearRunsFilter"
    />
  </Page>
</template>
