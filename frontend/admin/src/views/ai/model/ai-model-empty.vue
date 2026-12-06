<script setup lang="ts">
import type { AiModelType } from '@/api/ai/model/model';

import { h } from 'vue';

import { PlusOutlined } from '@antdv-next/icons';
import { Button } from 'antdv-next';

defineOptions({ name: 'AiModelEmpty' });

defineProps<{
  /** 本次查询是否带筛选条件：区分"从未配置"与"筛选无结果" */
  filtersActive: boolean;
  /** 总记录数 */
  totalCount: number;
}>();

const emit = defineEmits<{
  preset: [presetKey: string, presetType: AiModelType];
}>();
</script>

<template>
  <div
    v-if="totalCount === 0 && !filtersActive"
    class="flex flex-col items-center gap-2 py-10"
  >
    <div class="text-[15px] font-medium">
      {{ $t('pages.ai.model.emptyTitle') }}
    </div>
    <div
      class="text-muted-foreground max-w-[520px] text-center text-sm leading-6"
    >
      {{ $t('pages.ai.model.emptyDescription') }}
    </div>
    <div class="mt-2 flex flex-wrap items-center justify-center gap-2">
      <Button
        v-access:code="['ai:model:add']"
        :icon="h(PlusOutlined)"
        type="primary"
        @click="emit('preset', 'deepseek', 'Chat')"
      >
        {{ $t('pages.ai.model.connectChatModel') }}
      </Button>
      <Button
        v-access:code="['ai:model:add']"
        :icon="h(PlusOutlined)"
        @click="emit('preset', 'qwen', 'Embedding')"
      >
        {{ $t('pages.ai.model.connectEmbeddingModel') }}
      </Button>
      <Button
        v-access:code="['ai:model:add']"
        :icon="h(PlusOutlined)"
        @click="emit('preset', 'siliconflow', 'Rerank')"
      >
        {{ $t('pages.ai.model.connectRerankModel') }}
      </Button>
    </div>
    <div class="text-muted-foreground max-w-[560px] text-center text-xs">
      {{ $t('pages.ai.model.emptyKnowledgeHint') }}
    </div>
  </div>
  <div v-else class="text-muted-foreground py-10 text-sm">
    {{ $t('pages.ai.model.noMatch') }}
  </div>
</template>
