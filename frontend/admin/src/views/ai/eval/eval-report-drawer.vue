<script setup lang="ts">
import type { ID } from '@/api/common';
import type { AiEvalRunView } from '@mud/contracts/ai';
import type { DescriptionsProps } from 'antdv-next';

import { computed, ref } from 'vue';

import { aiEvalRunDetail } from '@/api/ai/eval';
import { useVbenDrawer } from '@/components';
import { formatDateTime } from '@mud/foundation';
import { useI18n } from '@mud/ui/locales';
import { Descriptions, Empty, Spin, Table, Tag } from 'antdv-next';

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};

interface DrawerData {
  run?: AiEvalRunView;
  runId?: ID;
}

const loading = ref(false);
const run = ref<AiEvalRunView>();

function statusText(status: string) {
  const key = `pages.ai.eval.runStatus${status}`;
  const label = t(key);
  return label === key ? status : label;
}

const detailItems = computed<DescriptionsProps['items']>(() => {
  const current = run.value;
  if (!current) {
    return [];
  }
  return [
    {
      label: t('pages.ai.eval.columnStatus'),
      value: statusText(current.status),
    },
    { label: t('pages.ai.eval.columnScore'), value: String(current.avgScore) },
    {
      label: t('pages.ai.eval.columnPassed'),
      value: `${current.passedCases} / ${current.totalCases}`,
    },
    {
      label: t('pages.ai.eval.columnFinishedAt'),
      value: formatDateTime(current.finishedAt ?? undefined),
    },
    ...(current.errorMessage
      ? [{ label: 'Error', value: current.errorMessage }]
      : []),
  ];
});

const strategyColumns = [
  {
    dataIndex: 'label',
    title: t('pages.ai.eval.columnStrategy'),
  },
  {
    dataIndex: 'modelKey',
    title: t('pages.ai.eval.columnModel'),
  },
  {
    dataIndex: 'replayMode',
    title: t('pages.ai.eval.replayMode'),
    width: 130,
  },
  {
    dataIndex: 'avgScore',
    title: t('pages.ai.eval.columnScore'),
  },
  {
    dataIndex: 'passed',
    title: t('pages.ai.eval.columnPassed'),
  },
  {
    dataIndex: 'inputTokens',
    title: t('pages.ai.eval.columnTokens'),
  },
  {
    dataIndex: 'avgCitationAccuracy',
    title: t('pages.ai.eval.gbCitationAccuracy'),
    width: 120,
  },
];

const caseColumns = [
  {
    dataIndex: 'caseId',
    title: t('pages.ai.eval.caseTitle'),
  },
  {
    dataIndex: 'strategyLabel',
    title: t('pages.ai.eval.columnStrategy'),
  },
  {
    dataIndex: 'score',
    title: t('pages.ai.eval.columnScore'),
  },
  {
    dataIndex: 'reason',
    title: t('pages.ai.eval.caseReason'),
  },
  {
    dataIndex: 'citationAccuracy',
    title: t('pages.ai.eval.gbCitationAccuracy'),
    width: 120,
  },
];

const regressionColumns = [
  {
    dataIndex: 'caseId',
    title: t('pages.ai.eval.regressionCase'),
  },
  {
    dataIndex: 'strategyLabel',
    title: t('pages.ai.eval.regressionStrategy'),
  },
  {
    dataIndex: 'baselineScore',
    title: t('pages.ai.eval.regressionBaseline'),
  },
  {
    dataIndex: 'currentScore',
    title: t('pages.ai.eval.regressionCurrent'),
  },
  {
    dataIndex: 'drift',
    title: t('pages.ai.eval.regressionDrift'),
    width: 120,
  },
];

const hasRegressions = computed(
  () => (run.value?.report?.regressions?.length ?? 0) > 0,
);

const graphBenefitItems = computed<DescriptionsProps['items']>(() => {
  const benefit = run.value?.report?.graphBenefit;
  if (!benefit) {
    return [];
  }
  return [
    { label: t('pages.ai.eval.gbBaseline'), value: benefit.baselineLabel },
    { label: t('pages.ai.eval.gbGraph'), value: benefit.graphLabel },
    {
      label: t('pages.ai.eval.gbTotalCases'),
      value: String(benefit.totalCases),
    },
    {
      label: t('pages.ai.eval.gbMultiHopCases'),
      value: `${benefit.multiHopCases}（${Math.round(benefit.multiHopRatio * 100)}%）`,
    },
    {
      label: t('pages.ai.eval.gbBaselineQuality'),
      value: benefit.baselineAnswerQuality,
    },
    {
      label: t('pages.ai.eval.gbGraphQuality'),
      value: benefit.graphAnswerQuality,
    },
    { label: t('pages.ai.eval.gbLift'), value: benefit.answerQualityLift },
    ...(benefit.graphCitationAccuracy != null
      ? [
          {
            label: t('pages.ai.eval.gbCitationAccuracy'),
            value: benefit.graphCitationAccuracy,
          },
        ]
      : []),
    {
      label: t('pages.ai.eval.gbVerdictReason'),
      value: benefit.verdictReason,
    },
  ];
});

const [BasicDrawer, drawerApi] = useVbenDrawer({
  async onOpenChange(isOpen) {
    if (!isOpen) {
      return null;
    }
    const data = drawerApi.getData() as DrawerData;
    if (data?.run) {
      run.value = data.run;
      return null;
    }
    if (data?.runId == null) {
      return null;
    }
    loading.value = true;
    try {
      run.value = await aiEvalRunDetail(data.runId);
    } catch (error) {
      console.error(error);
      run.value = undefined;
    } finally {
      loading.value = false;
    }
    return null;
  },
});
</script>

<template>
  <BasicDrawer :title="$t('pages.ai.eval.reportTitle')" :width="1000">
    <Spin :spinning="loading" size="large">
      <Empty
        v-if="!loading && !run"
        :description="$t('pages.ai.eval.reportPending')"
      />
      <div v-else-if="run" class="flex flex-col gap-4">
        <Descriptions :column="2" :items="detailItems" bordered size="small" />

        <div v-if="run.report">
          <div class="mb-2 text-[15px] font-medium">
            {{ $t('pages.ai.eval.columnStrategy') }}
          </div>
          <Table
            :columns="strategyColumns"
            :data-source="run.report.strategies"
            :pagination="false"
            row-key="label"
            size="small"
          >
            <template #bodyCell="{ column, record }">
              <template v-if="column.dataIndex === 'replayMode'">
                <Tag
                  :color="record.replayMode === 'recorded' ? 'blue' : 'default'"
                >
                  {{
                    record.replayMode === 'recorded'
                      ? $t('pages.ai.eval.replayModeRecorded')
                      : $t('pages.ai.eval.replayModeLive')
                  }}
                </Tag>
              </template>
              <template v-else-if="column.dataIndex === 'passed'">
                {{ record.passed }} / {{ record.total }}
              </template>
              <template v-else-if="column.dataIndex === 'inputTokens'">
                {{ record.inputTokens }} / {{ record.outputTokens }}
              </template>
              <template v-else-if="column.dataIndex === 'avgCitationAccuracy'">
                {{
                  record.avgCitationAccuracy == null
                    ? '—'
                    : record.avgCitationAccuracy
                }}
              </template>
            </template>
          </Table>

          <div v-if="graphBenefitItems?.length" class="mt-4">
            <div class="mb-2 text-[15px] font-medium">
              {{ $t('pages.ai.eval.graphBenefitTitle') }}
            </div>
            <Descriptions
              :column="2"
              :items="graphBenefitItems ?? []"
              bordered
              size="small"
            />
            <Tag
              v-if="run.report?.graphBenefit"
              class="mt-2"
              :color="run.report.graphBenefit.recommended ? 'green' : 'orange'"
            >
              {{
                run.report.graphBenefit.recommended
                  ? $t('pages.ai.eval.gbRecommended')
                  : $t('pages.ai.eval.gbNotRecommended')
              }}
            </Tag>
          </div>

          <div class="mt-4 mb-2 text-[15px] font-medium">
            {{ $t('pages.ai.eval.caseDetail') }}
          </div>
          <Table
            :columns="caseColumns"
            :data-source="run.report.cases"
            :pagination="false"
            row-key="caseId"
            size="small"
          >
            <template #bodyCell="{ column, record }">
              <template v-if="column.dataIndex === 'score'">
                <Tag :color="record.passed ? 'green' : 'red'">
                  {{ record.score }}
                </Tag>
              </template>
              <template v-else-if="column.dataIndex === 'citationAccuracy'">
                {{
                  record.citationAccuracy == null
                    ? '—'
                    : record.citationAccuracy
                }}
              </template>
            </template>
          </Table>

          <div v-if="hasRegressions" class="mt-4">
            <div class="mb-1 text-[15px] font-medium">
              {{ $t('pages.ai.eval.regressionTitle') }}
            </div>
            <div class="mb-2 text-xs opacity-70">
              {{ $t('pages.ai.eval.regressionHint') }}
            </div>
            <Table
              :columns="regressionColumns"
              :data-source="run.report?.regressions ?? []"
              :pagination="false"
              :row-key="(record) => `${record.strategyLabel}:${record.caseId}`"
              size="small"
            >
              <template #bodyCell="{ column, record }">
                <template v-if="column.dataIndex === 'drift'">
                  <Tag color="red">{{ record.drift }}</Tag>
                </template>
              </template>
            </Table>
          </div>
        </div>
        <Empty
          v-else
          class="py-6"
          :description="$t('pages.ai.eval.reportPending')"
        />
      </div>
    </Spin>
  </BasicDrawer>
</template>
