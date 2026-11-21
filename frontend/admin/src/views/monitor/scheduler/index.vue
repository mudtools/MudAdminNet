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
    <div class="flex h-full flex-col">
      <Tabs
        v-model:active-key="activeTab"
        :classes="{ body: 'h-[calc(100%-52px)] overflow-y-auto pt-2' }"
        destroy-on-hidden
      >
        <TabPane key="overview" tab="概览">
          <OverviewPanel @filter-job="showJobLogs" />
        </TabPane>
        <TabPane key="jobs" tab="任务">
          <JobTable @filter-job="showJobLogs" />
        </TabPane>
        <TabPane key="logs" tab="执行历史">
          <JobLogPanel :job-name="logJobName" />
        </TabPane>
        <TabPane key="instances" tab="实例">
          <InstanceTable />
        </TabPane>
      </Tabs>
    </div>
  </Page>
</template>
