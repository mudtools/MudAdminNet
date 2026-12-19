<script setup lang="ts">
import type { MobileTaskSummary } from '@/types/mobile';
import type { WorkspaceEntry } from '@/workspace/entries';

import type { RouteLocationRaw } from 'vue-router';

import {
  computed,
  onActivated,
  onMounted,
  onUnmounted,
  reactive,
  ref,
} from 'vue';
import { useRouter } from 'vue-router';

import { Icon } from '@/adapters/mobile-ui';
import MudEmptyState from '@/components/MudEmptyState.vue';
import MudErrorState from '@/components/MudErrorState.vue';
import MudListItem from '@/components/MudListItem.vue';
import MudPage from '@/components/MudPage.vue';
import MudPullRefresh from '@/components/MudPullRefresh.vue';
import MudSectionTitle from '@/components/MudSectionTitle.vue';
import MudSkeleton from '@/components/MudSkeleton.vue';
import { useAppName } from '@/composables/use-app-name';
import { $t as t } from '@/locales';
import { errorMessage } from '@/utils/errors';
import { formatDateTime } from '@/utils/format';
import {
  useAppEventBus,
  useMobileApi,
  useNetwork,
  useProjection,
  useSession,
} from '@/utils/inject';
import { mapWorkspaceEntries } from '@/workspace/entries';
import { resolveStorageUrl } from '@mud/foundation';

type StatKey = 'doneWeek' | 'pending' | 'unread';

interface StatState {
  /** 单项失败文案；非空时该格显示「—」并给出重试入口 */
  error: string;
  loading: boolean;
  /** null = 尚未取到或已失败，绝不静默当 0 */
  value: null | number;
}

interface StatItem {
  key: StatKey;
  label: string;
  to: RouteLocationRaw;
}

const router = useRouter();
const session = useSession();
const api = useMobileApi();
const projection = useProjection();
const network = useNetwork();
const events = useAppEventBus();
const appName = useAppName();

const ready = ref(false);
const refreshing = ref(false);
const entries = ref<WorkspaceEntry[]>([]);
const entryError = ref('');
const entryLoading = ref(false);
const recent = ref<MobileTaskSummary[]>([]);
const recentError = ref('');
const recentLoading = ref(false);
const stats = reactive<Record<StatKey, StatState>>({
  doneWeek: { error: '', loading: false, value: null },
  pending: { error: '', loading: false, value: null },
  unread: { error: '', loading: false, value: null },
});
/** 请求在途时又来了新事件：记脏，结束后补一次，避免新消息被在途响应覆盖 */
const statDirty: Record<StatKey, boolean> = {
  doneWeek: false,
  pending: false,
  unread: false,
};
let disposed = false;
let activatedOnce = false;
let unreadTimer: ReturnType<typeof setTimeout> | undefined;

const statItems = computed<StatItem[]>(() => [
  {
    key: 'pending',
    label: t('pages.app.home.stats.pending'),
    to: { name: 'tasks', params: { kind: 'wait' } },
  },
  {
    key: 'unread',
    label: t('pages.app.home.stats.unread'),
    to: { name: 'messages' },
  },
  {
    key: 'doneWeek',
    label: t('pages.app.home.stats.doneWeek'),
    to: { name: 'tasks', params: { kind: 'done' } },
  },
]);

/** 平台级入口始终可用；业务入口由角色授权 + 菜单 mobile 标记驱动 */
const shortcuts = computed<WorkspaceEntry[]>(() => [
  ...entries.value,
  {
    color: 'var(--mud-color-warning)',
    icon: 'envelop-o',
    title: t('pages.app.home.shortcuts.messages'),
    to: { name: 'messages' },
  },
  {
    color: 'var(--mud-color-info)',
    icon: 'phone-o',
    title: t('pages.app.home.shortcuts.devices'),
    to: { name: 'devices' },
  },
]);

const greeting = computed(() => {
  const hour = new Date().getHours();
  return hour < 6
    ? t('pages.app.home.greetings.night')
    : hour < 12
      ? t('pages.app.home.greetings.morning')
      : hour < 18
        ? t('pages.app.home.greetings.afternoon')
        : t('pages.app.home.greetings.evening');
});

const displayName = computed(
  () =>
    session.userInfo?.realName ||
    session.userInfo?.username ||
    t('pages.app.home.notLoggedIn'),
);

/** 后端本地存储只返回站点相对路径，H5 与原生包都要补上 API 基址后才能显示 */
const avatarSrc = computed(() =>
  resolveStorageUrl(
    session.userInfo?.avatarUrl || session.userInfo?.avatar,
    import.meta.env.VITE_API_BASE_URL || '',
  ),
);

/** 三组数据全部失败才落到整页错误态，否则按「单项失败」逐格降级 */
const allFailed = computed(
  () =>
    Boolean(stats.pending.error) &&
    Boolean(stats.unread.error) &&
    Boolean(stats.doneWeek.error) &&
    Boolean(entryError.value) &&
    Boolean(recentError.value),
);

const fatalMessage = computed(
  () =>
    stats.pending.error ||
    stats.unread.error ||
    entryError.value ||
    recentError.value ||
    t('pages.app.home.fatalError'),
);

/**
 * 本周区间（周一 00:00 至当前时刻）。
 *
 * 服务端把 `params[beginTime]` / `params[endTime]` 解析成 UTC 半开区间，
 * 所以这里必须提交带偏移的 ISO 时间戳，不能提交纯日期（否则会按 UTC 错位）。
 */
function weekRange() {
  const now = new Date();
  const offset = (now.getDay() + 6) % 7;
  const begin = new Date(
    now.getFullYear(),
    now.getMonth(),
    now.getDate() - offset,
  );
  return { beginTime: begin.toISOString(), endTime: now.toISOString() };
}

async function requestStat(key: StatKey): Promise<number> {
  if (key === 'unread') return api.unreadMessages();
  if (key === 'pending') {
    return (await api.tasks('wait', { pageNum: 1, pageSize: 1 })).total;
  }
  return (
    await api.tasks('done', { pageNum: 1, pageSize: 1, params: weekRange() })
  ).total;
}

/**
 * 单格数字：失败时置 null 显示「—」，绝不静默降级成 0。
 * 值一律来自服务端整体重算，不做本地累加，因此天然幂等。
 */
async function fetchStat(key: StatKey) {
  const state = stats[key];
  if (state.loading) {
    statDirty[key] = true;
    return;
  }
  state.loading = true;
  state.error = '';
  try {
    const value = await requestStat(key);
    if (disposed) return;
    state.value = value;
  } catch (reason) {
    if (disposed) return;
    state.value = null;
    state.error = errorMessage(reason, network.online);
  } finally {
    state.loading = false;
    if (statDirty[key] && !disposed) {
      statDirty[key] = false;
      void fetchStat(key);
    }
  }
}

async function loadEntries() {
  if (entryLoading.value) return;
  entryLoading.value = true;
  entryError.value = '';
  try {
    const routers = await api.routers();
    if (disposed) return;
    entries.value = mapWorkspaceEntries(routers, (message) =>
      console.warn(message),
    );
  } catch (reason) {
    if (disposed) return;
    entryError.value = errorMessage(reason, network.online);
  } finally {
    entryLoading.value = false;
  }
}

async function loadRecent() {
  if (recentLoading.value) return;
  recentLoading.value = true;
  recentError.value = '';
  try {
    const page = await projection.list('done', { pageNum: 1, pageSize: 5 });
    if (disposed) return;
    recent.value = page.items;
  } catch (reason) {
    if (disposed) return;
    // 刷新失败不清空已有列表，避免用户看着记录凭空消失
    recentError.value = errorMessage(reason, network.online);
  } finally {
    recentLoading.value = false;
  }
}

async function reload() {
  try {
    await Promise.all([
      fetchStat('pending'),
      fetchStat('unread'),
      fetchStat('doneWeek'),
      loadEntries(),
      loadRecent(),
    ]);
  } finally {
    ready.value = true;
    refreshing.value = false;
  }
}

/**
 * 未读数刷新：SSE 与原生推送会连发 `message:received` + `messages:changed`，
 * 这里合并成一次请求；`fetchStat` 整体重算而非累加，重复触发不会把数字翻倍。
 */
function scheduleUnreadRefresh() {
  if (unreadTimer) return;
  unreadTimer = setTimeout(() => {
    unreadTimer = undefined;
    void fetchStat('unread');
  }, 150);
}

function statText(key: StatKey) {
  const state = stats[key];
  if (state.loading && state.value === null) return '…';
  return state.value === null ? '—' : String(state.value);
}

function retryStat(key: StatKey) {
  void fetchStat(key);
}

function entryKey(item: WorkspaceEntry) {
  return `${item.title}:${item.icon}:${JSON.stringify(item.to)}`;
}

function subtitleOf(item: MobileTaskSummary) {
  const initiator = item.createByName
    ? t('pages.app.home.initiatorSuffix', { name: item.createByName })
    : '';
  return `${item.flowName} · ${item.nodeName}${initiator}`;
}

function goDoneList() {
  void router.push({ name: 'tasks', params: { kind: 'done' } });
}

const removeChanged = events.on('messages:changed', scheduleUnreadRefresh);
const removeReceived = events.on('message:received', scheduleUnreadRefresh);
const removeResume = events.on('app:resume', () => void reload());
const removeNetwork = events.on('network:change', (online) => {
  if (online) void reload();
});

onMounted(() => void reload());
// 首页被 KeepAlive 缓存：再次回到前台时重算数字，避免办理/已读后仍是旧值。
// 首次激活与 onMounted 重复，直接跳过，只保留「返回首页」这一种刷新。
onActivated(() => {
  if (!activatedOnce) {
    activatedOnce = true;
    return;
  }
  void reload();
});
onUnmounted(() => {
  disposed = true;
  if (unreadTimer) clearTimeout(unreadTimer);
  unreadTimer = undefined;
  removeChanged();
  removeReceived();
  removeResume();
  removeNetwork();
});
</script>

<template>
  <MudPage :title="appName">
    <MudPullRefresh
      v-model:loading="refreshing"
      :disabled="!network.online"
      @refresh="reload"
    >
      <div class="home">
        <section class="identity">
          <span class="identity__avatar">
            <img
              v-if="avatarSrc"
              :src="avatarSrc"
              :alt="t('pages.app.common.userAvatar')"
            />
            <Icon v-else name="user-o" size="26" />
          </span>
          <div class="identity__texts">
            <p class="identity__greeting">{{ greeting }}</p>
            <h2 class="identity__name">{{ displayName }}</h2>
            <p class="identity__dept">
              {{ session.userInfo?.deptName || t('pages.app.common.noDept') }}
            </p>
          </div>
        </section>

        <div v-if="!ready" class="home__skeleton">
          <MudSkeleton :rows="1" variant="card" />
          <MudSkeleton :rows="4" avatar />
        </div>

        <MudErrorState
          v-else-if="allFailed"
          :message="fatalMessage"
          :offline="!network.online"
          @retry="reload"
        />

        <template v-else>
          <section class="stats" :aria-label="t('pages.app.home.statsAria')">
            <ul class="stats__list">
              <li v-for="item in statItems" :key="item.key" class="stat">
                <RouterLink class="stat__link" :to="item.to">
                  <span class="stat__label">{{ item.label }}</span>
                  <strong
                    class="stat__value"
                    :class="{ 'is-error': !!stats[item.key].error }"
                  >
                    {{ statText(item.key) }}
                  </strong>
                </RouterLink>
                <p
                  v-if="stats[item.key].error"
                  class="stat__error"
                  role="status"
                >
                  {{ stats[item.key].error }}
                </p>
                <button
                  v-if="stats[item.key].error"
                  class="stat__retry"
                  type="button"
                  :aria-label="
                    t('pages.app.home.retryAria', { label: item.label })
                  "
                  @click="retryStat(item.key)"
                >
                  {{ t('pages.app.home.retry') }}
                </button>
              </li>
            </ul>
          </section>

          <MudSectionTitle :title="t('pages.app.home.quickEntries')" />
          <p v-if="entryError" class="section-error" role="status">
            <span>{{ entryError }}</span>
            <button
              class="section-error__retry"
              type="button"
              :aria-label="t('pages.app.home.reloadEntriesAria')"
              @click="loadEntries"
            >
              {{ t('pages.app.home.retry') }}
            </button>
          </p>
          <nav
            v-else-if="shortcuts.length"
            class="entries"
            :aria-label="t('pages.app.home.quickEntriesAria')"
          >
            <RouterLink
              v-for="item in shortcuts"
              :key="entryKey(item)"
              class="entry"
              :to="item.to"
            >
              <span
                class="entry__icon"
                :style="{ '--entry-color': item.color }"
              >
                <Icon :name="item.icon" size="22" />
              </span>
              <span class="entry__title">{{ item.title }}</span>
            </RouterLink>
          </nav>
          <MudEmptyState
            v-else
            :description="t('pages.app.home.noEntriesDesc')"
            icon="apps-o"
            :title="t('pages.app.home.noEntriesTitle')"
          />

          <MudSectionTitle
            :action="t('pages.app.home.viewAll')"
            :title="t('pages.app.home.recent')"
            @action="goDoneList"
          />
          <p
            v-if="recentError && !recent.length"
            class="section-error"
            role="status"
          >
            <span>{{ recentError }}</span>
            <button
              class="section-error__retry"
              type="button"
              :aria-label="t('pages.app.home.reloadRecentAria')"
              @click="loadRecent"
            >
              {{ t('pages.app.home.retry') }}
            </button>
          </p>
          <div v-else-if="recent.length" class="recent">
            <MudListItem
              v-for="item in recent"
              :key="item.id"
              icon="passed"
              :subtitle="subtitleOf(item)"
              :title="item.title"
              :to="{
                name: 'task-detail',
                params: { kind: 'done', taskId: item.id },
              }"
            >
              <template #meta>
                <span class="recent__time">
                  {{ formatDateTime(item.createTime) }}
                </span>
              </template>
            </MudListItem>
          </div>
          <MudEmptyState
            v-else
            :description="t('pages.app.home.noRecentDesc')"
            icon="records-o"
            :title="t('pages.app.home.noRecentTitle')"
          />
        </template>
      </div>
    </MudPullRefresh>
  </MudPage>
</template>

<style scoped>
.home {
  display: grid;
  gap: var(--mud-space-3);
  padding: var(--mud-space-3) 0 var(--mud-space-6);
}

/* MudSectionTitle 自带页面留白，内容块统一自己加左右 gutter，避免双重缩进 */
.home__skeleton,
.identity,
.stats,
.entries,
.recent,
.section-error {
  margin: 0 var(--mud-mobile-page-gutter);
}

.home__skeleton {
  display: grid;
  gap: var(--mud-space-3);
}

.identity {
  display: flex;
  gap: var(--mud-space-3);
  align-items: center;
  padding: var(--mud-space-4);
  background: var(--mud-color-surface);
  border: 1px solid var(--mud-color-border);
  border-radius: var(--mud-radius-lg);
}

.identity__avatar {
  display: inline-flex;
  flex: 0 0 48px;
  align-items: center;
  justify-content: center;
  height: 48px;
  overflow: hidden;
  color: var(--mud-color-primary);
  background: var(--mud-color-primary-soft);
  border-radius: var(--mud-radius-full);
}

.identity__avatar img {
  width: 100%;
  height: 100%;
  object-fit: cover;
}

.identity__texts {
  display: grid;
  gap: 2px;
  min-width: 0;
}

.identity__greeting {
  margin: 0;
  font-size: var(--mud-font-size-xs);
  color: var(--mud-color-text-tertiary);
}

.identity__name {
  margin: 0;
  overflow: hidden;
  text-overflow: ellipsis;
  font-size: var(--mud-font-size-xl);
  font-weight: var(--mud-font-weight-semibold);
  line-height: var(--mud-line-height-tight);
  color: var(--mud-color-text);
  white-space: nowrap;
}

.identity__dept {
  margin: 0;
  overflow: hidden;
  text-overflow: ellipsis;
  font-size: var(--mud-font-size-sm);
  color: var(--mud-color-text-secondary);
  white-space: nowrap;
}

.stats {
  background: var(--mud-color-surface);
  border: 1px solid var(--mud-color-border);
  border-radius: var(--mud-radius-lg);
}

.stats__list {
  display: grid;
  grid-template-columns: repeat(3, minmax(0, 1fr));
  padding: 0;
  margin: 0;
  list-style: none;
}

.stat {
  display: grid;
  gap: var(--mud-space-1);
  align-content: start;
  padding: var(--mud-space-4) var(--mud-space-3);
}

.stat + .stat {
  border-left: 1px solid var(--mud-color-border);
}

.stat__link {
  display: grid;
  gap: var(--mud-space-1);
  min-height: var(--mud-mobile-touch-target);
  color: inherit;
  text-decoration: none;
}

.stat__label {
  font-size: var(--mud-font-size-sm);
  color: var(--mud-color-text-secondary);
}

.stat__value {
  font-size: var(--mud-font-size-3xl);
  font-weight: var(--mud-font-weight-semibold);
  line-height: var(--mud-line-height-tight);
  color: var(--mud-color-text);
}

.stat__value.is-error {
  color: var(--mud-color-text-disabled);
}

.stat__error {
  margin: 0;
  font-size: var(--mud-font-size-xs);
  line-height: var(--mud-line-height-base);
  color: var(--mud-color-danger-text);
}

.stat__retry {
  justify-self: start;
  min-height: var(--mud-mobile-touch-target);
  padding: 0 var(--mud-space-2);
  font-size: var(--mud-font-size-sm);
  color: var(--mud-color-primary);
  background: none;
  border: 0;
}

.entries {
  display: grid;
  grid-template-columns: repeat(4, minmax(0, 1fr));
  gap: var(--mud-space-2) var(--mud-space-1);
}

.entry {
  display: flex;
  flex-direction: column;
  gap: var(--mud-space-2);
  align-items: center;
  min-height: var(--mud-mobile-touch-target);
  padding: var(--mud-space-2) 0;
  color: inherit;
  text-decoration: none;
}

.entry__icon {
  display: inline-flex;
  align-items: center;
  justify-content: center;
  width: 44px;
  height: 44px;
  color: var(--entry-color);
  background: color-mix(in srgb, var(--entry-color) 14%, transparent);
  border-radius: var(--mud-radius-lg);
}

.entry__title {
  max-width: 100%;
  overflow: hidden;
  text-overflow: ellipsis;
  font-size: var(--mud-font-size-xs);
  color: var(--mud-color-text-secondary);
  text-align: center;
  white-space: nowrap;
}

.section-error {
  display: flex;
  flex-wrap: wrap;
  gap: var(--mud-space-2);
  align-items: center;
  padding: var(--mud-space-3) var(--mud-space-4);
  font-size: var(--mud-font-size-sm);
  line-height: var(--mud-line-height-base);
  color: var(--mud-color-danger-text);
  background: var(--mud-color-danger-soft);
  border-radius: var(--mud-radius-lg);
}

.section-error__retry {
  min-height: var(--mud-mobile-touch-target);
  padding: 0 var(--mud-space-2);
  font-size: var(--mud-font-size-sm);
  color: var(--mud-color-primary);
  background: none;
  border: 0;
}

.recent {
  overflow: hidden;
  background: var(--mud-color-surface);
  border: 1px solid var(--mud-color-border);
  border-radius: var(--mud-radius-lg);
}

.recent :deep(.mud-list-item) {
  border-radius: 0;
}

.recent :deep(.mud-list-item + .mud-list-item) {
  border-top: 1px solid var(--mud-color-border);
}

.recent__time {
  font-size: var(--mud-font-size-xs);
  color: var(--mud-color-text-tertiary);
}
</style>
