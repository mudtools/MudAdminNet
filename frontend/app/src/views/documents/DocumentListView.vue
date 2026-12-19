<script setup lang="ts">
import type { DocumentItem, DocumentPolicy } from '@mud/contracts/document';

import { computed, onBeforeUnmount, onMounted, ref } from 'vue';
import { useRouter } from 'vue-router';

import { Icon, List, showToast } from '@/adapters/mobile-ui';
import { useDocumentApi } from '@/api/documents';
import MudEmptyState from '@/components/MudEmptyState.vue';
import MudErrorState from '@/components/MudErrorState.vue';
import MudListItem from '@/components/MudListItem.vue';
import MudPage from '@/components/MudPage.vue';
import MudPullRefresh from '@/components/MudPullRefresh.vue';
import MudSearchBar from '@/components/MudSearchBar.vue';
import MudSegmented from '@/components/MudSegmented.vue';
import MudSkeleton from '@/components/MudSkeleton.vue';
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
import { DictEnum } from '@mud/foundation';
import { formatFileSize } from '@mud/foundation/document';

/**
 * APP 文档中心列表。
 *
 * - 回收站入口：路由 `documents/recycle` 早已注册但全应用没有导航入口，这里补页面内入口；
 * - 列表范围不再写死 `mine`（§1.1），改用分段控件在「我的 / 共享给我 / 我的收藏」间切换；
 * - 下拉刷新与触底加载共用一个请求序号：单一 `@refresh`、List 关闭 immediate-check，
 *   失败或离线时保留旧数据，不把列表清空。
 */
type ScopeValue = 'favorite' | 'mine' | 'shared';

const SCOPES = computed<{ label: string; value: ScopeValue }[]>(() => [
  { label: t('pages.app.documents.list.scopeMine'), value: 'mine' },
  { label: t('pages.app.documents.list.scopeShared'), value: 'shared' },
  { label: t('pages.app.documents.list.scopeFavorite'), value: 'favorite' },
]);

const router = useRouter();
const api = useDocumentApi();
const network = useNetwork();
const events = useAppEventBus();

/** `network.online` 是普通 getter（非响应式），模板里要用事件把变化同步成 ref */
const online = ref(network.online);

const scope = ref<ScopeValue>('mine');
const policy = ref<DocumentPolicy>();
const categoryId = ref<string>();
const keyword = ref('');
const items = ref<DocumentItem[]>([]);
const statusOptions = useDictOptions(DictEnum.DOCUMENT_STATUS);
const pageNum = ref(1);
const pageSize = 15;
const total = ref(0);
const loading = ref(false);
const refreshing = ref(false);
const finished = ref(false);
const loadError = ref('');
const uploading = ref(false);
const fileInput = ref<HTMLInputElement>();
let sequence = 0;

const showSkeleton = computed(
  () => loading.value && items.value.length === 0 && !loadError.value,
);
const acceptTypes = computed(() =>
  (policy.value?.allowedExtensions ?? [])
    .map((extension) =>
      extension.startsWith('.') ? extension : `.${extension}`,
    )
    .join(','),
);

async function loadPolicy() {
  try {
    policy.value = await api.documentPolicy();
    const categories = await api.documentCategoryTree();
    // 上传必须落在某个分类下：取第一个可用分类作为默认值
    categoryId.value ||= categories[0]?.id;
  } catch {
    // 策略与分类树只影响上传与体积上限提示，列表本身不依赖它们
  }
}

async function load(reset = false) {
  if (reset) {
    // 让在途请求失效，避免旧页数据覆盖新筛选结果
    sequence += 1;
    pageNum.value = 1;
    finished.value = false;
  } else if (loading.value || finished.value) {
    return;
  }
  const current = ++sequence;
  loading.value = true;
  loadError.value = '';
  try {
    const page = await api.documentList({
      keyword: keyword.value.trim() || undefined,
      pageNum: pageNum.value,
      pageSize,
      scope: scope.value,
    });
    if (current !== sequence) return;
    // 失败/离线时保留旧数据，只有成功才整体替换
    items.value = reset ? page.rows : [...items.value, ...page.rows];
    total.value = page.total;
    pageNum.value += 1;
    finished.value = items.value.length >= page.total;
  } catch (error) {
    if (current !== sequence) return;
    loadError.value = errorMessage(error, network.online);
  } finally {
    if (current === sequence) {
      loading.value = false;
      refreshing.value = false;
    }
  }
}

function reset() {
  void load(true);
}

function changeScope(value: number | string) {
  if (value === scope.value) return;
  scope.value = value as ScopeValue;
  reset();
}

function openDetail(item: DocumentItem) {
  void router.push({ name: 'document-detail', params: { id: item.id } });
}

function triggerUpload() {
  if (uploading.value) return;
  fileInput.value?.click();
}

async function handleFile(event: Event) {
  const input = event.target as HTMLInputElement;
  const file = input.files?.[0];
  input.value = '';
  if (!file) return;
  if (!network.online) {
    showToast({
      message: t('pages.app.common.networkOfflineBanner'),
      type: 'fail',
    });
    return;
  }
  if (!categoryId.value) {
    showToast({
      message: t('pages.app.documents.list.categoryRequired'),
      type: 'fail',
    });
    return;
  }
  const maxBytes = Number(policy.value?.maxUploadBytes) || 100 * 1024 * 1024;
  if (file.size > maxBytes) {
    showToast({
      message: t('pages.app.documents.list.fileTooLarge', {
        size: formatFileSize(maxBytes),
      }),
      type: 'fail',
    });
    return;
  }

  uploading.value = true;
  try {
    await api.documentUpload({
      categoryId: categoryId.value,
      file,
      tagIds: [],
    });
    showToast({ message: t('pages.app.documents.list.uploadSuccess') });
    await load(true);
  } catch (error) {
    showToast({ message: errorMessage(error, network.online), type: 'fail' });
  } finally {
    uploading.value = false;
  }
}

function formatTime(value?: null | string) {
  return value ? formatDateTime(value) : '';
}

function statusClass(item: DocumentItem) {
  return dictStatusClass(
    findDictOption(statusOptions.value, item.status)?.listClass,
  );
}

function statusLabel(item: DocumentItem) {
  return dictLabel(statusOptions.value, item.status);
}

onMounted(async () => {
  await loadPolicy();
  await load(true);
});

const removeResume = events.on('app:resume', () => {
  if (loadError.value) void load(true);
});
const removeNetwork = events.on('network:change', (value) => {
  online.value = value;
  if (value && loadError.value) void load(true);
});
onBeforeUnmount(() => {
  // 让在途响应作废，避免离开页面后写回已销毁的列表
  sequence += 1;
  removeResume();
  removeNetwork();
});
</script>

<template>
  <MudPage back :title="t('pages.app.documents.list.title')">
    <template #header-right>
      <RouterLink
        class="doc-header-link"
        :to="{ name: 'documents-recycle' }"
        :aria-label="t('pages.app.documents.list.recycleAria')"
      >
        <Icon name="delete-o" size="20" />
      </RouterLink>
    </template>

    <div class="doc-toolbar">
      <div class="doc-toolbar__row">
        <MudSearchBar
          v-model="keyword"
          class="doc-search"
          :placeholder="t('pages.app.documents.list.searchPlaceholder')"
          @search="reset"
        />
        <button
          class="doc-upload"
          :aria-label="
            uploading
              ? t('pages.app.documents.list.uploading')
              : t('pages.app.documents.list.upload')
          "
          :disabled="uploading"
          type="button"
          @click="triggerUpload"
        >
          <Icon :name="uploading ? 'loading' : 'plus'" size="20" />
        </button>
      </div>
      <MudSegmented
        :model-value="scope"
        :options="SCOPES"
        @update:model-value="changeScope"
      />
    </div>

    <input
      ref="fileInput"
      class="doc-file-input"
      :accept="acceptTypes || undefined"
      type="file"
      @change="handleFile"
    />

    <MudErrorState
      v-if="loadError && items.length === 0"
      :message="loadError"
      :offline="!online"
      @retry="reset"
    />
    <div v-else-if="showSkeleton" class="doc-state">
      <MudSkeleton :rows="5" avatar variant="list" />
    </div>
    <MudPullRefresh
      v-else
      v-model:loading="refreshing"
      :disabled="!online"
      @refresh="reset"
    >
      <div v-if="items.length" class="doc-list">
        <MudListItem
          v-for="item in items"
          :key="item.id"
          icon="description"
          :subtitle="`${formatFileSize(item.fileSize)} · ${formatTime(item.updateTime)}`"
          :title="item.name"
          @click="openDetail(item)"
        >
          <template #meta>
            <span class="doc-status" :class="statusClass(item)">
              {{ statusLabel(item) }}
            </span>
          </template>
        </MudListItem>
      </div>
      <MudEmptyState
        v-else-if="!loading"
        :description="t('pages.app.documents.list.emptyDescription')"
        icon="description"
        :title="t('pages.app.documents.list.emptyTitle')"
      />

      <List
        :error="!!loadError && items.length > 0"
        :error-text="loadError || t('pages.app.common.loadFailedRetry')"
        :finished="finished"
        :immediate-check="false"
        :loading="loading"
        :finished-text="t('pages.app.documents.list.noMore')"
        @load="load()"
      />
      <p v-if="total > 0" class="doc-footer">
        {{ t('pages.app.documents.list.total', { total }) }}
      </p>
    </MudPullRefresh>
  </MudPage>
</template>

<style scoped>
.doc-header-link {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  min-width: var(--mud-mobile-touch-target);
  min-height: var(--mud-mobile-touch-target);
  color: var(--mud-color-text);
}

.doc-toolbar {
  display: flex;
  flex-direction: column;
  gap: var(--mud-space-3);
  padding: var(--mud-space-3) var(--mud-mobile-page-gutter);
}

.doc-toolbar__row {
  display: flex;
  gap: var(--mud-space-2);
  align-items: center;
}

.doc-search {
  flex: 1;
  min-width: 0;
}

.doc-upload {
  display: inline-flex;
  flex-shrink: 0;
  align-items: center;
  justify-content: center;
  min-width: var(--mud-mobile-touch-target);
  min-height: var(--mud-mobile-touch-target);
  color: var(--mud-color-on-primary);
  background: var(--mud-color-primary);
  border: 0;
  border-radius: var(--mud-radius-full);
}

.doc-upload:disabled {
  color: var(--mud-color-text-disabled);
  background: var(--mud-color-surface-sunken);
}

/* 原生文件选择框只作为触发器，避免在页面上裸露 */
.doc-file-input {
  display: none;
}

.doc-state {
  padding: var(--mud-space-4) var(--mud-mobile-page-gutter);
}

.doc-list {
  display: flex;
  flex-direction: column;
  gap: var(--mud-space-2);
  padding: 0 var(--mud-mobile-page-gutter);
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

.doc-footer {
  padding: var(--mud-space-3) var(--mud-mobile-page-gutter);
  margin: 0;
  font-size: var(--mud-font-size-xs);
  color: var(--mud-color-text-tertiary);
  text-align: center;
}
</style>
