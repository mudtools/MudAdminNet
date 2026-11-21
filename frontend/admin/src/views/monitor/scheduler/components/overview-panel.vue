<script setup lang="ts">
import type { JobOverview } from '@/api/monitor/job/model';

import { computed, onMounted, ref, watch } from 'vue';

import { jobOverview } from '@/api/monitor/job';
import { Card, Empty, Segmented, Spin, Tag } from 'antdv-next';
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

const isEmpty = computed(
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
  <Spin :spinning="loading" size="large">
    <div class="flex flex-col gap-3">
      <div class="flex items-center justify-between">
        <div class="text-[16px] font-medium">运行概览</div>
        <Segmented v-model:value="hours" :options="hoursOptions" />
      </div>

      <div class="grid grid-cols-2 gap-3 md:grid-cols-5">
        <Card v-for="metric of metrics" :key="metric.label" size="small">
          <div class="text-muted-foreground text-xs">{{ metric.label }}</div>
          <div
            class="mt-1 text-2xl font-semibold tabular-nums"
            :class="metric.danger ? 'text-red-500' : ''"
          >
            {{ metric.value }}
            <span class="text-muted-foreground text-xs font-normal">
              {{ metric.suffix }}
            </span>
          </div>
        </Card>
      </div>

      <div v-if="failed" class="text-sm text-red-500">
        概览加载失败，请稍后重试
      </div>

      <div v-else-if="isEmpty" class="py-10">
        <Empty description="尚未产生执行记录，可在「任务」页手动触发验证" />
      </div>

      <div v-else class="grid grid-cols-1 gap-3 lg:grid-cols-2">
        <Card size="small" title="失败 Top5">
          <template #extra>
            <span class="text-muted-foreground text-xs">
              窗口内失败次数最多的任务
            </span>
          </template>
          <Empty
            v-if="!data?.failureTop.length"
            :image-size="60"
            description="窗口内无失败记录"
          />
          <ul v-else class="flex flex-col gap-2">
            <li
              v-for="item of data.failureTop"
              :key="`${item.jobGroup}-${item.jobName}`"
              class="hover:bg-accent flex cursor-pointer items-center justify-between rounded px-2 py-1"
              @click="emit('filterJob', item.jobName)"
            >
              <div class="flex items-center gap-2">
                <span class="font-medium">{{ item.jobName }}</span>
                <Tag>{{ item.jobGroup }}</Tag>
              </div>
              <div class="flex items-center gap-3 text-sm">
                <span class="text-red-500">{{ item.failures }} 次</span>
                <span class="text-muted-foreground">
                  {{ formatTime(item.lastFailureAt) }}
                </span>
              </div>
            </li>
          </ul>
        </Card>

        <Card size="small" title="即将触发 Top5">
          <template #extra>
            <span class="text-muted-foreground text-xs">
              来自调度器下次触发时间
            </span>
          </template>
          <Empty
            v-if="!data?.upcoming.length"
            :image-size="60"
            description="暂无已调度的触发器"
          />
          <ul v-else class="flex flex-col gap-2">
            <li
              v-for="item of data.upcoming"
              :key="`${item.jobGroup}-${item.jobName}`"
              class="flex items-center justify-between px-2 py-1"
            >
              <div class="flex items-center gap-2">
                <span class="font-medium">{{ item.jobName }}</span>
                <Tag>{{ item.jobGroup }}</Tag>
              </div>
              <div class="flex items-center gap-3 text-sm">
                <code class="text-muted-foreground">
                  {{ formatPlan(item.cron, item.intervalSeconds) }}
                </code>
                <span>{{ formatTime(item.nextFireTime) }}</span>
              </div>
            </li>
          </ul>
        </Card>
      </div>
    </div>
  </Spin>
</template>
