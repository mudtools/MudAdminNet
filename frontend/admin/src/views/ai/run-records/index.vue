<script setup lang="ts">
import { computed, ref, watch } from 'vue';
import { useRoute, useRouter } from 'vue-router';

import { Page } from '@/components';
import { useAccess } from '@/components/access';
import { TabPane, Tabs } from 'antdv-next';

import AgentRunRecords from '../agent-run/agent-run-records.vue';
import EvalRunOpsTab from './eval-run-ops-tab.vue';
import KnowledgeIndexTab from './knowledge-index-tab.vue';
import SessionOpsTab from './session-ops-tab.vue';
import WorkflowRunOpsTab from './workflow-run-ops-tab.vue';

defineOptions({ name: 'AiRunRecordsCenter' });

const TAB_KEYS = [
  'autoTask',
  'session',
  'workflow',
  'eval',
  'knowledge',
] as const;
type RunRecordTab = (typeof TAB_KEYS)[number];

const route = useRoute();
const router = useRouter();
const { hasAccessByCodes } = useAccess();

const canAutoTask = hasAccessByCodes(['ai:agent-run:list']);
const canSession = hasAccessByCodes(['ai:chat-session:list']);
const canWorkflow = hasAccessByCodes(['ai:workflow-run:list']);
const canEval = hasAccessByCodes(['ai:eval:list']);
const canKnowledge = hasAccessByCodes(['ai:knowledge:document:list']);

const allowedTabs = computed<RunRecordTab[]>(() => {
  const tabs: RunRecordTab[] = [];
  if (canAutoTask) tabs.push('autoTask');
  if (canSession) tabs.push('session');
  if (canWorkflow) tabs.push('workflow');
  if (canEval) tabs.push('eval');
  if (canKnowledge) tabs.push('knowledge');
  return tabs;
});

function resolveTab(value: unknown): RunRecordTab | undefined {
  const key = typeof value === 'string' ? value : undefined;
  if (
    key &&
    (TAB_KEYS as readonly string[]).includes(key) &&
    allowedTabs.value.includes(key as RunRecordTab)
  ) {
    return key as RunRecordTab;
  }
  return undefined;
}

const activeTab = ref<RunRecordTab>(
  resolveTab(route.query.tab) ?? allowedTabs.value[0] ?? 'autoTask',
);

watch(
  () => route.query.tab,
  (tab) => {
    const resolved = resolveTab(tab);
    if (resolved) {
      activeTab.value = resolved;
    }
  },
);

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
    <div
      class="bg-card flex h-full min-h-0 flex-col overflow-hidden rounded-lg p-4"
    >
      <Tabs
        v-model:active-key="activeTab"
        class="h-full min-h-0"
        :classes="{ body: 'h-full min-h-0', content: 'h-full min-h-0' }"
      >
        <TabPane
          v-if="canAutoTask"
          key="autoTask"
          :tab="$t('pages.ai.runRecords.tabAutoTask')"
        >
          <div class="h-full min-h-0">
            <AgentRunRecords
              v-if="activeTab === 'autoTask'"
              :job-id="runsJobId"
              :job-name="runsJobName"
              @change-filter="changeRunsFilter"
              @clear-filter="clearRunsFilter"
            />
          </div>
        </TabPane>
        <TabPane
          v-if="canSession"
          key="session"
          :tab="$t('pages.ai.runRecords.tabSession')"
        >
          <div class="h-full min-h-0">
            <SessionOpsTab v-if="activeTab === 'session'" />
          </div>
        </TabPane>
        <TabPane
          v-if="canWorkflow"
          key="workflow"
          :tab="$t('pages.ai.runRecords.tabWorkflow')"
        >
          <div class="h-full min-h-0">
            <WorkflowRunOpsTab v-if="activeTab === 'workflow'" />
          </div>
        </TabPane>
        <TabPane
          v-if="canEval"
          key="eval"
          :tab="$t('pages.ai.runRecords.tabEval')"
        >
          <div class="h-full min-h-0">
            <EvalRunOpsTab v-if="activeTab === 'eval'" />
          </div>
        </TabPane>
        <TabPane
          v-if="canKnowledge"
          key="knowledge"
          :tab="$t('pages.ai.runRecords.tabKnowledge')"
        >
          <div class="h-full min-h-0">
            <KnowledgeIndexTab v-if="activeTab === 'knowledge'" />
          </div>
        </TabPane>
      </Tabs>
    </div>
  </Page>
</template>

<style scoped>
:deep(.vxe-grid) {
  height: 100% !important;
}

:deep(.ant-tabs > .ant-tabs-body-holder) {
  display: flex;
  flex-direction: column;
  min-height: 0;
}

:deep(.ant-tabs > .ant-tabs-body-holder > .ant-tabs-body) {
  display: flex;
  flex: 1 1 auto;
  flex-direction: column;
  min-height: 0;
}

:deep(.ant-tabs > .ant-tabs-body-holder > .ant-tabs-body > .ant-tabs-content) {
  flex: 1 1 auto;
  min-height: 0;
  overflow: hidden;
}
</style>
