<script setup lang="ts">
import type { JobOverview } from '@/api/monitor/job/model';

import type { JobLogFilter } from '../shared';

import { computed, onMounted, ref, watch } from 'vue';

import { jobOverview } from '@/api/monitor/job';
import { StatCard } from '@mud/ui/business';
import { useI18n } from '@mud/ui/locales';
import { Alert, Card, Empty, Segmented, Spin, Tag } from 'antdv-next';
import dayjs from 'dayjs';

const emit = defineEmits<{
  /** 点击失败 Top5：带任务名与分组跳转到执行历史 */
  filterJob: [filter: JobLogFilter];
  /** 执行端运行态透传给页顶告警（docs/需求说明-06-AI知识库.md） */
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

type StatColor = 'destructive' | 'primary' | 'success' | 'warning';

interface MetricCard {
  title: string;
  value: number;
  suffix: string;
  desc: string;
  color: StatColor;
  icon: string;
}

const metrics = computed<MetricCard[]>(() => {
  const overview = data.value;
  const successRate = overview?.successRate ?? 0;
  const failedCount = overview?.failed ?? 0;
  const workerStatus = overview?.workerStatus ?? 'undetectable';
  const workerOnline = overview?.workerOnlineCount ?? 0;

  return [
    {
      title: t('pages.monitor.scheduler.overview.executions'),
      value: overview?.executions ?? 0,
      suffix: ` ${t('pages.monitor.scheduler.overview.unitTimes')}`,
      desc: t('pages.monitor.scheduler.overview.descExecutions'),
      color: 'primary',
      icon: 'icon-[lucide--calendar-check]',
    },
    {
      title: t('pages.monitor.scheduler.overview.successRate'),
      value: successRate,
      suffix: '%',
      desc: t('pages.monitor.scheduler.overview.descSuccessRate'),
      color: successRate < 90 ? 'destructive' : 'success',
      icon: 'icon-[lucide--badge-check]',
    },
    {
      title: t('pages.monitor.scheduler.overview.averageCost'),
      value: overview?.averageCostMs ?? 0,
      suffix: ' ms',
      desc: t('pages.monitor.scheduler.overview.descAverageCost'),
      color: 'warning',
      icon: 'icon-[lucide--timer]',
    },
    {
      title: t('pages.monitor.scheduler.overview.failed'),
      value: failedCount,
      suffix: ` ${t('pages.monitor.scheduler.overview.unitTimes')}`,
      desc: t('pages.monitor.scheduler.overview.descFailed'),
      color: failedCount > 0 ? 'destructive' : 'primary',
      icon: 'icon-[lucide--circle-x]',
    },
    {
      // 主值口径为在线执行端：全角色总数降为描述，避免管理端自身掩盖执行端失联
      title: t('pages.monitor.scheduler.overview.onlineWorkers'),
      value: workerOnline,
      suffix: ` ${t('pages.monitor.scheduler.overview.unitInstances')}`,
      desc: t('pages.monitor.scheduler.overview.totalInstancesHint', {
        count: overview?.onlineInstances ?? 0,
      }),
      // 单机注册表（undetectable）拿不到跨进程事实，不标红避免开发态常态假红
      color:
        workerStatus === 'undetectable'
          ? 'primary'
          : workerOnline > 0
            ? 'success'
            : 'destructive',
      icon: 'icon-[lucide--server]',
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
    <div class="enter-y flex h-full min-h-0 flex-col gap-4 overflow-y-auto">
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

      <div
        class="grid shrink-0 grid-cols-1 gap-3 min-[420px]:grid-cols-2 md:grid-cols-5"
      >
        <StatCard
          v-for="metric of metrics"
          :key="metric.title"
          :color="metric.color"
          :desc="metric.desc"
          :icon="metric.icon"
          :suffix="metric.suffix"
          :title="metric.title"
          :value="metric.value"
        />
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
            class="flex min-h-0 flex-col"
            :classes="{ body: 'flex min-h-0 flex-1 flex-col overflow-y-auto' }"
          >
            <template #title>
              <div class="flex items-center gap-2">
                <span
                  class="icon-[lucide--circle-x] text-destructive size-[18px]"
                ></span>
                <span>{{
                  $t('pages.monitor.scheduler.overview.failureTop')
                }}</span>
              </div>
            </template>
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
                class="hover:bg-accent/60 flex cursor-pointer items-center justify-between gap-3 rounded-md px-2 py-2 transition-colors"
                @click="
                  emit('filterJob', {
                    jobGroup: item.jobGroup,
                    jobName: item.jobName,
                  })
                "
              >
                <div class="flex min-w-0 items-center gap-2">
                  <span class="truncate font-medium">
                    {{ item.jobDisplayName ?? item.jobName }}
                  </span>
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
            class="flex min-h-0 flex-col"
            :classes="{ body: 'flex min-h-0 flex-1 flex-col overflow-y-auto' }"
          >
            <template #title>
              <div class="flex items-center gap-2">
                <span
                  class="icon-[lucide--calendar-clock] text-primary size-[18px]"
                ></span>
                <span>{{
                  $t('pages.monitor.scheduler.overview.upcomingTop')
                }}</span>
              </div>
            </template>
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
                class="hover:bg-accent/60 flex items-center justify-between gap-3 rounded-md px-2 py-2 transition-colors"
              >
                <div class="flex min-w-0 items-center gap-2">
                  <span class="truncate font-medium">
                    {{ item.jobDisplayName ?? item.jobName }}
                  </span>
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
