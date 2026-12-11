<script setup lang="ts">
import type { AiChatCitation } from '@mud/contracts/ai';

import { FileSearchOutlined, FileTextOutlined } from '@antdv-next/icons';
import { Button, Tag } from 'antdv-next';

import HighlightedSnippet from './highlighted-snippet.vue';

defineProps<{
  citations: AiChatCitation[];
}>();

const emit = defineEmits<{
  open: [citation: AiChatCitation];
}>();
</script>

<template>
  <div class="mt-3 w-full">
    <div class="text-muted-foreground mb-1 flex items-center gap-1 text-xs">
      <FileSearchOutlined />
      <span>引用来源 · {{ citations.length }}</span>
    </div>
    <div class="grid gap-2 sm:grid-cols-2">
      <Button
        v-for="citation in citations"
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
            {{
              Number.isFinite(citation.score) ? citation.score.toFixed(4) : '-'
            }}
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
