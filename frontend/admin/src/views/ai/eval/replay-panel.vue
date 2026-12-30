<script setup lang="ts">
import type { AiAgent } from '@/api/ai/agent/model';
import type { ID, PageQuery } from '@/api/common';
import type {
  AiExecutionEventRow,
  AiReplayDiffReport,
  AiWorkflowRunSummary,
} from '@mud/contracts/ai';

import { computed, onBeforeUnmount, ref } from 'vue';

import { aiAgentList } from '@/api/ai/agent';
import {
  AI_EVAL_SET_LIMIT,
  aiEvalDiff,
  aiEvalSourceRuns,
  aiEvalTimeline,
} from '@/api/ai/eval';
import { useVbenModal } from '@/components';
import { formatDateTime } from '@mud/foundation';
import { useI18n } from '@mud/ui/locales';
import { Button, Empty, Select, Space, Table, Tag } from 'antdv-next';

import EvalFromRunModal from './eval-from-run-modal.vue';
import ReplayCheckpointPanel from './replay-checkpoint-panel.vue';

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};

const agents = ref<AiAgent[]>([]);
const selectedAgentId = ref<string>();
const runs = ref<AiWorkflowRunSummary[]>([]);
const loadingRuns = ref(false);
const loadingTimeline = ref(false);
/** 最近一次成功拉取/增量更新时间的展示值，满足实时刷新页面的最后更新提示 */
const lastUpdatedLabel = ref('');

const leftRunId = ref<string>();
const rightRunId = ref<string>();
const timeline = ref<AiExecutionEventRow[]>([]);
const diff = ref<AiReplayDiffReport>();

const [EvalFromRunModalComponent, fromRunModalApi] = useVbenModal({
  connectedComponent: EvalFromRunModal,
});

let pollTimer: ReturnType<typeof setInterval> | undefined;
/** 请求序号：快速切换 Agent/运行或重复点查询时，丢弃过期响应避免旧数据覆盖新结果 */
let runsRequestSeq = 0;
let timelineRequestSeq = 0;

const agentOptions = computed(() =>
  agents.value.map((agent) => ({
    label: agent.name,
    value: String(agent.id),
  })),
);

const runOptions = computed(() =>
  runs.value.map((run) => ({
    label: `${run.runKey} · ${run.status}`,
    value: String(run.runId),
  })),
);

const leftRun = computed(() =>
  runs.value.find((run) => String(run.runId) === leftRunId.value),
);

const timelineColumns = [
  {
    dataIndex: 'seq',
    title: t('pages.ai.eval.timelineSeq'),
    width: 90,
  },
  {
    dataIndex: 'eventType',
    title: t('pages.ai.eval.timelineEvent'),
    width: 150,
  },
  {
    dataIndex: 'nodeId',
    title: t('pages.ai.eval.timelineNode'),
    width: 160,
  },
  {
    dataIndex: 'createdAt',
    title: t('pages.ai.eval.timelineTime'),
    width: 180,
  },
  {
    dataIndex: 'payloadJson',
    title: t('pages.ai.eval.timelinePayload'),
  },
];

const diffColumns = [
  {
    dataIndex: 'nodeId',
    title: t('pages.ai.eval.diffNode'),
    width: 160,
  },
  {
    dataIndex: 'leftContent',
    title: t('pages.ai.eval.diffLeftContent'),
  },
  {
    dataIndex: 'rightContent',
    title: t('pages.ai.eval.diffRightContent'),
  },
  {
    dataIndex: 'routeChanged',
    title: t('pages.ai.eval.routeChanged'),
    width: 120,
  },
  {
    dataIndex: 'toolSequenceDiff',
    title: t('pages.ai.eval.replayToolSeqDiff'),
    width: 130,
  },
  {
    dataIndex: 'errorCode',
    title: t('pages.ai.eval.replayErrorCode'),
    width: 200,
  },
];

async function loadAgents() {
  try {
    const query: PageQuery = { pageNum: 1, pageSize: 200 };
    const result = await aiAgentList(query);
    agents.value = result?.rows ?? [];
  } catch (error) {
    console.error(error);
    window.message.error(t('pages.ai.eval.replayLoadFailed'));
    agents.value = [];
  }
}

async function loadRuns(agentId: string) {
  const seq = ++runsRequestSeq;
  stopPolling();
  loadingRuns.value = true;
  timeline.value = [];
  diff.value = undefined;
  leftRunId.value = undefined;
  rightRunId.value = undefined;
  runs.value = [];
  try {
    const list = await aiEvalSourceRuns({
      agentId,
      limit: AI_EVAL_SET_LIMIT,
    });
    if (seq !== runsRequestSeq) {
      return;
    }
    // 只有工作流模式的运行才有节点级事件时间线
    runs.value = (list ?? []).filter(
      (run) => run.orchestrationMode === 'graph',
    );
  } catch (error) {
    console.error(error);
    if (seq === runsRequestSeq) {
      window.message.error(t('pages.ai.eval.replayLoadFailed'));
      runs.value = [];
    }
  } finally {
    if (seq === runsRequestSeq) {
      loadingRuns.value = false;
    }
  }
}

function onAgentChange(agentId: string) {
  selectedAgentId.value = agentId;
  void loadRuns(agentId);
}

function onForked() {
  if (selectedAgentId.value) {
    void loadRuns(selectedAgentId.value);
  }
}

function handleCreateFromRun() {
  if (!leftRunId.value) {
    return;
  }
  const run = runs.value.find((item) => String(item.runId) === leftRunId.value);
  fromRunModalApi.setData({ runId: leftRunId.value, runKey: run?.runKey });
  fromRunModalApi.open();
}

function stopPolling() {
  if (pollTimer) {
    clearInterval(pollTimer);
    pollTimer = undefined;
  }
}

async function loadTimeline() {
  if (!leftRunId.value) {
    return;
  }
  const seq = ++timelineRequestSeq;
  loadingTimeline.value = true;
  try {
    const rows = await aiEvalTimeline(leftRunId.value as ID);
    if (seq !== timelineRequestSeq) {
      return;
    }
    timeline.value = rows ?? [];
    lastUpdatedLabel.value = formatDateTime(new Date().toISOString());
    startPollingIfNeeded();
  } catch (error) {
    console.error(error);
    if (seq === timelineRequestSeq) {
      window.message.error(t('pages.ai.eval.replayLoadFailed'));
    }
  } finally {
    if (seq === timelineRequestSeq) {
      loadingTimeline.value = false;
    }
  }
}

/**
 * 增量拉取：仅当基准运行仍在执行时按 seq 增量续拉，避免整表重取。
 */
function startPollingIfNeeded() {
  stopPolling();
  if (leftRun.value?.status !== 'Running') {
    return;
  }
  pollTimer = setInterval(async () => {
    const lastSeq = timeline.value.at(-1)?.seq ?? 0;
    try {
      const rows = await aiEvalTimeline(
        leftRunId.value as ID,
        lastSeq > 0 ? lastSeq : null,
      );
      if (rows && rows.length > 0) {
        timeline.value.push(...rows);
        lastUpdatedLabel.value = formatDateTime(new Date().toISOString());
      }
    } catch (error) {
      // 轮询失败保留当前快照并继续下一轮，不中断盯守
      console.error(error);
    }
  }, 3000);
}

async function loadDiff() {
  if (!leftRunId.value || !rightRunId.value) {
    return;
  }
  try {
    diff.value = await aiEvalDiff(
      leftRunId.value as ID,
      rightRunId.value as ID,
    );
  } catch (error) {
    console.error(error);
    window.message.error(t('pages.ai.eval.replayLoadFailed'));
    diff.value = undefined;
  }
}

onBeforeUnmount(stopPolling);

void loadAgents();
</script>

<template>
  <div class="flex flex-col gap-4">
    <Space wrap>
      <span class="text-muted-foreground text-sm">
        {{ $t('pages.ai.eval.replayAgent') }}
      </span>
      <Select
        :options="agentOptions"
        :placeholder="$t('pages.ai.eval.selectAgentPlaceholder')"
        show-search
        style="min-width: 240px"
        @change="onAgentChange"
      />
      <Select
        v-model:value="leftRunId"
        :disabled="runs.length === 0"
        :loading="loadingRuns"
        :options="runOptions"
        :placeholder="$t('pages.ai.eval.replayLeft')"
        show-search
        style="min-width: 260px"
      />
      <Select
        v-model:value="rightRunId"
        :disabled="runs.length === 0"
        :options="runOptions"
        :placeholder="$t('pages.ai.eval.replayRight')"
        show-search
        style="min-width: 260px"
      />
      <Button
        :disabled="!leftRunId"
        :loading="loadingTimeline"
        type="primary"
        @click="loadTimeline"
      >
        {{ $t('pages.ai.eval.loadRuns') }}
      </Button>
      <Button :disabled="!leftRunId || !rightRunId" @click="loadDiff">
        {{ $t('pages.ai.eval.diffAction') }}
      </Button>
      <Button
        v-access:code="['ai:eval:manage']"
        :disabled="!leftRunId"
        @click="handleCreateFromRun"
      >
        {{ $t('pages.ai.eval.fromRunAction') }}
      </Button>
      <span
        v-if="lastUpdatedLabel"
        class="text-muted-foreground text-xs"
        data-testid="replay-last-updated"
      >
        {{ $t('pages.ai.eval.replayLastUpdated', { time: lastUpdatedLabel }) }}
      </span>
    </Space>

    <ReplayCheckpointPanel :run-id="leftRunId" @forked="onForked" />

    <Empty
      v-if="timeline.length === 0 && !loadingTimeline"
      :description="$t('pages.ai.eval.timelineEmpty')"
    />
    <Table
      v-else
      :columns="timelineColumns"
      :data-source="timeline"
      :pagination="false"
      row-key="seq"
      size="small"
    >
      <template #bodyCell="{ column, record }">
        <template v-if="column.dataIndex === 'createdAt'">
          {{ formatDateTime(record.createdAt) }}
        </template>
        <template v-else-if="column.dataIndex === 'payloadJson'">
          <pre class="text-muted-foreground max-h-24 overflow-auto text-xs">{{
            record.payloadJson
          }}</pre>
        </template>
        <template v-else-if="column.dataIndex === 'nodeId'">
          {{ record.nodeId ?? '-' }}
        </template>
      </template>
    </Table>

    <div v-if="diff" class="flex flex-col gap-2">
      <div class="text-[15px] font-medium">
        {{ $t('pages.ai.eval.diffTitle') }}
        <span class="text-muted-foreground text-xs">
          {{
            $t('pages.ai.eval.diffSummary', {
              count: diff.differences.length,
              equal: diff.equalNodes,
            })
          }}
        </span>
      </div>
      <Empty
        v-if="diff.differences.length === 0"
        :description="$t('pages.ai.eval.diffNone')"
      />
      <Table
        v-else
        :columns="diffColumns"
        :data-source="diff.differences"
        :pagination="false"
        row-key="nodeId"
        size="small"
      >
        <template #bodyCell="{ column, record }">
          <template v-if="column.dataIndex === 'leftContent'">
            <pre class="text-muted-foreground max-h-24 overflow-auto text-xs">{{
              record.leftContent ?? '-'
            }}</pre>
          </template>
          <template v-else-if="column.dataIndex === 'rightContent'">
            <pre class="text-muted-foreground max-h-24 overflow-auto text-xs">{{
              record.rightContent ?? '-'
            }}</pre>
          </template>
          <template v-else-if="column.dataIndex === 'routeChanged'">
            <Tag :color="record.routeChanged ? 'red' : 'default'">
              {{ record.routeChanged ? 'Y' : 'N' }}
            </Tag>
          </template>
          <template v-else-if="column.dataIndex === 'toolSequenceDiff'">
            <Tag :color="record.toolSequenceDiff ? 'orange' : 'default'">
              {{ record.toolSequenceDiff ? 'Y' : 'N' }}
            </Tag>
          </template>
          <template v-else-if="column.dataIndex === 'errorCode'">
            {{ record.errorCodeLeft ?? '-' }} /
            {{ record.errorCodeRight ?? '-' }}
          </template>
        </template>
      </Table>
    </div>
    <EvalFromRunModalComponent />
  </div>
</template>
