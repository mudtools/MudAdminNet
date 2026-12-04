<script setup lang="ts">
import type { DocumentItem, DocumentPolicy } from '@mud/contracts/document';

import { computed, onMounted, ref } from 'vue';
import { useRoute } from 'vue-router';

import {
  Button,
  Cell,
  CellGroup,
  Dialog,
  Empty,
  showToast,
  Tag,
} from '@/adapters/mobile-ui';
import { useDocumentApi } from '@/api/documents';
import ErrorState from '@/components/ErrorState.vue';
import PageHeader from '@/components/PageHeader.vue';
import { resolveShareBaseUrl } from '@/config';
import { errorMessage } from '@/utils/errors';
import { formatDateTime } from '@/utils/format';
import { buildShareUrl } from '@mud/documents/share';
import { documentStatusTag, formatFileSize } from '@mud/foundation/document';

import VantPreview from './components/vant-preview.vue';

const route = useRoute();
const api = useDocumentApi();

const item = ref<DocumentItem>();
const policy = ref<DocumentPolicy>();
const loading = ref(false);
const error = ref('');
const previewShow = ref(false);
const busy = ref(false);

const id = computed(() => String(route.params.id ?? ''));

const actions = computed(() => item.value?.allowedActions ?? []);
const can = (action: string) => actions.value.includes(action as never);

const status = computed(() =>
  item.value ? documentStatusTag(item.value.status) : undefined,
);

function formatTime(value?: null | string) {
  return value ? formatDateTime(value) : '-';
}

async function load() {
  loading.value = true;
  error.value = '';
  try {
    const [detail, currentPolicy] = await Promise.all([
      api.documentDetail(id.value),
      api.documentPolicy().catch(() => undefined),
    ]);
    item.value = detail;
    policy.value = currentPolicy;
  } catch (caught) {
    error.value = errorMessage(caught);
  } finally {
    loading.value = false;
  }
}

function openPreview() {
  previewShow.value = true;
}

function saveBlob(blob: Blob, name: string) {
  const url = URL.createObjectURL(blob);
  const anchor = document.createElement('a');
  anchor.href = url;
  anchor.download = name;
  anchor.click();
  URL.revokeObjectURL(url);
}

async function download() {
  if (!item.value || busy.value) return;
  busy.value = true;
  try {
    const blob = await api.documentDownload(item.value.id);
    saveBlob(blob, item.value.name);
  } catch (caught) {
    showToast({ message: errorMessage(caught), type: 'fail' });
  } finally {
    busy.value = false;
  }
}

async function toggleFavorite() {
  if (!item.value) return;
  try {
    if (item.value.favorite) {
      await api.documentFavoriteRemove(item.value.id);
      item.value.favorite = false;
      showToast({ message: '已取消收藏' });
    } else {
      await api.documentFavoriteAdd(item.value.id);
      item.value.favorite = true;
      showToast({ message: '已加入收藏' });
    }
  } catch (caught) {
    showToast({ message: errorMessage(caught), type: 'fail' });
  }
}

async function share() {
  if (!item.value || busy.value) return;
  busy.value = true;
  try {
    const days = policy.value?.shareDefaultExpireDays ?? 7;
    const created = await api.documentShareCreate({
      documentId: item.value.id,
      expireTime: new Date(
        Date.now() + days * 24 * 60 * 60 * 1000,
      ).toISOString(),
    });
    // 分享落地页必须指向 Web 端（H5）；原生包按 API 域名推导或显式注入完整 HTTPS 地址
    const base = resolveShareBaseUrl(import.meta.env, import.meta.env.MODE);
    const absoluteBase = /^https?:\/\//i.test(base)
      ? base
      : `${window.location.origin}${base}`;
    const link = buildShareUrl(absoluteBase, created.shareCode);
    await Dialog.alert({
      confirmButtonText: '复制链接',
      message: `链接 ${days} 天内有效：\n${link}`,
      title: '分享文档',
    });
    await navigator.clipboard.writeText(link);
    showToast({ message: '分享链接已复制' });
  } catch (caught) {
    showToast({ message: errorMessage(caught), type: 'fail' });
  } finally {
    busy.value = false;
  }
}

onMounted(load);
</script>

<template>
  <div class="doc-page">
    <PageHeader back title="文档详情" />
    <ErrorState v-if="error" :message="error" @retry="load" />
    <div v-else-if="loading" class="doc-loading">正在加载文档信息…</div>
    <div v-else-if="item" class="doc-detail">
      <CellGroup inset>
        <Cell title="文档名称" :value="item.name" />
        <Cell title="状态">
          <template #value>
            <Tag
              :color="
                status?.color === 'green'
                  ? 'success'
                  : status?.color === 'gold'
                    ? 'warning'
                    : 'default'
              "
            >
              {{ status?.label }}
            </Tag>
          </template>
        </Cell>
        <Cell title="大小" :value="formatFileSize(item.fileSize)" />
        <Cell title="类型" :value="item.fileSuffix?.toUpperCase() || '未知'" />
        <Cell title="分类" :value="item.categoryName || '未分类'" />
        <Cell title="所有者" :value="item.ownerName || '-'" />
        <Cell title="更新时间" :value="formatTime(item.updateTime)" />
        <Cell
          v-if="item.tags.length"
          title="标签"
          :value="item.tags.map((tag) => tag.name).join('、')"
        />
      </CellGroup>

      <div class="doc-actions">
        <Button v-if="can('view')" block type="primary" @click="openPreview">
          预览
        </Button>
        <Button v-if="can('download')" :loading="busy" block @click="download">
          下载
        </Button>
        <Button v-if="can('share')" :loading="busy" block @click="share">
          分享
        </Button>
        <Button block @click="toggleFavorite">
          {{ item.favorite ? '取消收藏' : '加入收藏' }}
        </Button>
      </div>

      <div v-if="item.knowledgeImports.length" class="doc-section">
        <div class="doc-section-title">知识库索引</div>
        <CellGroup inset>
          <Cell
            v-for="knowledge in item.knowledgeImports"
            :key="knowledge.knowledgeId"
            :label="knowledge.lastError || ''"
            :title="knowledge.knowledgeName"
            :value="knowledge.status"
          />
        </CellGroup>
      </div>
      <div v-else class="doc-empty">
        <Empty description="暂无更多信息" />
      </div>
    </div>

    <VantPreview
      v-if="item"
      v-model:show="previewShow"
      :document-id="item.id"
      :file-name="item.name"
      :file-size="item.fileSize"
      :file-suffix="item.fileSuffix"
    />
  </div>
</template>

<style scoped>
.doc-page {
  display: flex;
  flex-direction: column;
  min-height: 0;
}

.doc-loading {
  padding: 64px 0;
  font-size: 14px;
  color: var(--mud-color-text-secondary);
  text-align: center;
}

.doc-detail {
  flex: 1;
  min-height: 0;
  padding-bottom: 24px;
  overflow: auto;
}

.doc-actions {
  display: grid;
  grid-template-columns: repeat(2, minmax(0, 1fr));
  gap: 12px;
  padding: 16px;
}

.doc-section {
  padding: 0 16px;
  margin-top: 24px;
}

.doc-section-title {
  margin-bottom: 8px;
  font-size: 14px;
  font-weight: 500;
}

.doc-empty {
  margin-top: 32px;
}
</style>
