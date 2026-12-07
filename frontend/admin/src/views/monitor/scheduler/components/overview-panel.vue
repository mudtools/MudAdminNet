<script setup lang="ts">
import type { JobOverview } from '@/api/monitor/job/model';

import { computed, onMounted, ref, watch } from 'vue';

import { jobOverview } from '@/api/monitor/job';
import { useI18n } from '@mud/ui/locales';
import { Alert, Card, Empty, Segmented, Spin, Tag } from 'antdv-next';
import dayjs from 'dayjs';

const emit = defineEmits<{
  /** 点击失败 Top5：带任务名跳转到执行历史 */
  filterJob: [jobName: string];
  /** 执行端运行态透传给页顶告警（docs/PRD/PRD-13 §F2） */
  workerStatus: [status: JobOverview['workerStatus']];
}>();

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, number | string>) => string;
};

const hoursOptions = computed(() => [
  { label: t('pages.monitor.scheduler.overview.range1h'), value: 1 },
  { label: t('pages.monitor.scheduler.overview.range24h'), value: 24 },
  { label: t('pages.monitor.scheduler.overview.range7d'), value: 168 },
]);

const hours = ref(24);
const loading = ref(false);
const data = ref<JobOverview>();
const failed = ref(false);

interface MetricCard {
  label: string;
  value: number;
  suffix: string;
  /** 副信息（如全角色实例总数；仅部分卡片展示） */
  hint?: string;
  danger: boolean;
}

const metrics = computed<MetricCard[]>(() => {
  const overview = data.value;
  return [
    {
      label: t('pages.monitor.scheduler.overview.executions'),
      value: overview?.executions ?? 0,
      suffix: t('pages.monitor.scheduler.overview.unitTimes'),
      danger: false,
    },
    {
      label: t('pages.monitor.scheduler.overview.successRate'),
      value: overview?.successRate ?? 0,
      suffix: '%',
      danger: (overview?.successRate ?? 0) < 90,
    },
    {
      label: t('pages.monitor.scheduler.overview.averageCost'),
      value: overview?.averageCostMs ?? 0,
      suffix: 'ms',
      danger: false,
    },
    {
      label: t('pages.monitor.scheduler.overview.failed'),
      value: overview?.failed ?? 0,
      suffix: t('pages.monitor.scheduler.overview.unitTimes'),
      danger: (overview?.failed ?? 0) > 0,
    },
    {
      // 主值改"在线执行端"口径（PRD-13 FIX-03）：全角色总数降为副信息，避免管理端自身掩盖执行端失联
      label: t('pages.monitor.scheduler.overview.onlineWorkers'),
      value: overview?.workerOnlineCount ?? 0,
      suffix: t('pages.monitor.scheduler.overview.unitInstances'),
      hint: t('pages.monitor.scheduler.overview.totalInstancesHint', {
        count: overview?.onlineInstances ?? 0,
      }),
      // 单机注册表（undetectable）拿不到跨进程事实，不做红色告警，避免开发态常态假红（PRD-13 D2）
      danger:
        (overview?.workerStatus ?? 'undetectable') !== 'undetectable' &&
        (overview?.workerOnlineCount ?? 0) === 0,
    },
  ];
});

const noExecutions = computed(
  () => !loading.value && (data.value?.executions ?? 0) === 0,
);
async function load() {
  loading.value = true;
  failed.value = false;
  try {
    data.value = await jobOverview(hours.value);
    emit('workerStatus', data.value?.workerStatus ?? 'undetectable');
  } catch {
    failed.value = true;
  } finally {
    loading.value = false;
  }
}

watch(hours, load);
onMounted(load);

function formatTime(value?: null | string) {
  return value ? dayjs(value).format('MM-DD HH:mm:ss') : '-';
}

function formatPlan(cron?: null | string, intervalSeconds?: null | number) {
  if (cron) {
    return cron;
  }
  return intervalSeconds
    ? t('pages.monitor.scheduler.format.everySeconds', {
        seconds: intervalSeconds,
      })
    : '-';
}
</script>

<template>
  <Spin
    :spinning="loading"
    size="large"
    :styles="{ root: { height: '100%' }, container: { height: '100%' } }"
  >
    <div class="flex h-full min-h-0 flex-col gap-4">
      <div class="flex flex-wrap items-center justify-between gap-3">
        <div>
          <div class="text-foreground text-base font-medium">
            {{ $t('pages.monitor.scheduler.overview.title') }}
          </div>
          <div class="text-muted-foreground mt-0.5 text-xs">
            {{ $t('pages.monitor.scheduler.overview.subtitle') }}
          </div>
        </div>
        <Segmented v-model:value="hours" :options="hoursOptions" />
      </div>

      <div class="grid shrink-0 grid-cols-2 gap-3 md:grid-cols-5">
        <Card v-for="metric of metrics" :key="metric.label" size="small">
          <div class="text-muted-foreground text-xs">{{ metric.label }}</div>
          <div
            class="mt-1.5 text-2xl font-semibold tabular-nums"
            :class="metric.danger ? 'text-red-500' : 'text-foreground'"
          >
            {{ metric.value }}
            <span class="text-muted-foreground ml-0.5 text-xs font-normal">
              {{ metric.suffix }}
            </span>
          </div>
          <div v-if="metric.hint" class="text-muted-foreground mt-1 text-xs">
            {{ metric.hint }}
          </div>
        </Card>
      </div>

      <Alert
        v-if="failed"
        type="error"
        show-icon
        :message="$t('pages.monitor.scheduler.overview.loadFailed')"
      />

      <div
        v-else
        class="flex min-h-0 flex-1 flex-col gap-4"
        :class="{ 'opacity-60': noExecutions }"
      >
        <div
          v-if="noExecutions"
          class="border-border bg-card/40 text-muted-foreground rounded-lg border border-dashed px-3 py-2 text-xs"
        >
          {{ $t('pages.monitor.scheduler.overview.emptyWindow') }}
        </div>
        <div class="grid min-h-0 flex-1 grid-cols-1 gap-4 lg:grid-cols-2">
          <Card
            size="small"
            :title="$t('pages.monitor.scheduler.overview.failureTop')"
            class="flex min-h-0 flex-col"
            :classes="{ body: 'flex min-h-0 flex-1 flex-col overflow-y-auto' }"
          >
            <template #extra>
              <span class="text-muted-foreground text-xs">
                {{ $t('pages.monitor.scheduler.overview.failureTopHint') }}
              </span>
            </template>
            <div
              v-if="!data?.failureTop.length"
              class="flex flex-1 items-center justify-center"
            >
              <Empty
                :image-size="60"
                :description="$t('pages.monitor.scheduler.overview.noFailure')"
              />
            </div>
            <ul v-else class="flex flex-col">
              <li
                v-for="item of data.failureTop"
                :key="`${item.jobGroup}-${item.jobName}`"
                class="hover:bg-accent/60 flex cursor-pointer items-center justify-between gap-3 rounded-md px-2 py-2"
                @click="emit('filterJob', item.jobName)"
              >
                <div class="flex min-w-0 items-center gap-2">
                  <span class="truncate font-medium">{{ item.jobName }}</span>
                  <Tag class="shrink-0">{{ item.jobGroup }}</Tag>
                </div>
                <div class="flex shrink-0 items-center gap-3 text-sm">
                  <span class="text-red-500 tabular-nums">
                    {{
                      $t('pages.monitor.scheduler.format.count', {
                        count: item.failures,
                      })
                    }}
                  </span>
                  <span class="text-muted-foreground tabular-nums">
                    {{ formatTime(item.lastFailureAt) }}
                  </span>
                </div>
              </li>
            </ul>
          </Card>

          <Card
            size="small"
            :title="$t('pages.monitor.scheduler.overview.upcomingTop')"
            class="flex min-h-0 flex-col"
            :classes="{ body: 'flex min-h-0 flex-1 flex-col overflow-y-auto' }"
          >
            <template #extra>
              <span class="text-muted-foreground text-xs">
                {{ $t('pages.monitor.scheduler.overview.upcomingTopHint') }}
              </span>
            </template>
            <div
              v-if="!data?.upcoming.length"
              class="flex flex-1 items-center justify-center"
            >
              <Empty
                :image-size="60"
                :description="$t('pages.monitor.scheduler.overview.noUpcoming')"
              />
            </div>
            <ul v-else class="flex flex-col">
              <li
                v-for="item of data.upcoming"
                :key="`${item.jobGroup}-${item.jobName}`"
                class="flex items-center justify-between gap-3 rounded-md px-2 py-2"
              >
                <div class="flex min-w-0 items-center gap-2">
                  <span class="truncate font-medium">{{ item.jobName }}</span>
                  <Tag class="shrink-0">{{ item.jobGroup }}</Tag>
                </div>
                <div class="flex shrink-0 items-center gap-3 text-sm">
                  <code class="text-muted-foreground">
                    {{ formatPlan(item.cron, item.intervalSeconds) }}
                  </code>
                  <span class="tabular-nums">
                    {{ formatTime(item.nextFireTime) }}
                  </span>
                </div>
              </li>
            </ul>
          </Card>
        </div>
      </div>
    </div>
  </Spin>
</template>
