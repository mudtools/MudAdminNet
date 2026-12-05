<script setup lang="ts">
import type { AiKnowledgeCatalogDocument } from '@mud/contracts/ai';

import { computed } from 'vue';

import { runtime } from '@/runtime';
import { useAccessStore } from '@/stores';
import { AiKnowledgeBrowser } from '@mud/ai/views';
import { aiKnowledgeContentPath, createAiKnowledgeApi } from '@mud/core/ai';
import { Page } from '@mud/ui/business';

/**
 * 业务端「AI 知识库」只读浏览（docs/ai-knowledge-remediation-and-completion-plan.md §6.2）。
 * 目录/详情走 `ai:knowledge:apply` + QueryBit；原文下载额外要求 `ai:knowledge:read` + ReadBit。
 */
const api = createAiKnowledgeApi(runtime.http);
const accessStore = useAccessStore();
const canApply = computed(() =>
  accessStore.accessCodes.includes('ai:knowledge:apply'),
);
const canRead = computed(() =>
  accessStore.accessCodes.includes('ai:knowledge:read'),
);

async function downloadDocument(doc: AiKnowledgeCatalogDocument) {
  const blob = await runtime.http.get<Blob>(
    aiKnowledgeContentPath(doc.knowledgeId, doc.id),
    { isTransformResponse: false, responseType: 'blob' },
  );
  const url = URL.createObjectURL(blob);
  const link = document.createElement('a');
  link.href = url;
  link.download = doc.fileName;
  link.click();
  URL.revokeObjectURL(url);
}
</script>

<template>
  <Page
    auto-content-height
    content-class="flex min-h-0 flex-col"
    description="浏览已授权的知识库与文档，仅支持查看与下载"
    icon="icon-[lucide--book-open-text]"
    title="AI 知识库"
  >
    <AiKnowledgeBrowser
      :api="api"
      :can-browse="canApply"
      :can-download="() => !!canRead"
      :download-document="canRead ? downloadDocument : undefined"
    />
  </Page>
</template>
