<script setup lang="ts">
import type { AiAgentModelParameters } from '@mud/contracts/ai';
import type { AiChatBubble } from '@mud/core/ai';

import { CloseOutlined } from '@antdv-next/icons';

import { useChatMessageMeta } from './chat-message-meta';

/** 消息详情浮层（FR-5.3）：完整时间、Token、耗时、降级与采样参数 */
const props = defineProps<{
  debugSampling?: boolean;
  effectiveParameters?: AiAgentModelParameters | null;
  item: AiChatBubble;
  resolveModelName?: (modelKey?: null | string) => string;
}>();

const emit = defineEmits<{ close: [] }>();

const meta = useChatMessageMeta(props);
</script>

<template>
  <div
    class="bg-card border-border absolute right-0 z-20 mt-1 w-72 rounded-lg border p-3 text-xs shadow-md"
    role="dialog"
    aria-label="消息详情"
  >
    <div class="text-foreground mb-2 font-medium">消息详情</div>
    <dl class="space-y-1">
      <div v-if="meta.modelLabel.value" class="flex justify-between gap-2">
        <dt class="text-muted-foreground shrink-0">模型</dt>
        <dd class="text-foreground text-right">{{ meta.modelLabel.value }}</dd>
      </div>
      <div
        v-if="item.degradedFrom"
        class="flex justify-between gap-2"
        :title="meta.degradeTooltip.value"
      >
        <dt class="text-muted-foreground shrink-0">降级</dt>
        <dd class="text-destructive text-right">
          {{ meta.degradedFromLabel.value || item.degradedFrom }} →
          {{ meta.modelLabel.value }}
        </dd>
      </div>
      <div v-if="meta.fullTime.value" class="flex justify-between gap-2">
        <dt class="text-muted-foreground shrink-0">时间</dt>
        <dd class="text-foreground text-right">{{ meta.fullTime.value }}</dd>
      </div>
      <div
        v-if="meta.tokenSummary.value.available"
        class="flex justify-between gap-2"
      >
        <dt class="text-muted-foreground shrink-0">输入 Token</dt>
        <dd class="text-foreground text-right">
          {{ meta.tokenSummary.value.input }}
        </dd>
      </div>
      <div
        v-if="meta.tokenSummary.value.available"
        class="flex justify-between gap-2"
      >
        <dt class="text-muted-foreground shrink-0">输出 Token</dt>
        <dd class="text-foreground text-right">
          {{ meta.tokenSummary.value.output }}
        </dd>
      </div>
      <div
        v-if="meta.tokenSummary.value.total !== '—'"
        class="flex justify-between gap-2"
      >
        <dt class="text-muted-foreground shrink-0">总 Token</dt>
        <dd class="text-foreground text-right">
          {{ meta.tokenSummary.value.total }}
        </dd>
      </div>
      <div
        v-if="meta.durationText.value !== '—'"
        class="flex justify-between gap-2"
      >
        <dt class="text-muted-foreground shrink-0">耗时</dt>
        <dd class="text-foreground text-right">
          {{ meta.durationText.value }}
        </dd>
      </div>
      <template v-if="debugSampling && meta.parameterRows.value.length">
        <div class="border-border my-1 border-t"></div>
        <div
          v-for="row of meta.parameterRows.value"
          :key="row.key"
          class="flex justify-between gap-2"
        >
          <dt class="text-muted-foreground shrink-0">{{ row.label }}</dt>
          <dd class="text-foreground text-right">{{ row.value }}</dd>
        </div>
      </template>
    </dl>
    <div class="mt-2 flex justify-end">
      <button
        class="border-border text-foreground flex items-center gap-1 rounded border px-3 py-1"
        type="button"
        @click="emit('close')"
      >
        <CloseOutlined />
        关闭
      </button>
    </div>
  </div>
</template>
