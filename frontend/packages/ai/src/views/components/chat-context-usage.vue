<script setup lang="ts">
import type { AiContextUsage } from '@mud/contracts/ai';

import { computed, ref } from 'vue';

import { formatCompactTokens, resolveContextUsageSegments } from '@mud/core/ai';
import { Popover } from 'antdv-next';

const props = defineProps<{
  usage: AiContextUsage;
}>();

const open = ref(false);
const percentText = computed(() => Math.round(props.usage.percent * 100));
const segments = computed(() =>
  resolveContextUsageSegments(props.usage.breakdown, props.usage.budgetTokens),
);
const categoryLabels: Record<string, string> = {
  systemPrompt: '系统提示词',
  knowledge: '知识与记忆',
  tools: '工具及子智能体',
  mcp: '连接器及 MCP',
  skills: '技能',
  messages: '对话消息',
};
</script>

<template>
  <Popover v-model:open="open" placement="topLeft" trigger="click" :width="320">
    <template #content>
      <div class="text-foreground flex flex-col gap-3 py-1">
        <div class="flex items-baseline justify-between">
          <span class="text-sm font-medium">上下文用量</span>
          <span class="text-lg font-semibold">{{ percentText }}%</span>
        </div>
        <div class="text-muted-foreground text-xs">
          已使用 {{ formatCompactTokens(usage.usedTokens) }} /
          {{ formatCompactTokens(usage.budgetTokens) }}
        </div>
        <div class="bg-muted flex h-2 w-full overflow-hidden rounded-full">
          <template v-if="segments.length">
            <span
              v-for="item in segments"
              :key="item.key"
              class="block h-full"
              :style="{
                width: `${item.percent}%`,
                backgroundColor: item.color,
              }"
            />
          </template>
          <span
            v-else
            class="bg-primary block h-full"
            :style="{ width: `${Math.min(100, percentText)}%` }"
          />
        </div>
        <div v-if="segments.length" class="flex flex-col gap-1.5">
          <div
            v-for="item in segments"
            :key="item.key"
            class="flex items-center justify-between text-xs"
          >
            <span class="flex items-center gap-2">
              <span
                class="inline-block h-2 w-2 rounded-full"
                :style="{ backgroundColor: item.color }"
              />
              <span>{{ categoryLabels[item.key] }}</span>
            </span>
            <span class="text-muted-foreground">
              ~{{ formatCompactTokens(item.tokens) }}
            </span>
          </div>
        </div>
        <p v-else class="text-muted-foreground m-0 text-xs">
          完成本轮对话后展示分类明细
        </p>
        <div class="text-muted-foreground flex flex-col gap-1 text-xs">
          <span v-if="usage.compacted">
            历史已压缩，摘要约
            {{ formatCompactTokens(usage.summaryTokens) }} tokens
          </span>
          <span>按本轮拼装估算，不含工具中间返回与图片视觉 token</span>
        </div>
      </div>
    </template>
    <span
      class="flex shrink-0 cursor-pointer items-center gap-1 select-none"
      role="button"
      tabindex="0"
      @keydown.enter.prevent="open = !open"
      @keydown.space.prevent="open = !open"
    >
      <span>上下文 {{ percentText }}%</span>
      <span class="bg-muted inline-block h-1 w-16 overflow-hidden rounded">
        <span
          class="block h-full rounded"
          :class="percentText >= 100 ? 'bg-destructive' : 'bg-primary'"
          :style="{ width: `${Math.min(100, percentText)}%` }"
        />
      </span>
      <span v-if="usage.compacted">已压缩</span>
    </span>
  </Popover>
</template>
