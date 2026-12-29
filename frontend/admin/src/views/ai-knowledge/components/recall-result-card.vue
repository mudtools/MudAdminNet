<script setup lang="ts">
import type { AiKnowledgePreviewItem } from '@/api/ai/knowledge/model';

import { computed } from 'vue';

import { HighlightedSnippet } from '@mud/ai/views';
import { useMudI18n } from '@mud/ui/locales';
import { Tag } from 'antdv-next';

defineOptions({ name: 'AiKnowledgeRecallResultCard' });

const props = defineProps<{
  canRead: boolean;
  item: AiKnowledgePreviewItem;
  showKnowledgeName: boolean;
}>();

const emit = defineEmits<{ pick: [item: AiKnowledgePreviewItem] }>();

const { t } = useMudI18n();

/** 结果卡片外观：无原文查看权限时去掉手型与悬停反馈，避免"点了没反应"的误解。 */
const cardClass = computed(() => [
  'bg-muted/40 rounded-lg px-3 py-2 transition-colors',
  props.canRead ? 'hover:bg-muted cursor-pointer' : 'cursor-default',
]);
</script>

<template>
  <div :class="cardClass" @click="emit('pick', item)">
    <div class="flex items-center justify-between gap-2">
      <span class="min-w-0">
        <span
          v-if="showKnowledgeName && item.knowledgeName"
          class="text-muted-foreground block truncate text-xs"
        >
          {{ item.knowledgeName }}
        </span>
        <span
          v-if="item.documentCode"
          class="text-muted-foreground block truncate font-mono text-xs"
        >
          {{ item.documentCode }}
        </span>
        <span class="block truncate text-sm font-medium">
          {{ item.fileName }}
        </span>
      </span>
      <Tag color="blue">{{ item.score.toFixed(3) }}</Tag>
    </div>
    <div
      class="text-muted-foreground mt-1 line-clamp-3 text-xs whitespace-pre-wrap"
    >
      <HighlightedSnippet :ranges="item.highlightRanges" :text="item.snippet" />
    </div>
    <div
      v-if="item.similarityBreakdown"
      class="text-muted-foreground mt-1 flex flex-wrap gap-x-3 text-xs"
    >
      <span>
        {{ t('pages.ai.knowledge.similarityTerm') }}
        {{ item.similarityBreakdown.term.toFixed(3) }}
      </span>
      <span>
        {{ t('pages.ai.knowledge.similarityVector') }}
        {{ item.similarityBreakdown.vector.toFixed(3) }}
      </span>
      <span>
        {{ t('pages.ai.knowledge.similarityHybrid') }}
        {{ item.similarityBreakdown.hybrid.toFixed(3) }}
      </span>
    </div>
    <div
      v-if="item.heading || item.endPosition > item.startPosition || item.page"
      class="text-muted-foreground mt-1 flex flex-wrap gap-x-3 text-xs"
    >
      <span v-if="item.heading">
        {{ t('pages.ai.knowledge.headingLabel') }}{{ item.heading }}
      </span>
      <span v-if="item.endPosition > item.startPosition">
        {{
          t('pages.ai.knowledge.positionLabel', {
            end: item.endPosition,
            start: item.startPosition,
          })
        }}
      </span>
      <span v-if="item.page">
        {{ t('pages.ai.knowledge.pageLabel', { page: item.page }) }}
      </span>
    </div>
  </div>
</template>
