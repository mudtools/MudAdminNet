<script setup lang="ts">
import type { AiKnowledgeCatalogDocument } from '@mud/contracts/ai';

import { computed } from 'vue';
import { useRoute, useRouter } from 'vue-router';

import { runtime } from '@/runtime';
import { useAccessStore } from '@/stores';
import { AiKnowledgeBrowser } from '@mud/ai/views';
import { aiKnowledgeContentPath, createAiKnowledgeApi } from '@mud/core/ai';
import { Page } from '@mud/ui/business';

/**
 * 业务端「AI 知识库」只读浏览（docs/ai-knowledge-remediation-and-completion-plan.md §6.2）。
 * 目录/详情走 `ai:knowledge:apply` + QueryBit；原文下载额外要求 `ai:knowledge:read` + ReadBit。
 *
 * 与 AI 对话的连通：
 * - 支持 `?knowledgeId=&documentId=` 深链（对话引用「查看知识库」回跳），定位到目标库与文档；
 * - 详情头部提供「去 AI 对话」入口；真正的库内问答（scope 固定为当前库）留待 P1 后端能力。
 */
const api = createAiKnowledgeApi(runtime.http);
const accessStore = useAccessStore();
const route = useRoute();
const router = useRouter();

const canApply = computed(() =>
  accessStore.accessCodes.includes('ai:knowledge:apply'),
);
const canRead = computed(() =>
  accessStore.accessCodes.includes('ai:knowledge:read'),
);
const canAsk = computed(() => accessStore.accessCodes.includes('ai:chat:use'));

function queryValue(value: unknown) {
  return Array.isArray(value) ? value[0] : (value as string | undefined);
}

const focusKnowledgeId = computed(() => queryValue(route.query.knowledgeId));
const focusDocumentId = computed(() => queryValue(route.query.documentId));

function openChat() {
  void router.push('/ai');
}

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
      :focus-document-id="focusDocumentId"
      :focus-knowledge-id="focusKnowledgeId"
      :open-chat="canAsk ? openChat : undefined"
    />
  </Page>
</template>
