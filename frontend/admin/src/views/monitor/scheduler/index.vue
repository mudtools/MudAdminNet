<script setup lang="ts">
import type { JobOverview } from '@/api/monitor/job/model';

import { ref } from 'vue';

import { Page } from '@/components';
import { TabPane, Tabs } from 'antdv-next';

import InstanceTable from './components/instance-table.vue';
import JobLogPanel from './components/job-log-panel.vue';
import JobTable from './components/job-table.vue';
import OverviewPanel from './components/overview-panel.vue';
import WorkerStatusAlert from './components/worker-status-alert.vue';

const activeTab = ref('overview');
const logJobName = ref<string>('');

/** 执行端运行态（来自概览查询；online 时页顶不渲染告警） */
const workerStatus = ref<JobOverview['workerStatus']>();

function handleWorkerStatus(status: JobOverview['workerStatus']) {
  workerStatus.value = status;
}

/** 从「概览-失败 Top5」或「任务」跳到执行历史并带任务名筛选 */
function showJobLogs(jobName: string) {
  logJobName.value = jobName;
  activeTab.value = 'logs';
}

/** 「查看实例」：切到实例 Tab 复核心跳明细（告警条与实例页共享同一 activeTab） */
function showInstances() {
  activeTab.value = 'instances';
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
      <div
        class="bg-card flex min-h-0 flex-1 flex-col overflow-hidden rounded-lg p-4"
      >
        <Tabs
          v-model:active-key="activeTab"
          class="h-full min-h-0"
          :classes="{
            body: 'h-full min-h-0',
            content: 'h-full min-h-0',
          }"
          destroy-on-hidden
        >
          <TabPane
            key="overview"
            :tab="$t('pages.monitor.scheduler.tab.overview')"
          >
            <OverviewPanel
              @filter-job="showJobLogs"
              @worker-status="handleWorkerStatus"
            />
          </TabPane>
          <TabPane key="jobs" :tab="$t('pages.monitor.scheduler.tab.jobs')">
            <JobTable @filter-job="showJobLogs" />
          </TabPane>
          <TabPane key="logs" :tab="$t('pages.monitor.scheduler.tab.logs')">
            <JobLogPanel :job-name="logJobName" />
          </TabPane>
          <TabPane
            key="instances"
            :tab="$t('pages.monitor.scheduler.tab.instances')"
          >
            <InstanceTable />
          </TabPane>
        </Tabs>
      </div>
    </div>
  </Page>
</template>
