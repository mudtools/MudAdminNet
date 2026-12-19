<script setup lang="ts">
import type {
  DocumentRecycleItem,
  DocumentRecyclePolicy,
} from '@mud/contracts/document';

import { computed, onBeforeUnmount, onMounted, ref } from 'vue';

import { Dialog, Icon, List, showToast } from '@/adapters/mobile-ui';
import { useDocumentApi } from '@/api/documents';
import MudEmptyState from '@/components/MudEmptyState.vue';
import MudErrorState from '@/components/MudErrorState.vue';
import MudPage from '@/components/MudPage.vue';
import MudPullRefresh from '@/components/MudPullRefresh.vue';
import MudSkeleton from '@/components/MudSkeleton.vue';
import { $t as t } from '@/locales';
import { errorMessage } from '@/utils/errors';
import { formatDateTime } from '@/utils/format';
import { useAppEventBus, useNetwork } from '@/utils/inject';
import { formatFileSize } from '@mud/foundation/document';

/**
 * APP 文档回收站。
 *
 * 本页修复要点：
 * - `restore` 原来把「用户取消」和「接口失败」一起吞掉，失败时用户完全无感知；
 *   现在取消静默返回，失败给出可读提示。
 * - `purge` / `clearAll` / `restore` 原来没有防重，连续点击会重复提交；
 *   现在统一用 `pendingId` / `clearing` 标志拦截并发。
 */
const api = useDocumentApi();
const network = useNetwork();
const events = useAppEventBus();

/** `network.online` 是普通 getter（非响应式），模板里要用事件把变化同步成 ref */
const online = ref(network.online);

const policy = ref<DocumentRecyclePolicy>();
const items = ref<DocumentRecycleItem[]>([]);
const pageNum = ref(1);
const pageSize = 15;
const loading = ref(false);
const refreshing = ref(false);
const finished = ref(false);
const error = ref('');
/** 正在处理的文档 id（恢复 / 彻底删除共用），用于按钮防重 */
const pendingId = ref('');
const clearing = ref(false);
let sequence = 0;

const retentionDays = computed(() => policy.value?.recycleRetentionDays ?? 0);

const policyText = computed(() =>
  retentionDays.value > 0
    ? t('pages.app.documents.recycle.policyWithDays', {
        days: retentionDays.value,
      })
    : t('pages.app.documents.recycle.policyNotConfigured'),
);

const showSkeleton = computed(
  () => loading.value && items.value.length === 0 && !error.value,
);

function remainingDays(item: DocumentRecycleItem) {
  if (!retentionDays.value) return '-';
  const deletedAt = new Date(item.deletedTime).getTime();
  const elapsed = Number.isNaN(deletedAt)
    ? 0
    : Math.floor((Date.now() - deletedAt) / 86_400_000);
  return t('pages.app.documents.recycle.days', {
    days: Math.max(retentionDays.value - elapsed, 0),
  });
}

function formatTime(value?: null | string) {
  return value ? formatDateTime(value) : '-';
}

async function load(reset = false) {
  if (reset) {
    sequence += 1;
    pageNum.value = 1;
    finished.value = false;
  } else if (loading.value || finished.value) {
    return;
  }
  const current = ++sequence;
  loading.value = true;
  error.value = '';
  try {
    const page = await api.documentRecycleList({
      pageNum: pageNum.value,
      pageSize,
    });
    if (current !== sequence) return;
    items.value = reset ? page.rows : [...items.value, ...page.rows];
    pageNum.value += 1;
    finished.value = items.value.length >= page.total;
  } catch (caught) {
    if (current !== sequence) return;
    error.value = errorMessage(caught, network.online);
  } finally {
    if (current === sequence) {
      loading.value = false;
      refreshing.value = false;
    }
  }
}

async function loadPolicy() {
  try {
    policy.value = await api.documentRecyclePolicy();
  } catch {
    // 保留策略只影响提示文案，取不到时按「未配置」展示
    policy.value = undefined;
  }
}

/** Vant Dialog 取消时以字符串 action 拒绝，只有真正的异常才需要提示 */
function isCancelled(caught: unknown) {
  return typeof caught === 'string';
}

async function restore(item: DocumentRecycleItem) {
  if (pendingId.value) return;
  // 先占位再弹确认：确认框打开期间重复点击不会叠出第二个对话框
  pendingId.value = item.id;
  try {
    try {
      await Dialog.confirm({
        message: t('pages.app.documents.recycle.restoreConfirm', {
          name: item.name,
        }),
        title: t('pages.app.documents.recycle.restoreTitle'),
      });
    } catch (caught) {
      if (!isCancelled(caught)) {
        showToast({
          message: errorMessage(caught, network.online),
          type: 'fail',
        });
      }
      return;
    }
    await api.documentRecycleRestore([item.id]);
    showToast({ message: t('pages.app.documents.recycle.restoreSuccess') });
    await load(true);
  } catch (caught) {
    showToast({ message: errorMessage(caught, network.online), type: 'fail' });
  } finally {
    pendingId.value = '';
  }
}

async function purge(item: DocumentRecycleItem) {
  if (pendingId.value) return;
  pendingId.value = item.id;
  try {
    try {
      await Dialog.confirm({
        confirmButtonColor: 'var(--mud-color-danger)',
        message: t('pages.app.documents.recycle.purgeConfirm', {
          name: item.name,
        }),
        title: t('pages.app.documents.recycle.purgeTitle'),
      });
    } catch (caught) {
      if (!isCancelled(caught)) {
        showToast({
          message: errorMessage(caught, network.online),
          type: 'fail',
        });
      }
      return;
    }
    await api.documentRecyclePurge([item.id]);
    showToast({ message: t('pages.app.documents.recycle.purgeSuccess') });
    await load(true);
  } catch (caught) {
    showToast({ message: errorMessage(caught, network.online), type: 'fail' });
  } finally {
    pendingId.value = '';
  }
}

async function clearAll() {
  if (clearing.value || items.value.length === 0) return;
  clearing.value = true;
  try {
    try {
      await Dialog.confirm({
        confirmButtonColor: 'var(--mud-color-danger)',
        message: t('pages.app.documents.recycle.clearConfirm'),
        title: t('pages.app.documents.recycle.clearTitle'),
      });
    } catch (caught) {
      if (!isCancelled(caught)) {
        showToast({
          message: errorMessage(caught, network.online),
          type: 'fail',
        });
      }
      return;
    }
    const count = await api.documentRecycleClear();
    showToast({ message: t('pages.app.documents.recycle.cleared', { count }) });
    await load(true);
  } catch (caught) {
    showToast({ message: errorMessage(caught, network.online), type: 'fail' });
  } finally {
    clearing.value = false;
  }
}

onMounted(async () => {
  await loadPolicy();
  await load(true);
});

const removeResume = events.on('app:resume', () => {
  if (error.value) void load(true);
});
const removeNetwork = events.on('network:change', (value) => {
  online.value = value;
  if (value && error.value) void load(true);
});
onBeforeUnmount(() => {
  sequence += 1;
  removeResume();
  removeNetwork();
});
</script>

<template>
  <MudPage back :title="t('pages.app.documents.recycle.title')">
    <template #header-right>
      <button
        class="recycle-clear"
        :disabled="clearing || items.length === 0"
        type="button"
        @click="clearAll"
      >
        <Icon name="delete-o" size="20" />
        <span class="recycle-clear__text">
          {{ t('pages.app.documents.recycle.clear') }}
        </span>
      </button>
    </template>

    <p class="recycle-policy">{{ policyText }}</p>

    <MudErrorState
      v-if="error && items.length === 0"
      :message="error"
      :offline="!online"
      @retry="load(true)"
    />
    <div v-else-if="showSkeleton" class="recycle-state">
      <MudSkeleton :rows="4" avatar variant="list" />
    </div>
    <MudPullRefresh
      v-else
      v-model:loading="refreshing"
      :disabled="!online"
      @refresh="load(true)"
    >
      <div v-if="items.length" class="recycle-list">
        <article v-for="item in items" :key="item.id" class="recycle-item">
          <div class="recycle-item__main">
            <p class="recycle-item__title">{{ item.name }}</p>
            <p class="recycle-item__meta">
              {{ formatFileSize(item.fileSize) }} ·
              {{ t('pages.app.documents.recycle.remaining') }}
              {{ remainingDays(item) }}
            </p>
            <p class="recycle-item__meta">
              {{
                t('pages.app.documents.recycle.deletedAt', {
                  time: formatTime(item.deletedTime),
                })
              }}
              <template v-if="item.deletedByName">
                · {{ item.deletedByName }}
              </template>
            </p>
          </div>
          <div class="recycle-item__actions">
            <button
              class="recycle-btn"
              :disabled="pendingId === item.id"
              type="button"
              @click="restore(item)"
            >
              {{ t('pages.app.documents.recycle.restore') }}
            </button>
            <button
              class="recycle-btn is-danger"
              :disabled="pendingId === item.id"
              type="button"
              @click="purge(item)"
            >
              {{ t('pages.app.documents.recycle.delete') }}
            </button>
          </div>
        </article>
      </div>
      <MudEmptyState
        v-else-if="!loading"
        :description="t('pages.app.documents.recycle.emptyDescription')"
        icon="delete-o"
        :title="t('pages.app.documents.recycle.emptyTitle')"
      />

      <List
        :error="!!error && items.length > 0"
        :error-text="error || t('pages.app.common.loadFailedRetry')"
        :finished="finished"
        :immediate-check="false"
        :loading="loading"
        :finished-text="t('pages.app.documents.recycle.noMore')"
        @load="load()"
      />
    </MudPullRefresh>
  </MudPage>
</template>

<style scoped>
.recycle-clear {
  display: inline-flex;
  gap: var(--mud-space-1);
  align-items: center;
  justify-content: center;
  min-width: var(--mud-mobile-touch-target);
  min-height: var(--mud-mobile-touch-target);
  padding: 0 var(--mud-space-2);
  font-size: var(--mud-font-size-sm);
  color: var(--mud-color-danger-text);
  background: none;
  border: 0;
}

.recycle-clear:disabled {
  color: var(--mud-color-text-disabled);
}

.recycle-policy {
  padding: var(--mud-space-3);
  margin: var(--mud-space-3) var(--mud-mobile-page-gutter) 0;
  font-size: var(--mud-font-size-sm);
  line-height: var(--mud-line-height-base);
  color: var(--mud-color-warning-text);
  background: var(--mud-color-warning-soft);
  border-radius: var(--mud-radius-md);
}

.recycle-state {
  padding: var(--mud-space-4) var(--mud-mobile-page-gutter);
}

.recycle-list {
  display: flex;
  flex-direction: column;
  gap: var(--mud-space-2);
  padding: var(--mud-space-3) var(--mud-mobile-page-gutter) 0;
}

.recycle-item {
  display: flex;
  gap: var(--mud-space-3);
  align-items: center;
  padding: var(--mud-space-3) var(--mud-space-4);
  background: var(--mud-color-surface);
  border: 1px solid var(--mud-color-border);
  border-radius: var(--mud-radius-lg);
}

.recycle-item__main {
  flex: 1;
  min-width: 0;
}

.recycle-item__title {
  margin: 0;
  overflow: hidden;
  text-overflow: ellipsis;
  font-size: var(--mud-font-size-medium);
  font-weight: var(--mud-font-weight-medium);
  line-height: var(--mud-line-height-tight);
  color: var(--mud-color-text);
  white-space: nowrap;
}

.recycle-item__meta {
  margin: var(--mud-space-1) 0 0;
  font-size: var(--mud-font-size-xs);
  color: var(--mud-color-text-tertiary);
}

.recycle-item__actions {
  display: flex;
  flex-shrink: 0;
  gap: var(--mud-space-2);
}

.recycle-btn {
  min-width: var(--mud-mobile-touch-target);
  min-height: var(--mud-mobile-touch-target);
  padding: 0 var(--mud-space-3);
  font-size: var(--mud-font-size-sm);
  color: var(--mud-color-primary);
  background: var(--mud-color-primary-soft);
  border: 0;
  border-radius: var(--mud-radius-full);
}

.recycle-btn.is-danger {
  color: var(--mud-color-danger-text);
  background: var(--mud-color-danger-soft);
}

.recycle-btn:disabled {
  color: var(--mud-color-text-disabled);
  background: var(--mud-color-surface-sunken);
}
</style>
