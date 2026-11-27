<script setup lang="ts">
import type { AiUsageItem, AiUsageOverview } from '@/api/ai/usage/model';

import { computed, h, onMounted, ref } from 'vue';

import { aiUsageOverview } from '@/api/ai/usage';
import { Page } from '@/components';
import { ReloadOutlined } from '@antdv-next/icons';
import { Button, Segmented, Spin, Table, Tag } from 'antdv-next';

/** 统计窗口（天）：后端夹在 [1, 90] */
const days = ref(7);
const loading = ref(false);
const overview = ref<AiUsageOverview>();

const columns = [
  { dataIndex: 'modelKey', key: 'modelKey', title: '模型' },
  { dataIndex: 'calls', key: 'calls', title: '调用', width: 90 },
  { dataIndex: 'failures', key: 'failures', title: '失败', width: 90 },
  { key: 'successRate', title: '成功率', width: 110 },
  { key: 'tokens', title: 'Token（入 / 出）', width: 170 },
  {
    dataIndex: 'avgDurationMs',
    key: 'avgDurationMs',
    title: '平均耗时',
    width: 120,
  },
];

const rows = computed<AiUsageItem[]>(() => overview.value?.items ?? []);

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
    <Spin :spinning="loading" :delay="200" size="large">
      <div class="flex h-full flex-col gap-3">
        <div
          class="bg-card flex flex-wrap items-center justify-between gap-3 rounded-lg p-4"
        >
          <div>
            <div class="text-[16px] font-medium">AI 用量分析</div>
            <div class="text-muted-foreground mt-1 text-xs">
              只统计已落库的对话调用（配置错误 / 配额拒绝不计入）
            </div>
          </div>
          <div class="flex items-center gap-3">
            <Segmented
              :options="[
                { label: '近 7 天', value: 7 },
                { label: '近 30 天', value: 30 },
                { label: '近 90 天', value: 90 },
              ]"
              :value="days"
              @change="handleDaysChange"
            />
            <Button :icon="h(ReloadOutlined)" @click="load">刷新</Button>
          </div>
        </div>

        <div class="grid grid-cols-2 gap-3 md:grid-cols-3 xl:grid-cols-6">
          <div class="bg-card rounded-lg p-4">
            <div class="text-muted-foreground text-xs">调用次数</div>
            <div class="mt-1 text-[20px] font-medium">
              {{ overview?.totalCalls ?? 0 }}
            </div>
          </div>
          <div class="bg-card rounded-lg p-4">
            <div class="text-muted-foreground text-xs">成功率</div>
            <div class="mt-1 text-[20px] font-medium">
              {{ percent(overview?.successRate ?? 0) }}
            </div>
          </div>
          <div class="bg-card rounded-lg p-4">
            <div class="text-muted-foreground text-xs">失败次数</div>
            <div class="mt-1 text-[20px] font-medium">
              {{ overview?.failures ?? 0 }}
            </div>
          </div>
          <div class="bg-card rounded-lg p-4">
            <div class="text-muted-foreground text-xs">降级次数</div>
            <div class="mt-1 text-[20px] font-medium">
              {{ overview?.degradedCalls ?? 0 }}
            </div>
          </div>
          <div class="bg-card rounded-lg p-4">
            <div class="text-muted-foreground text-xs">Token（入 / 出）</div>
            <div class="mt-1 text-[20px] font-medium">
              {{ overview?.inputTokens ?? 0 }} /
              {{ overview?.outputTokens ?? 0 }}
            </div>
          </div>
          <div class="bg-card rounded-lg p-4">
            <div class="text-muted-foreground text-xs">平均耗时</div>
            <div class="mt-1 text-[20px] font-medium">
              {{ overview?.avgDurationMs ?? 0 }} ms
            </div>
          </div>
        </div>

        <div
          class="bg-card flex flex-1 flex-col gap-3 overflow-hidden rounded-lg p-4"
        >
          <div class="text-[15px] font-medium">按模型汇总</div>
          <Table
            :columns="columns"
            :data-source="rows"
            :pagination="false"
            row-key="modelKey"
            bordered
            size="small"
          >
            <template #bodyCell="{ column, record }">
              <template v-if="column.key === 'modelKey'">
                <div>{{ record.modelName || record.modelKey }}</div>
                <div class="text-muted-foreground text-xs">
                  {{ record.modelKey }}
                </div>
              </template>
              <template v-else-if="column.key === 'failures'">
                <Tag :color="record.failures > 0 ? 'red' : 'green'">{{
                  record.failures
                }}</Tag>
              </template>
              <template v-else-if="column.key === 'successRate'">
                {{ percent(itemRate(record)) }}
              </template>
              <template v-else-if="column.key === 'tokens'">
                {{ record.inputTokens }} / {{ record.outputTokens }}
              </template>
              <template v-else-if="column.key === 'avgDurationMs'">
                {{ record.avgDurationMs }} ms
              </template>
            </template>
          </Table>
          <div
            v-if="rows.length === 0 && !loading"
            class="text-muted-foreground py-10 text-center text-sm"
          >
            所选窗口内没有调用记录
          </div>
        </div>
      </div>
    </Spin>
  </Page>
</template>
