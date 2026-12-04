<script setup lang="ts">
import type {
  AiKnowledgeCatalogDetail,
  AiKnowledgeCatalogDocument,
  AiKnowledgeCatalogItem,
} from '@mud/contracts/ai';

import { onMounted, ref } from 'vue';

import {
  Button,
  Cell,
  CellGroup,
  Empty,
  Icon,
  Popup,
  showToast,
  Tag,
} from '@/adapters/mobile-ui';
import PageHeader from '@/components/PageHeader.vue';
import { useRuntime } from '@/utils/inject';
import { aiKnowledgeContentPath, createAiKnowledgeApi } from '@mud/core/ai';

/**
 * APP「AI 知识库」只读浏览（docs/ai-knowledge-remediation-and-completion-plan.md §6.4）。
 * 目录/详情走 `ai:knowledge:apply`；原文下载额外要求 `ai:knowledge:read`，由服务端返回 403 兜底。
 */
const runtime = useRuntime();
const api = createAiKnowledgeApi(runtime.http);

const loading = ref(false);
const items = ref<AiKnowledgeCatalogItem[]>([]);
const popupOpen = ref(false);
const detail = ref<AiKnowledgeCatalogDetail | null>(null);
const documents = ref<AiKnowledgeCatalogDocument[]>([]);
const detailLoading = ref(false);
const downloadingId = ref<null | number | string>(null);

async function load() {
  loading.value = true;
  try {
    items.value = await api.list();
  } catch {
    showToast('知识库加载失败');
  } finally {
    loading.value = false;
  }
}

async function open(item: AiKnowledgeCatalogItem) {
  popupOpen.value = true;
  detailLoading.value = true;
  try {
    const [nextDetail, nextDocuments] = await Promise.all([
      api.detail(item.id),
      api.documents(item.id),
    ]);
    detail.value = nextDetail;
    documents.value = nextDocuments;
  } catch {
    showToast('知识库详情加载失败');
  } finally {
    detailLoading.value = false;
  }
}

async function download(document: AiKnowledgeCatalogDocument) {
  downloadingId.value = document.id;
  try {
    const blob = await runtime.http.get<Blob>(
      aiKnowledgeContentPath(document.knowledgeId, document.id),
      { isTransformResponse: false, responseType: 'blob' },
    );
    const url = URL.createObjectURL(blob);
    const link = window.document.createElement('a');
    link.href = url;
    link.download = document.fileName || '知识文档';
    link.click();
    URL.revokeObjectURL(url);
  } catch {
    showToast('下载失败，请确认已获得原文读取权限');
  } finally {
    downloadingId.value = null;
  }
}

function statusText(status: string) {
  return status === 'Ready' ? '就绪' : status === 'Failed' ? '失败' : '处理中';
}

onMounted(load);
</script>

<template>
  <PageHeader title="AI 知识库" />
  <div class="knowledge-page">
    <Empty v-if="!loading && items.length === 0" description="暂无可用知识库" />
    <CellGroup :border="false">
      <Cell
        v-for="item in items"
        :key="item.id"
        :label="`${item.readyDocumentCount} / ${item.documentCount} 个文档就绪`"
        :title="item.name"
        is-link
        @click="open(item)"
      />
    </CellGroup>
  </div>

  <Popup v-model:show="popupOpen" position="bottom" round style="height: 70%">
    <div class="knowledge-popup">
      <div class="knowledge-popup__header">
        <span>{{ detail?.name || '知识库' }}</span>
        <Icon name="cross" @click="popupOpen = false" />
      </div>
      <div class="knowledge-popup__desc">
        {{ detail?.description || '暂无描述' }}
      </div>
      <Empty
        v-if="!detailLoading && documents.length === 0"
        description="该知识库还没有可用文档"
      />
      <CellGroup :border="false">
        <Cell
          v-for="document in documents"
          :key="document.id"
          :title="document.fileName"
        >
          <template #label>
            <Tag :type="document.status === 'Failed' ? 'danger' : 'primary'">
              {{ statusText(document.status) }}
            </Tag>
            <span class="knowledge-chunk-count">
              {{ document.chunkCount }} 段
            </span>
          </template>
          <template #right-icon>
            <Button
              :loading="downloadingId === document.id"
              size="mini"
              type="primary"
              @click.stop="download(document)"
            >
              下载
            </Button>
          </template>
        </Cell>
      </CellGroup>
    </div>
  </Popup>
</template>

<style scoped>
.knowledge-page {
  min-height: 60vh;
  padding: 12px;
}

.knowledge-popup {
  padding: 16px;
}

.knowledge-popup__header {
  display: flex;
  align-items: center;
  justify-content: space-between;
  font-size: 16px;
  font-weight: 600;
}

.knowledge-chunk-count {
  margin-left: 4px;
}

.knowledge-popup__desc {
  margin: 8px 0 12px;
  font-size: 13px;
  color: var(--van-text-color-2);
}
</style>
