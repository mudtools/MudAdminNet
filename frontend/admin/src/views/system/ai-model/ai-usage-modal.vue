<script setup lang="ts">
import type { AiUsageItem, AiUsageOverview } from '@/api/system/ai-model/model';

import { computed, ref } from 'vue';

import { aiUsageOverview } from '@/api/system/ai-model';
import { useVbenModal } from '@/components';
import { Segmented, Spin, Table, Tag } from 'antdv-next';

/** 统计窗口（天）：后端夹在 [1, 90]，这里给 7/30/90 三档 */
const days = ref(7);
const loading = ref(false);
const data = ref<AiUsageOverview>();

const columns = [
  { key: 'modelKey', title: '模型', dataIndex: 'modelKey' },
  { key: 'calls', title: '调用', dataIndex: 'calls', width: 90 },
  { key: 'failures', title: '失败', dataIndex: 'failures', width: 90 },
  { key: 'successRate', title: '成功率', width: 110 },
  { key: 'tokens', title: 'Token（入/出）', width: 170 },
  {
    key: 'avgDurationMs',
    title: '平均耗时',
    dataIndex: 'avgDurationMs',
    width: 120,
  },
];

const rows = computed<AiUsageItem[]>(() => data.value?.items ?? []);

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
    data.value = await aiUsageOverview(days.value);
  } finally {
    loading.value = false;
  }
}

/** 显式用事件值再请求：不依赖 v-model 与 @change 的触发顺序 */
async function handleDaysChange(value: number | string) {
  days.value = Number(value);
  await load();
}

const [BasicModal] = useVbenModal({
  footer: false,
  fullscreenButton: false,
  onOpenChange: async (isOpen) => {
    if (!isOpen) {
      return null;
    }
    await load();
    return null;
  },
});
</script>

<template>
  <BasicModal title="AI 用量统计" :width="920">
    <Spin :spinning="loading" size="large">
      <div class="flex flex-col gap-4">
        <div class="flex flex-wrap items-center justify-between gap-3">
          <Segmented
            :options="[
              { label: '近 7 天', value: 7 },
              { label: '近 30 天', value: 30 },
              { label: '近 90 天', value: 90 },
            ]"
            :value="days"
            @change="handleDaysChange"
          />
          <span class="text-muted-foreground text-xs">
            只统计已落库的对话调用（配置错误/配额拒绝不计入）
          </span>
        </div>

        <div class="grid grid-cols-2 gap-3 md:grid-cols-5">
          <div class="bg-muted/40 rounded-lg p-3">
            <div class="text-muted-foreground text-xs">调用次数</div>
            <div class="text-[18px] font-medium">
              {{ data?.totalCalls ?? 0 }}
            </div>
          </div>
          <div class="bg-muted/40 rounded-lg p-3">
            <div class="text-muted-foreground text-xs">成功率</div>
            <div class="text-[18px] font-medium">
              {{ percent(data?.successRate ?? 0) }}
            </div>
          </div>
          <div class="bg-muted/40 rounded-lg p-3">
            <div class="text-muted-foreground text-xs">失败次数</div>
            <div class="text-[18px] font-medium">{{ data?.failures ?? 0 }}</div>
          </div>
          <div class="bg-muted/40 rounded-lg p-3">
            <div class="text-muted-foreground text-xs">降级次数</div>
            <div class="text-[18px] font-medium">
              {{ data?.degradedCalls ?? 0 }}
            </div>
          </div>
          <div class="bg-muted/40 rounded-lg p-3">
            <div class="text-muted-foreground text-xs">平均耗时</div>
            <div class="text-[18px] font-medium">
              {{ data?.avgDurationMs ?? 0 }} ms
            </div>
          </div>
        </div>

        <Table
          :columns="columns"
          :data-source="rows"
          :pagination="false"
          :row-key="(row: AiUsageItem) => row.modelKey"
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
              <Tag :color="record.failures > 0 ? 'red' : 'green'">
                {{ record.failures }}
              </Tag>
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
          v-if="rows.length === 0"
          class="text-muted-foreground text-center text-sm"
        >
          该窗口内没有调用记录
        </div>
      </div>
    </Spin>
  </BasicModal>
</template>
