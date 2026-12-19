<script setup lang="ts">
import type { MessageCategory, MobileMessage } from '@/types/mobile';

import { computed, onBeforeUnmount, ref, watch } from 'vue';
import { useRouter } from 'vue-router';

import { Icon, List, showToast } from '@/adapters/mobile-ui';
import MudEmptyState from '@/components/MudEmptyState.vue';
import MudErrorState from '@/components/MudErrorState.vue';
import MudPage from '@/components/MudPage.vue';
import MudPullRefresh from '@/components/MudPullRefresh.vue';
import MudSearchBar from '@/components/MudSearchBar.vue';
import MudSegmented from '@/components/MudSegmented.vue';
import MudSkeleton from '@/components/MudSkeleton.vue';
import { $t as t } from '@/locales';
import { useDictOptions } from '@/utils/dict';
import { errorMessage } from '@/utils/errors';
import { formatDateTime } from '@/utils/format';
import { useAppEventBus, useMobileApi, useNetwork } from '@/utils/inject';
import { resolveAppDeepLink } from '@/utils/route';
import { DictEnum } from '@mud/foundation';

/** 服务端批量已读上限；超过时按批拆分，重复调用幂等 */
const BATCH_LIMIT = 100;
const MINUTE = 60_000;
const HOUR = 60 * MINUTE;
const DAY = 24 * HOUR;

const router = useRouter();
const api = useMobileApi();
const network = useNetwork();
const events = useAppEventBus();

/** 分类取值 notice/system/workflow 由后端写入，展示文案集中在字典 */
const categoryOptions = useDictOptions(DictEnum.MESSAGE_CATEGORY);
const categories = computed(() =>
  categoryOptions.value.map((item) => ({
    label: item.label,
    value: String(item.value) as MessageCategory,
  })),
);
const category = ref<MessageCategory>('notice');
const categoryModel = computed({
  get: () => category.value,
  set: (value: number | string) => {
    const next = String(value) as MessageCategory;
    if (next === category.value) return;
    category.value = next;
  },
});

const items = ref<MobileMessage[]>([]);
/** 当前分类的服务端未读总数（与 Tabbar 角标、首页同源：message/box 的 unreadCount） */
const unreadCount = ref(0);
const pageNum = ref(1);
const pageSize = 20;
const loading = ref(false);
const refreshing = ref(false);
const finished = ref(false);
const loadError = ref('');
const listError = ref(false);
const keyword = ref('');
const markingAll = ref(false);
const marking = new Set<string>();
let sequence = 0;
/** Vant List 会在 emit('load') 之前把 v-model:loading 置 true，不能用它做并发保护 */
let requesting = false;
let selfEmit = false;
let externalTimer: ReturnType<typeof setTimeout> | undefined;
let disposed = false;

const normalizedKeyword = computed(() => keyword.value.trim().toLowerCase());

/** 服务端没有关键词参数，搜索只覆盖已加载的消息 */
const visibleItems = computed(() => {
  const key = normalizedKeyword.value;
  if (!key) return items.value;
  return items.value.filter((item) =>
    `${item.title} ${item.content} ${item.message}`.toLowerCase().includes(key),
  );
});

const loadedUnread = computed(
  () => items.value.filter((item) => !item.isRead).length,
);

const groups = computed(() =>
  [
    {
      items: visibleItems.value.filter((item) => !item.isRead),
      key: 'unread',
      label: t('pages.app.messages.groups.unread'),
    },
    {
      items: visibleItems.value.filter((item) => item.isRead),
      key: 'read',
      label: t('pages.app.messages.groups.read'),
    },
  ].filter((group) => group.items.length > 0),
);

function startOfDay(date: Date) {
  return new Date(
    date.getFullYear(),
    date.getMonth(),
    date.getDate(),
  ).getTime();
}

/** 相对时间：当天给「刚刚 / N 分钟前 / N 小时前」，昨天给「昨天」，7 天内给「N 天前」，更早回落绝对时间 */
function formatRelativeTime(value?: null | string) {
  if (!value) return '-';
  const date = new Date(value);
  const time = date.getTime();
  if (Number.isNaN(time)) return formatDateTime(value);
  const now = new Date();
  const today = startOfDay(now);
  if (time >= today) {
    const diff = now.getTime() - time;
    if (diff < MINUTE) return t('pages.app.messages.relative.justNow');
    if (diff < HOUR) {
      return t('pages.app.messages.relative.minutesAgo', {
        count: Math.floor(diff / MINUTE),
      });
    }
    return t('pages.app.messages.relative.hoursAgo', {
      count: Math.floor(diff / HOUR),
    });
  }
  const dayDiff = Math.round((today - startOfDay(date)) / DAY);
  if (dayDiff === 1) return t('pages.app.messages.relative.yesterday');
  if (dayDiff <= 7) {
    return t('pages.app.messages.relative.daysAgo', { count: dayDiff });
  }
  return formatDateTime(value);
}

function chunkIds(ids: string[]) {
  const chunks: string[][] = [];
  for (let index = 0; index < ids.length; index += BATCH_LIMIT) {
    chunks.push(ids.slice(index, index + BATCH_LIMIT));
  }
  return chunks;
}

/** 自己发的事件不让自己的列表重拉，否则已读又会触发一次整页请求 */
function notifyMessagesChanged() {
  selfEmit = true;
  try {
    events.emit('messages:changed', undefined);
  } finally {
    selfEmit = false;
  }
}

async function load(reset = false) {
  if (!reset && (requesting || finished.value)) return;
  if (reset) {
    sequence += 1;
    pageNum.value = 1;
    finished.value = false;
    items.value = [];
    loadError.value = '';
    listError.value = false;
  }
  if (!network.online) {
    loadError.value = t('pages.app.messages.offline');
    // 在途请求可能已被本次 reset 作废，这里必须自己收口，否则触底加载会被永久拦住
    requesting = false;
    loading.value = false;
    refreshing.value = false;
    return;
  }
  const current = ++sequence;
  const requestedCategory = category.value;
  const requestedPage = pageNum.value;
  requesting = true;
  loading.value = true;
  try {
    const page = await api.messages({
      category: requestedCategory,
      pageNum: requestedPage,
      pageSize,
    });
    if (
      disposed ||
      current !== sequence ||
      requestedCategory !== category.value
    )
      return;
    items.value.push(...page.items);
    unreadCount.value = page.unreadCount;
    pageNum.value = requestedPage + 1;
    finished.value = !page.hasMore;
  } catch (reason) {
    if (disposed || current !== sequence) return;
    loadError.value = errorMessage(reason, network.online);
    // 已有列表时交给 Vant List 的错误行重试，不清空用户正在看的内容
    listError.value = items.value.length > 0;
    finished.value = false;
  } finally {
    if (current === sequence) {
      requesting = false;
      loading.value = false;
      refreshing.value = false;
    }
  }
}

/** 单条已读：本地乐观更新，失败回滚并提示；不再为了刷新未读数重拉整页列表 */
async function markRead(message: MobileMessage) {
  const id = message.messageId;
  if (message.isRead || marking.has(id)) return;
  marking.add(id);
  message.isRead = true;
  unreadCount.value = Math.max(0, unreadCount.value - 1);
  try {
    // 服务端返回 false 表示「已读记录已存在（其他端已读）或消息不在本人信箱」，本地已读态依然成立，
    // 因此不回滚；未读总数由 messages:changed 触发的角标聚合刷新纠正。
    await api.markMessageRead(id);
    if (disposed) return;
    notifyMessagesChanged();
  } catch {
    if (disposed) return;
    message.isRead = false;
    unreadCount.value += 1;
    showToast(t('pages.app.messages.markReadFailed'));
  } finally {
    marking.delete(id);
  }
}

/** 一键全部已读：只覆盖已加载的未读消息，超过服务端上限时按批提交 */
async function markAllRead() {
  const targets = items.value.filter((item) => !item.isRead);
  if (!targets.length || markingAll.value) return;
  const ids = targets.map((item) => item.messageId);
  const previousUnread = unreadCount.value;
  markingAll.value = true;
  targets.forEach((item) => {
    item.isRead = true;
  });
  unreadCount.value = Math.max(0, previousUnread - targets.length);
  try {
    for (const chunk of chunkIds(ids)) {
      await api.markMessagesRead(chunk);
    }
    if (disposed) return;
    notifyMessagesChanged();
    showToast(
      t('pages.app.messages.batchReadSuccess', { count: targets.length }),
    );
  } catch {
    if (disposed) return;
    targets.forEach((item) => {
      item.isRead = false;
    });
    unreadCount.value = previousUnread;
    showToast(t('pages.app.messages.batchReadFailed'));
  } finally {
    markingAll.value = false;
  }
}

function open(message: MobileMessage) {
  if (!message.isRead) void markRead(message);
  const link = resolveAppDeepLink(message.path);
  if (link) {
    void router.push(link);
    return;
  }
  // 后端站内信落的是 PC 菜单路径，APP 未登记映射时不静默失败，给出可解释提示
  if (message.path) showToast(t('pages.app.messages.linkUnavailable'));
}

/** SSE / 原生推送会连发 message:received + messages:changed，合并成一次列表重拉 */
function scheduleExternalReload() {
  if (externalTimer) return;
  externalTimer = setTimeout(() => {
    externalTimer = undefined;
    if (!disposed && network.online) void load(true);
  }, 200);
}

const removeChanged = events.on('messages:changed', () => {
  if (selfEmit) return;
  scheduleExternalReload();
});
const removeReceived = events.on('message:received', scheduleExternalReload);
const removeResume = events.on('app:resume', scheduleExternalReload);
const removeNetwork = events.on('network:change', (online) => {
  if (online && loadError.value) void load(true);
});

// 首屏由页面自己触发一次（List immediate-check=false），避免与 Vant 自动检测重复请求
watch(category, () => void load(true), { immediate: true });

onBeforeUnmount(() => {
  disposed = true;
  sequence += 1;
  if (externalTimer) clearTimeout(externalTimer);
  externalTimer = undefined;
  removeChanged();
  removeReceived();
  removeResume();
  removeNetwork();
});
</script>

<template>
  <MudPage :title="t('pages.app.messages.title')">
    <div class="messages">
      <div class="messages__toolbar">
        <MudSearchBar
          v-model="keyword"
          :placeholder="t('pages.app.messages.searchPlaceholder')"
        />
        <MudSegmented v-model="categoryModel" :options="categories" />
      </div>

      <div class="messages__bar">
        <p class="messages__unread" role="status" aria-live="polite">
          {{ t('pages.app.messages.unreadCount', { count: unreadCount }) }}
        </p>
        <button
          class="messages__read-all"
          type="button"
          :disabled="!loadedUnread || markingAll"
          :aria-label="t('pages.app.messages.markAllAria')"
          @click="markAllRead"
        >
          {{ t('pages.app.messages.markAll') }}
        </button>
      </div>
      <p v-if="unreadCount > loadedUnread" class="messages__hint">
        {{ t('pages.app.messages.markAllHint') }}
      </p>

      <MudPullRefresh
        v-model:loading="refreshing"
        :disabled="!network.online"
        @refresh="load(true)"
      >
        <List
          v-model:loading="loading"
          v-model:error="listError"
          :finished="finished"
          :immediate-check="false"
          :error-text="loadError || t('pages.app.messages.loadFailed')"
          @load="load()"
        >
          <div v-if="items.length" class="messages__groups">
            <p
              v-if="!visibleItems.length"
              class="messages__no-match"
              role="status"
            >
              {{ t('pages.app.messages.noMatch', { keyword: keyword.trim() }) }}
            </p>
            <section v-for="group in groups" :key="group.key" class="group">
              <h2 class="group__title">
                {{ group.label }}
                <span v-if="group.key === 'unread'" class="group__count">
                  {{ group.items.length }}
                </span>
              </h2>
              <div class="group__body">
                <button
                  v-for="message in group.items"
                  :key="message.messageId"
                  class="message"
                  :class="{ 'is-unread': !message.isRead }"
                  type="button"
                  @click="open(message)"
                >
                  <span class="message__icon">
                    <Icon
                      :name="message.isRead ? 'envelop-o' : 'comment-circle-o'"
                      size="20"
                    />
                  </span>
                  <span class="message__main">
                    <span class="message__title">{{ message.title }}</span>
                    <span class="message__content">
                      {{ message.content || message.message }}
                    </span>
                    <time
                      v-if="message.createTime"
                      class="message__time"
                      :datetime="message.createTime"
                    >
                      {{ formatRelativeTime(message.createTime) }}
                    </time>
                  </span>
                  <span
                    v-if="!message.isRead"
                    class="message__dot"
                    role="img"
                    :aria-label="t('pages.app.common.unread')"
                  />
                </button>
              </div>
            </section>
          </div>
          <MudSkeleton v-else-if="loading" :rows="4" avatar />
          <MudErrorState
            v-else-if="loadError"
            :message="loadError"
            :offline="!network.online"
            @retry="load(true)"
          />
          <MudEmptyState
            v-else-if="finished"
            :description="t('pages.app.messages.emptyDesc')"
            icon="envelop-o"
            :title="t('pages.app.messages.emptyTitle')"
          />
          <template #loading>
            <span v-if="items.length" class="messages__end">
              {{ t('pages.app.messages.loading') }}
            </span>
          </template>
          <template #finished>
            <span v-if="items.length" class="messages__end">
              {{ t('pages.app.messages.noMore') }}
            </span>
          </template>
        </List>
      </MudPullRefresh>
    </div>
  </MudPage>
</template>

<style scoped>
.messages {
  display: grid;
  gap: var(--mud-space-3);
  padding: var(--mud-space-3) 0 var(--mud-space-6);
}

.messages__toolbar {
  display: grid;
  gap: var(--mud-space-3);
  margin: 0 var(--mud-mobile-page-gutter);
}

.messages__bar {
  display: flex;
  gap: var(--mud-space-3);
  align-items: center;
  justify-content: space-between;
  padding: 0 var(--mud-space-1);
  margin: 0 var(--mud-mobile-page-gutter);
}

.messages__unread {
  margin: 0;
  font-size: var(--mud-font-size-sm);
  color: var(--mud-color-text-secondary);
}

.messages__read-all {
  flex-shrink: 0;
  min-height: var(--mud-mobile-touch-target);
  padding: 0 var(--mud-space-3);
  font-size: var(--mud-font-size-sm);
  color: var(--mud-color-primary);
  background: none;
  border: 0;
}

.messages__read-all:disabled {
  color: var(--mud-color-text-disabled);
}

.messages__hint {
  margin: 0 var(--mud-mobile-page-gutter);
  font-size: var(--mud-font-size-xs);
  line-height: var(--mud-line-height-base);
  color: var(--mud-color-text-tertiary);
}

.messages__groups {
  display: grid;
  gap: var(--mud-space-4);
}

.messages__no-match {
  margin: 0 var(--mud-mobile-page-gutter);
  font-size: var(--mud-font-size-sm);
  line-height: var(--mud-line-height-base);
  color: var(--mud-color-text-tertiary);
  text-align: center;
}

.messages__end {
  display: block;
  padding: var(--mud-space-4);
  font-size: var(--mud-font-size-xs);
  color: var(--mud-color-text-tertiary);
  text-align: center;
}

.group {
  margin: 0 var(--mud-mobile-page-gutter);
}

.group__title {
  display: flex;
  gap: var(--mud-space-2);
  align-items: center;
  padding: 0 var(--mud-space-1);
  margin: 0 0 var(--mud-space-2);
  font-size: var(--mud-font-size-sm);
  font-weight: var(--mud-font-weight-semibold);
  color: var(--mud-color-text-secondary);
}

.group__count {
  min-width: 20px;
  padding: 0 var(--mud-space-1);
  font-size: var(--mud-font-size-xs);
  line-height: 20px;
  color: var(--mud-color-primary);
  text-align: center;
  background: var(--mud-color-primary-soft);
  border-radius: var(--mud-radius-full);
}

.group__body {
  overflow: hidden;
  background: var(--mud-color-surface);
  border: 1px solid var(--mud-color-border);
  border-radius: var(--mud-radius-lg);
}

.message {
  position: relative;
  display: flex;
  gap: var(--mud-space-3);
  align-items: flex-start;
  width: 100%;
  min-height: var(--mud-mobile-touch-target);
  padding: var(--mud-space-3) var(--mud-space-4);
  font: inherit;
  color: var(--mud-color-text);
  text-align: left;
  background: transparent;
  border: 0;
  transition: background-color var(--mud-duration-fast) var(--mud-ease-standard);
}

.message + .message {
  border-top: 1px solid var(--mud-color-border);
}

.message:active {
  background: var(--mud-color-active);
}

.message__icon {
  display: inline-flex;
  flex: 0 0 36px;
  align-items: center;
  justify-content: center;
  height: 36px;
  color: var(--mud-color-text-tertiary);
  background: var(--mud-color-surface-sunken);
  border-radius: var(--mud-radius-md);
}

.message.is-unread .message__icon {
  color: var(--mud-color-primary);
  background: var(--mud-color-primary-soft);
}

.message__main {
  display: flex;
  flex: 1;
  flex-direction: column;
  gap: var(--mud-space-1);
  min-width: 0;
}

.message__title {
  overflow: hidden;
  text-overflow: ellipsis;
  font-size: var(--mud-font-size-medium);
  font-weight: var(--mud-font-weight-medium);
  line-height: var(--mud-line-height-tight);
  white-space: nowrap;
}

.message.is-unread .message__title {
  font-weight: var(--mud-font-weight-semibold);
}

.message__content {
  display: -webkit-box;
  overflow: hidden;
  -webkit-line-clamp: 2;
  font-size: var(--mud-font-size-sm);
  line-height: var(--mud-line-height-base);
  color: var(--mud-color-text-secondary);
  -webkit-box-orient: vertical;
}

.message__time {
  font-size: var(--mud-font-size-xs);
  color: var(--mud-color-text-tertiary);
}

.message__dot {
  flex-shrink: 0;
  width: 8px;
  height: 8px;
  margin-top: var(--mud-space-2);
  background: var(--mud-color-danger);
  border-radius: var(--mud-radius-full);
}
</style>
