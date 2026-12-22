<script setup lang="ts">
import type { AiChatCitation } from '@mud/contracts/ai';

import { computed } from 'vue';

import { FileSearchOutlined, FileTextOutlined } from '@antdv-next/icons';
import { formatCitationScore } from '@mud/core/ai';
import { Button, Tag } from 'antdv-next';

import HighlightedSnippet from './highlighted-snippet.vue';

const props = defineProps<{
  citations: AiChatCitation[];
}>();

const emit = defineEmits<{
  open: [citation: AiChatCitation];
}>();

/** FR-8.4：空片段（后端已过滤，前端兜底）不渲染来源项 */
const visibleCitations = computed(() =>
  props.citations.filter((item) => item.snippet.trim().length > 0),
);
</script>

<template>
  <div v-if="visibleCitations.length" class="mt-3 w-full">
    <div class="text-muted-foreground mb-1 flex items-center gap-1 text-xs">
      <FileSearchOutlined />
      <span>引用来源 · {{ visibleCitations.length }}</span>
    </div>
    <div class="grid gap-2 sm:grid-cols-2">
      <Button
        v-for="citation in visibleCitations"
        :key="`${citation.knowledgeId}-${citation.documentId}-${citation.chunkId}`"
        class="h-auto! w-full! rounded-md! px-3! py-2! text-left!"
        :title="citation.snippet"
        @click="emit('open', citation)"
      >
        <div class="flex w-full min-w-0 flex-col gap-1">
          <div class="flex items-center gap-2">
            <FileTextOutlined class="text-muted-foreground shrink-0" />
            <Tag class="shrink-0" color="blue">{{
              citation.knowledgeName
            }}</Tag>
            <span class="truncate text-xs font-medium">
              <span v-if="citation.documentCode" class="font-mono">{{
                citation.documentCode
              }}</span>
              <span v-if="citation.documentCode"> · </span>
              {{ citation.fileName }}
            </span>
          </div>
          <div class="text-muted-foreground text-xs">
            片段 {{ citation.chunkNo }} · 原始相关度
            {{ formatCitationScore(citation.score) }}
          </div>
          <div class="line-clamp-2 text-xs break-words whitespace-normal">
            <HighlightedSnippet
              :ranges="citation.highlightRanges"
              :text="citation.snippet"
            />
          </div>
        </div>
      </Button>
    </div>
  </div>
</template>
