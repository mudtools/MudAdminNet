<script setup lang="ts">
import type { JobOverview } from '@/api/monitor/job/model';

import type { JobLogFilter } from '../shared';

import { ref } from 'vue';
import { useRouter } from 'vue-router';

import { Page } from '@/components';

import OverviewPanel from '../components/overview-panel.vue';
import WorkerStatusAlert from '../components/worker-status-alert.vue';

const router = useRouter();

/** 执行端运行态（来自概览查询；online 时页顶不渲染告警） */
const workerStatus = ref<JobOverview['workerStatus']>();

function handleWorkerStatus(status: JobOverview['workerStatus']) {
  workerStatus.value = status;
}

/** 点击失败 Top5 下钻执行历史页：任务名 + 分组走路由 query，刷新与分享可复现 */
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

/** 告警条「查看实例」：跳到独立的调度实例页 */
function showInstances() {
  void router.push('/scheduler/instances');
}
</script>

<template>
  <Page :auto-content-height="true">
    <div class="flex h-full min-h-0 flex-col gap-3 overflow-hidden">
      <WorkerStatusAlert
        v-if="workerStatus && workerStatus !== 'online'"
        :status="workerStatus"
        @view-instances="showInstances"
      />
      <div class="bg-card min-h-0 flex-1 overflow-hidden rounded-lg p-4">
        <OverviewPanel
          @filter-job="showJobLogs"
          @worker-status="handleWorkerStatus"
        />
      </div>
    </div>
  </Page>
</template>
