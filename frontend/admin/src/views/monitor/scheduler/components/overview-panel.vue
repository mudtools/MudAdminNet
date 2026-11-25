<script setup lang="ts">
import type { JobOverview } from '@/api/monitor/job/model';

import { computed, onMounted, ref, watch } from 'vue';

import { jobOverview } from '@/api/monitor/job';
import { Alert, Card, Empty, Segmented, Spin, Tag } from 'antdv-next';
import dayjs from 'dayjs';

const emit = defineEmits<{
  /** 点击失败 Top5：带任务名跳转到执行历史 */
  filterJob: [jobName: string];
}>();

const hoursOptions = [
  { label: '近 1 小时', value: 1 },
  { label: '近 24 小时', value: 24 },
  { label: '近 7 天', value: 168 },
];

const hours = ref(24);
const loading = ref(false);
const data = ref<JobOverview>();
const failed = ref(false);

const metrics = computed(() => {
  const overview = data.value;
  return [
    {
      label: '执行次数',
      value: overview?.executions ?? 0,
      suffix: '次',
      danger: false,
    },
    {
      label: '成功率',
      value: overview?.successRate ?? 0,
      suffix: '%',
      danger: (overview?.successRate ?? 0) < 90,
    },
    {
      label: '平均耗时',
      value: overview?.averageCostMs ?? 0,
      suffix: 'ms',
      danger: false,
    },
    {
      label: '失败次数',
      value: overview?.failed ?? 0,
      suffix: '次',
      danger: (overview?.failed ?? 0) > 0,
    },
    {
      label: '在线实例',
      value: overview?.onlineInstances ?? 0,
      suffix: '个',
      danger: false,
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
  return intervalSeconds ? `每 ${intervalSeconds}s` : '-';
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
          <div class="text-foreground text-base font-medium">运行概览</div>
          <div class="text-muted-foreground mt-0.5 text-xs">
            统计窗口内调度任务的执行情况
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
        </Card>
      </div>

      <Alert
        v-if="failed"
        type="error"
        show-icon
        message="概览加载失败，请稍后重试"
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
          窗口内尚无执行记录，可在「任务」页手动触发验证；下方仍展示已调度触发器。
        </div>
        <div class="grid min-h-0 flex-1 grid-cols-1 gap-4 lg:grid-cols-2">
          <Card
            size="small"
            title="失败 Top5"
            class="flex min-h-0 flex-col"
            :classes="{ body: 'flex min-h-0 flex-1 flex-col overflow-y-auto' }"
          >
            <template #extra>
              <span class="text-muted-foreground text-xs">按失败次数排序</span>
            </template>
            <div
              v-if="!data?.failureTop.length"
              class="flex flex-1 items-center justify-center"
            >
              <Empty :image-size="60" description="窗口内无失败记录" />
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
                    {{ item.failures }} 次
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
            title="即将触发 Top5"
            class="flex min-h-0 flex-col"
            :classes="{ body: 'flex min-h-0 flex-1 flex-col overflow-y-auto' }"
          >
            <template #extra>
              <span class="text-muted-foreground text-xs"
                >调度器下次触发时间</span
              >
            </template>
            <div
              v-if="!data?.upcoming.length"
              class="flex flex-1 items-center justify-center"
            >
              <Empty :image-size="60" description="暂无已调度的触发器" />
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
