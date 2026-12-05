<script setup lang="ts">
import type { AiKnowledgeCatalogDocument } from '@mud/contracts/ai';

import { computed } from 'vue';
import { useRoute } from 'vue-router';

import { runtime } from '@/runtime';
import { useAccessStore } from '@/stores';
import { AiKnowledgeBrowser } from '@mud/ai/views';
import { aiKnowledgeContentPath, createAiKnowledgeApi } from '@mud/core/ai';
import { Page } from '@mud/ui/business';

import { useBizAiPlatform } from '../platform';

/**
 * 业务端「AI 知识库」只读浏览 + 库内问答（docs/需求说明-06-AI知识库.md）。
 * 目录/详情走 `ai:knowledge:apply` + QueryBit；原文下载额外要求 `ai:knowledge:read` + ReadBit。
 *
 * 与 AI 对话的连通：
 * - 「向本库提问」在页面内打开右侧面板，作用域恒为当前单库，不依赖智能体绑定关系；
 * - 支持 `?knowledgeId=&documentId=` 深链（对话引用「查看知识库」回跳），定位到目标库与文档。
 */
const api = createAiKnowledgeApi(runtime.http);
const accessStore = useAccessStore();
const route = useRoute();
const platform = useBizAiPlatform();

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
    :description="$t('pages.home.extra.ai.knowledge.description')"
    icon="icon-[lucide--book-open-text]"
    :title="$t('pages.home.extra.ai.knowledge.title')"
  >
    <AiKnowledgeBrowser
      :api="api"
      :can-browse="canApply"
      :can-chat="canAsk"
      :can-download="() => !!canRead"
      :chat-platform="platform"
      :download-document="canRead ? downloadDocument : undefined"
      :focus-document-id="focusDocumentId"
      :focus-knowledge-id="focusKnowledgeId"
    />
  </Page>
</template>
