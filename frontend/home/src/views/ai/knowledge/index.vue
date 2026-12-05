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
 * - 目录/详情携带已发布智能体摘要，详情头部「用 AI 提问」直接带 `agentId` 进入对应智能体会话。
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

/** 直达已绑定当前知识库的智能体：对话页按 `agentId` 预选，避免用户再次挑选 */
function openChat(agentId: number | string) {
  void router.push({ path: '/ai', query: { agentId: String(agentId) } });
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
