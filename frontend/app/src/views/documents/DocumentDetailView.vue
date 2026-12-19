<script setup lang="ts">
import type { DocumentItem, DocumentPolicy } from '@mud/contracts/document';

import { computed, onBeforeUnmount, ref, watch } from 'vue';
import { useRoute } from 'vue-router';

import { Dialog, Icon, showToast } from '@/adapters/mobile-ui';
import { useDocumentApi } from '@/api/documents';
import MudCard from '@/components/MudCard.vue';
import MudEmptyState from '@/components/MudEmptyState.vue';
import MudErrorState from '@/components/MudErrorState.vue';
import MudPage from '@/components/MudPage.vue';
import MudSectionTitle from '@/components/MudSectionTitle.vue';
import MudSkeleton from '@/components/MudSkeleton.vue';
import { resolveShareBaseUrl } from '@/config';
import { $t as t } from '@/locales';
import {
  dictLabel,
  dictStatusClass,
  findDictOption,
  useDictOptions,
} from '@/utils/dict';
import { errorMessage } from '@/utils/errors';
import { formatDateTime } from '@/utils/format';
import { useAppEventBus, useNetwork } from '@/utils/inject';
import { buildShareUrl } from '@mud/documents/share';
import { DictEnum } from '@mud/foundation';
import { formatFileSize } from '@mud/foundation/document';

import VantPreview from './components/vant-preview.vue';

/**
 * APP 文档详情。
 *
 * 以下三点修复：
 * - 路由参数变化不重载 → `watch(id)` + 请求序号，切换文档时旧响应不会覆盖新文档；
 * - 收藏无防重 → 独立 `favoriteBusy` 标志；
 * - 分享「先建后确认」→ 改为先二次确认再创建分享，创建后复制链接，失败给出可读提示。
 */
const route = useRoute();
const api = useDocumentApi();
const network = useNetwork();
const events = useAppEventBus();

/** `network.online` 是普通 getter（非响应式），模板里要用事件把变化同步成 ref */
const online = ref(network.online);

const item = ref<DocumentItem>();
const statusOptions = useDictOptions(DictEnum.DOCUMENT_STATUS);
const policy = ref<DocumentPolicy>();
const loading = ref(false);
const error = ref('');
const previewShow = ref(false);
const busy = ref(false);
const favoriteBusy = ref(false);
let sequence = 0;

const id = computed(() => String(route.params.id ?? ''));

const actions = computed(() => item.value?.allowedActions ?? []);
const can = (action: string) => actions.value.includes(action as never);

const status = computed(() => ({
  class: dictStatusClass(
    findDictOption(statusOptions.value, item.value?.status)?.listClass,
  ),
  label: dictLabel(statusOptions.value, item.value?.status),
}));

function formatTime(value?: null | string) {
  return value ? formatDateTime(value) : '-';
}

async function load() {
  const current = ++sequence;
  loading.value = true;
  error.value = '';
  try {
    const [detail, currentPolicy] = await Promise.all([
      api.documentDetail(id.value),
      api.documentPolicy().catch(() => undefined),
    ]);
    if (current !== sequence) return;
    item.value = detail;
    policy.value = currentPolicy;
  } catch (caught) {
    if (current !== sequence) return;
    item.value = undefined;
    error.value = errorMessage(caught, network.online);
  } finally {
    if (current === sequence) {
      loading.value = false;
    }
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

/** 复制到剪贴板：原生 WebView 常常没有 Clipboard API，降级到 execCommand */
async function copyToClipboard(text: string) {
  if (navigator.clipboard?.writeText) {
    await navigator.clipboard.writeText(text);
    return;
  }
  const area = document.createElement('textarea');
  area.value = text;
  area.setAttribute('readonly', 'readonly');
  area.style.position = 'fixed';
  area.style.opacity = '0';
  document.body.append(area);
  area.select();
  const copied = document.execCommand('copy');
  area.remove();
  if (!copied) {
    throw new Error(t('pages.app.documents.detail.copyUnsupported'));
  }
}

async function download() {
  if (!item.value || busy.value) return;
  if (!network.online) {
    showToast({
      message: t('pages.app.common.networkOfflineBanner'),
      type: 'fail',
    });
    return;
  }
  busy.value = true;
  try {
    const blob = await api.documentDownload(item.value.id);
    saveBlob(blob, item.value.name);
  } catch (caught) {
    showToast({ message: errorMessage(caught, network.online), type: 'fail' });
  } finally {
    busy.value = false;
  }
}

async function toggleFavorite() {
  if (!item.value || favoriteBusy.value) return;
  favoriteBusy.value = true;
  const target = item.value;
  const next = !target.favorite;
  try {
    if (next) {
      await api.documentFavoriteAdd(target.id);
    } else {
      await api.documentFavoriteRemove(target.id);
    }
    target.favorite = next;
    showToast({
      message: next
        ? t('pages.app.documents.detail.favoriteAdded')
        : t('pages.app.documents.detail.favoriteRemoved'),
    });
  } catch (caught) {
    showToast({ message: errorMessage(caught, network.online), type: 'fail' });
  } finally {
    favoriteBusy.value = false;
  }
}

async function share() {
  if (!item.value || busy.value) return;
  if (!network.online) {
    showToast({
      message: t('pages.app.common.networkOfflineBanner'),
      type: 'fail',
    });
    return;
  }
  const days = policy.value?.shareDefaultExpireDays ?? 7;
  // 先确认再生成分享：避免用户取消后已经产生一条不可撤销的分享记录
  try {
    await Dialog.confirm({
      confirmButtonText: t('pages.app.documents.detail.shareConfirmButton'),
      message: t('pages.app.documents.detail.shareConfirm', { days }),
      title: t('pages.app.documents.detail.shareTitle'),
    });
  } catch {
    // 用户取消：不产生任何分享记录
    return;
  }
  busy.value = true;
  try {
    const created = await api.documentShareCreate({
      documentId: item.value.id,
      expireTime: new Date(
        Date.now() + days * 24 * 60 * 60 * 1000,
      ).toISOString(),
    });
    // 分享落地页只在管理端注册；原生包按 API 域名推导或显式注入完整 HTTPS 地址。
    const base = resolveShareBaseUrl(import.meta.env, import.meta.env.MODE);
    const absoluteBase = /^https?:\/\//i.test(base)
      ? base
      : `${window.location.origin}${base}`;
    const link = buildShareUrl(absoluteBase, created.shareCode);
    try {
      await copyToClipboard(link);
      showToast({ message: t('pages.app.documents.detail.shareLinkCopied') });
    } catch {
      // 复制失败时至少把链接展示出来，用户可长按复制
      await Dialog.alert({
        message: link,
        title: t('pages.app.documents.detail.shareLinkTitle'),
      });
    }
  } catch (caught) {
    showToast({ message: errorMessage(caught, network.online), type: 'fail' });
  } finally {
    busy.value = false;
  }
}

// 同一路由复用组件时（列表 → 详情 A → 返回 → 详情 B）必须按新 id 重新拉取
watch(id, load, { immediate: true });

const removeResume = events.on('app:resume', () => {
  if (error.value) void load();
});
const removeNetwork = events.on('network:change', (value) => {
  online.value = value;
  if (value && error.value) void load();
});
onBeforeUnmount(() => {
  sequence += 1;
  removeResume();
  removeNetwork();
});
</script>

<template>
  <MudPage back :title="t('pages.app.documents.detail.title')">
    <MudErrorState
      v-if="error"
      :message="error"
      :offline="!online"
      @retry="load"
    />
    <div v-else-if="loading && !item" class="doc-state">
      <MudSkeleton :rows="6" variant="detail" />
    </div>
    <div v-else-if="item" class="doc-detail">
      <MudCard
        class="doc-card"
        :title="t('pages.app.documents.detail.basicInfo')"
      >
        <dl class="doc-meta">
          <div class="doc-meta__row">
            <dt>{{ t('pages.app.documents.detail.name') }}</dt>
            <dd>{{ item.name }}</dd>
          </div>
          <div class="doc-meta__row">
            <dt>{{ t('pages.app.documents.detail.status') }}</dt>
            <dd>
              <span class="doc-status" :class="status.class">
                {{ status.label }}
              </span>
            </dd>
          </div>
          <div class="doc-meta__row">
            <dt>{{ t('pages.app.documents.detail.size') }}</dt>
            <dd>{{ formatFileSize(item.fileSize) }}</dd>
          </div>
          <div class="doc-meta__row">
            <dt>{{ t('pages.app.documents.detail.type') }}</dt>
            <dd>
              {{
                item.fileSuffix?.toUpperCase() || t('pages.app.common.unknown')
              }}
            </dd>
          </div>
          <div class="doc-meta__row">
            <dt>{{ t('pages.app.documents.detail.category') }}</dt>
            <dd>
              {{
                item.categoryName ||
                t('pages.app.documents.detail.uncategorized')
              }}
            </dd>
          </div>
          <div class="doc-meta__row">
            <dt>{{ t('pages.app.documents.detail.owner') }}</dt>
            <dd>{{ item.ownerName || '-' }}</dd>
          </div>
          <div class="doc-meta__row">
            <dt>{{ t('pages.app.documents.detail.updateTime') }}</dt>
            <dd>{{ formatTime(item.updateTime) }}</dd>
          </div>
          <div v-if="item.tags.length" class="doc-meta__row">
            <dt>{{ t('pages.app.documents.detail.tags') }}</dt>
            <dd>
              {{
                item.tags
                  .map((tag) => tag.name)
                  .join(t('pages.app.documents.detail.tagSeparator'))
              }}
            </dd>
          </div>
        </dl>
      </MudCard>

      <MudSectionTitle :title="t('pages.app.documents.detail.actions')" />
      <div class="doc-actions">
        <button
          v-if="can('view')"
          class="doc-action is-primary"
          type="button"
          @click="openPreview"
        >
          <Icon name="eye-o" size="18" />
          {{ t('pages.app.documents.detail.preview') }}
        </button>
        <button
          v-if="can('download')"
          class="doc-action"
          :disabled="busy"
          type="button"
          @click="download"
        >
          <Icon name="down" size="18" />
          {{ t('pages.app.documents.detail.download') }}
        </button>
        <button
          v-if="can('share')"
          class="doc-action"
          :disabled="busy"
          type="button"
          @click="share"
        >
          <Icon name="share-o" size="18" />
          {{ t('pages.app.documents.detail.share') }}
        </button>
        <button
          class="doc-action"
          :disabled="favoriteBusy"
          type="button"
          @click="toggleFavorite"
        >
          <Icon :name="item.favorite ? 'star' : 'star-o'" size="18" />
          {{
            item.favorite
              ? t('pages.app.documents.detail.favoriteRemove')
              : t('pages.app.documents.detail.favoriteAdd')
          }}
        </button>
      </div>

      <template v-if="item.knowledgeImports.length">
        <MudSectionTitle
          :title="t('pages.app.documents.detail.knowledgeTitle')"
        />
        <MudCard class="doc-card" :padded="false">
          <ul class="doc-knowledge">
            <li
              v-for="knowledge in item.knowledgeImports"
              :key="knowledge.knowledgeId"
              class="doc-knowledge__item"
            >
              <span class="doc-knowledge__name">{{
                knowledge.knowledgeName
              }}</span>
              <span class="doc-knowledge__status">{{ knowledge.status }}</span>
              <span v-if="knowledge.lastError" class="doc-knowledge__error">
                {{ knowledge.lastError }}
              </span>
            </li>
          </ul>
        </MudCard>
      </template>
      <MudEmptyState
        v-else
        :description="t('pages.app.documents.detail.knowledgeEmptyDescription')"
        icon="cluster-o"
        :title="t('pages.app.documents.detail.knowledgeEmptyTitle')"
      />
    </div>

    <VantPreview
      v-if="item"
      v-model:show="previewShow"
      :document-id="item.id"
      :file-name="item.name"
      :file-size="item.fileSize"
      :file-suffix="item.fileSuffix"
    />
  </MudPage>
</template>

<style scoped>
.doc-state {
  padding: var(--mud-space-4) var(--mud-mobile-page-gutter);
}

.doc-detail {
  padding-bottom: var(--mud-space-6);
}

.doc-card {
  margin: var(--mud-space-3) var(--mud-mobile-page-gutter) 0;
}

.doc-meta {
  display: flex;
  flex-direction: column;
  gap: var(--mud-space-3);
  margin: 0;
}

.doc-meta__row {
  display: flex;
  gap: var(--mud-space-3);
  align-items: baseline;
  justify-content: space-between;
}

.doc-meta__row dt {
  flex-shrink: 0;
  font-size: var(--mud-font-size-sm);
  color: var(--mud-color-text-tertiary);
}

.doc-meta__row dd {
  min-width: 0;
  margin: 0;
  font-size: var(--mud-font-size-medium);
  line-height: var(--mud-line-height-base);
  color: var(--mud-color-text);
  text-align: right;
  overflow-wrap: break-word;
}

.doc-status {
  padding: 2px var(--mud-space-2);
  font-size: var(--mud-font-size-xs);
  border-radius: var(--mud-radius-full);
}

.doc-status.is-success {
  color: var(--mud-color-success-text);
  background: var(--mud-color-success-soft);
}

.doc-status.is-warning {
  color: var(--mud-color-warning-text);
  background: var(--mud-color-warning-soft);
}

.doc-status.is-default {
  color: var(--mud-color-text-tertiary);
  background: var(--mud-color-surface-sunken);
}

.doc-actions {
  display: grid;
  grid-template-columns: repeat(2, minmax(0, 1fr));
  gap: var(--mud-space-3);
  padding: 0 var(--mud-mobile-page-gutter);
}

.doc-action {
  display: flex;
  gap: var(--mud-space-2);
  align-items: center;
  justify-content: center;
  min-height: var(--mud-mobile-touch-target);
  padding: 0 var(--mud-space-3);
  font-size: var(--mud-font-size-medium);
  color: var(--mud-color-text);
  background: var(--mud-color-surface);
  border: 1px solid var(--mud-color-border);
  border-radius: var(--mud-radius-full);
  transition: background-color var(--mud-duration-fast) var(--mud-ease-standard);
}

.doc-action:active {
  background: var(--mud-color-active);
}

.doc-action.is-primary {
  color: var(--mud-color-on-primary);
  background: var(--mud-color-primary);
  border-color: transparent;
}

.doc-action:disabled {
  color: var(--mud-color-text-disabled);
  background: var(--mud-color-surface-sunken);
  border-color: transparent;
}

.doc-knowledge {
  display: flex;
  flex-direction: column;
  padding: 0;
  margin: 0;
  list-style: none;
}

.doc-knowledge__item {
  display: flex;
  flex-wrap: wrap;
  gap: var(--mud-space-2);
  align-items: center;
  padding: var(--mud-space-3) var(--mud-space-4);
  border-bottom: 1px solid var(--mud-color-border);
}

.doc-knowledge__item:last-child {
  border-bottom: 0;
}

.doc-knowledge__name {
  flex: 1;
  min-width: 0;
  font-size: var(--mud-font-size-medium);
  color: var(--mud-color-text);
}

.doc-knowledge__status {
  font-size: var(--mud-font-size-xs);
  color: var(--mud-color-text-tertiary);
}

.doc-knowledge__error {
  width: 100%;
  font-size: var(--mud-font-size-xs);
  color: var(--mud-color-danger-text);
}
</style>
