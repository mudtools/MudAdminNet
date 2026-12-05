<script setup lang="ts">
import { ref } from 'vue';

import { Page } from '@/components';
import { TabPane, Tabs } from 'antdv-next';

import InstanceTable from './components/instance-table.vue';
import JobLogPanel from './components/job-log-panel.vue';
import JobTable from './components/job-table.vue';
import OverviewPanel from './components/overview-panel.vue';

const activeTab = ref('overview');
const logJobName = ref<string>('');

/** 从「概览-失败 Top5」或「任务」跳到执行历史并带任务名筛选 */
function showJobLogs(jobName: string) {
  logJobName.value = jobName;
  activeTab.value = 'logs';
}
</script>

<template>
  <Page :auto-content-height="true">
    <div
      class="bg-card flex h-full min-h-0 flex-col overflow-hidden rounded-lg p-4"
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
          <OverviewPanel @filter-job="showJobLogs" />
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
  </Page>
</template>
