<script setup lang="ts">
import { ref } from 'vue';
import { useRoute } from 'vue-router';

import { Page } from '@/components';
import { TabPane, Tabs } from 'antdv-next';

import AgentRunRecords from './agent-run-records.vue';
import AutoTaskTab from './auto-task-tab.vue';

const route = useRoute();
const activeTab = ref(
  route.query.id || route.query.tab === 'runs' ? 'runs' : 'tasks',
);
const runsJobId = ref<string | undefined>();
const runsJobName = ref<string | undefined>();

/** 从任务列表「查看运行记录」下钻：切到运行记录 Tab 并带任务预筛 */
function showRuns(payload: { jobId: string; jobName: string }) {
  runsJobId.value = payload.jobId;
  runsJobName.value = payload.jobName;
  activeTab.value = 'runs';
}

function clearRunsFilter() {
  runsJobId.value = undefined;
  runsJobName.value = undefined;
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
        <TabPane key="tasks" :tab="$t('pages.ai.agentRun.autoTask.tab.tasks')">
          <AutoTaskTab @view-runs="showRuns" />
        </TabPane>
        <TabPane key="runs" :tab="$t('pages.ai.agentRun.autoTask.tab.runs')">
          <AgentRunRecords
            :job-id="runsJobId"
            :job-name="runsJobName"
            @clear-filter="clearRunsFilter"
          />
        </TabPane>
      </Tabs>
    </div>
  </Page>
</template>
