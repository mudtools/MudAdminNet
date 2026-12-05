<script setup lang="ts">
import type { AiUsageItem, AiUsageOverview } from '@/api/ai/usage/model';
import type { VxeGridInstance } from 'vxe-table';

import { computed, h, onMounted, ref, useTemplateRef } from 'vue';

import { aiUsageOverview } from '@/api/ai/usage';
import { Page } from '@/components';
import { withDefaultVxeGridOptions } from '@/components/vxe-table';
import { ReloadOutlined } from '@antdv-next/icons';
import { IconifyIcon } from '@mud/ui/icons';
import { Button, Segmented, Spin, Tag } from 'antdv-next';
import { VxeGrid } from 'vxe-table';

import { columns } from './data';

/** 统计窗口（天）：后端夹在 [1, 90] */
const days = ref(7);
const loading = ref(false);
const overview = ref<AiUsageOverview>();

const rows = computed<AiUsageItem[]>(() => overview.value?.items ?? []);

const tableRef = useTemplateRef<VxeGridInstance<AiUsageItem>>('tableRef');

const gridOptions = withDefaultVxeGridOptions<AiUsageItem>({
  columns,
  height: 'auto',
  keepSource: true,
  // 汇总表不分页，禁用全局分页条
  pagerConfig: { enabled: false },
  // 数据由 load() 手动灌入，关闭全局 proxyConfig.autoLoad 的代理查询
  proxyConfig: { autoLoad: false },
  rowConfig: { keyField: 'modelKey' },
  id: 'ai-usage-index',
});

/** 成功率：后端给 0~1 的比例，这里转百分比（整体与单模型同一口径） */
function percent(value: number) {
  return `${(value * 100).toFixed(1)}%`;
}

function itemRate(row: AiUsageItem) {
  return row.calls === 0 ? 0 : (row.calls - row.failures) / row.calls;
}

async function load() {
  loading.value = true;
  try {
    overview.value = await aiUsageOverview(days.value);
    await tableRef.value?.loadData(rows.value);
  } finally {
    loading.value = false;
  }
}

/** 显式用事件值再请求：不依赖 v-model 与 @change 的触发顺序 */
async function handleDaysChange(value: number | string) {
  days.value = Number(value);
  await load();
}

onMounted(load);
</script>

<template>
  <Page :auto-content-height="true">
    <Spin
      :styles="{ root: { height: '100%' }, container: { height: '100%' } }"
      :delay="200"
      size="large"
      :spinning="loading"
    >
      <div class="flex h-full flex-col gap-3">
        <div
          class="bg-card flex flex-wrap items-center justify-between gap-3 rounded-lg p-4"
        >
          <div class="flex items-center gap-3">
            <div
              class="bg-primary/10 text-primary flex size-10 shrink-0 items-center justify-center rounded-lg"
            >
              <IconifyIcon class="size-5" icon="lucide:chart-column" />
            </div>
            <div>
              <div class="text-[16px] font-medium">
                {{ $t('pages.ai.usage.title') }}
              </div>
              <div class="text-muted-foreground mt-1 text-xs">
                {{ $t('pages.ai.usage.subtitle') }}
              </div>
            </div>
          </div>
          <div class="flex items-center gap-3">
            <Segmented
              :options="[
                { label: $t('pages.ai.usage.last7Days'), value: 7 },
                { label: $t('pages.ai.usage.last30Days'), value: 30 },
                { label: $t('pages.ai.usage.last90Days'), value: 90 },
              ]"
              :value="days"
              @change="handleDaysChange"
            />
            <Button :icon="h(ReloadOutlined)" @click="load">
              {{ $t('pages.common.refresh') }}
            </Button>
          </div>
        </div>

        <div class="grid grid-cols-2 gap-3 md:grid-cols-3 xl:grid-cols-6">
          <div class="bg-card rounded-lg p-4">
            <div class="flex items-center gap-2">
              <IconifyIcon class="text-primary size-4" icon="lucide:send" />
              <div class="text-muted-foreground text-xs">
                {{ $t('pages.ai.usage.totalCalls') }}
              </div>
            </div>
            <div class="mt-1 text-[20px] font-medium">
              {{ overview?.totalCalls ?? 0 }}
            </div>
          </div>
          <div class="bg-card rounded-lg p-4">
            <div class="flex items-center gap-2">
              <IconifyIcon
                class="size-4 text-green-500"
                icon="lucide:circle-check"
              />
              <div class="text-muted-foreground text-xs">
                {{ $t('pages.ai.usage.successRate') }}
              </div>
            </div>
            <div class="mt-1 text-[20px] font-medium">
              {{ percent(overview?.successRate ?? 0) }}
            </div>
          </div>
          <div class="bg-card rounded-lg p-4">
            <div class="flex items-center gap-2">
              <IconifyIcon class="size-4 text-red-500" icon="lucide:circle-x" />
              <div class="text-muted-foreground text-xs">
                {{ $t('pages.ai.usage.failureCount') }}
              </div>
            </div>
            <div class="mt-1 text-[20px] font-medium">
              {{ overview?.failures ?? 0 }}
            </div>
          </div>
          <div class="bg-card rounded-lg p-4">
            <div class="flex items-center gap-2">
              <IconifyIcon
                class="size-4 text-orange-500"
                icon="lucide:trending-down"
              />
              <div class="text-muted-foreground text-xs">
                {{ $t('pages.ai.usage.degradedCalls') }}
              </div>
            </div>
            <div class="mt-1 text-[20px] font-medium">
              {{ overview?.degradedCalls ?? 0 }}
            </div>
          </div>
          <div class="bg-card rounded-lg p-4">
            <div class="flex items-center gap-2">
              <IconifyIcon class="size-4 text-amber-500" icon="lucide:coins" />
              <div class="text-muted-foreground text-xs">
                {{ $t('pages.ai.usage.tokens') }}
              </div>
            </div>
            <div class="mt-1 text-[20px] font-medium">
              {{ overview?.inputTokens ?? 0 }} /
              {{ overview?.outputTokens ?? 0 }}
            </div>
          </div>
          <div class="bg-card rounded-lg p-4">
            <div class="flex items-center gap-2">
              <IconifyIcon class="size-4 text-sky-500" icon="lucide:timer" />
              <div class="text-muted-foreground text-xs">
                {{ $t('pages.ai.usage.avgDuration') }}
              </div>
            </div>
            <div class="mt-1 text-[20px] font-medium">
              {{ overview?.avgDurationMs ?? 0 }} ms
            </div>
          </div>
        </div>

        <div
          class="bg-card flex min-h-0 flex-1 flex-col overflow-hidden rounded-lg"
        >
          <VxeGrid ref="tableRef" class="pt-0 pb-2" v-bind="gridOptions">
            <template #toolbar-left>
              <div class="text-[16px] font-medium">
                {{ $t('pages.ai.usage.modelSummary') }}
              </div>
            </template>
            <template #model="{ row }">
              <div>{{ row.modelName || row.modelKey }}</div>
              <div class="text-muted-foreground text-xs">
                {{ row.modelKey }}
              </div>
            </template>
            <template #failures="{ row }">
              <Tag :color="row.failures > 0 ? 'red' : 'green'">
                {{ row.failures }}
              </Tag>
            </template>
            <template #successRate="{ row }">
              {{ percent(itemRate(row)) }}
            </template>
            <template #tokens="{ row }">
              {{ row.inputTokens }} / {{ row.outputTokens }}
            </template>
            <template #duration="{ row }">
              {{ row.avgDurationMs }} ms
            </template>
            <template #empty>
              <div class="text-muted-foreground py-10 text-sm">
                {{ $t('pages.ai.usage.empty') }}
              </div>
            </template>
          </VxeGrid>
        </div>
      </div>
    </Spin>
  </Page>
</template>
