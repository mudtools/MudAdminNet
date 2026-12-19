<script setup lang="ts">
import type { MobileTaskSummary, TaskKind } from '@/types/mobile';

import { computed, onBeforeUnmount, ref, watch } from 'vue';
import { useRoute, useRouter } from 'vue-router';

import { List } from '@/adapters/mobile-ui';
import MudEmptyState from '@/components/MudEmptyState.vue';
import MudErrorState from '@/components/MudErrorState.vue';
import MudListItem from '@/components/MudListItem.vue';
import MudPage from '@/components/MudPage.vue';
import MudPullRefresh from '@/components/MudPullRefresh.vue';
import MudSearchBar from '@/components/MudSearchBar.vue';
import MudSegmented from '@/components/MudSegmented.vue';
import MudSkeleton from '@/components/MudSkeleton.vue';
import { $t as t } from '@/locales';
import { useDictOptions } from '@/utils/dict';
import { errorMessage } from '@/utils/errors';
import { formatDateTime } from '@/utils/format';
import { useAppEventBus, useNetwork, useProjection } from '@/utils/inject';
import { DictEnum } from '@mud/foundation';

const route = useRoute();
const router = useRouter();
const projection = useProjection();
const network = useNetwork();
const events = useAppEventBus();
const kind = computed<TaskKind>(() => {
  const value = String(route.params.kind);
  return value === 'copy' || value === 'done' ? value : 'wait';
});
/** 待办/抄送/已办取值即路由 kind，展示文案集中在字典 */
const scopeOptions = useDictOptions(DictEnum.WF_TASK_SCOPE);
const tabs = computed(() =>
  scopeOptions.value.map((item) => ({
    label: item.label,
    value: String(item.value),
  })),
);
const kindModel = computed({
  get: () => kind.value,
  set: (value: number | string) => {
    const next = String(value);
    if (next === kind.value) return;
    void router.replace({ name: 'tasks', params: { kind: next } });
  },
});
const items = ref<MobileTaskSummary[]>([]);
const loading = ref(false);
const refreshing = ref(false);
const finished = ref(false);
const loadError = ref('');
const keyword = ref('');
const appliedKeyword = ref('');
const pageNum = ref(1);
const pageSize = 15;
let requestSequence = 0;
let searchTimer: ReturnType<typeof setTimeout> | undefined;

function subtitleOf(item: MobileTaskSummary) {
  const initiator = item.createByName
    ? t('pages.app.tasks.list.initiatorSuffix', { name: item.createByName })
    : '';
  return `${item.flowName} · ${item.nodeName}${initiator}`;
}

async function load(reset = false, preserve = false) {
  if (!reset && (loading.value || finished.value)) return;
  if (!network.online) {
    loadError.value = t('pages.app.common.networkOffline');
    loading.value = false;
    refreshing.value = false;
    return;
  }
  if (reset) {
    requestSequence += 1;
    pageNum.value = 1;
    finished.value = false;
    // preserve：回到前台/恢复网络时保留旧数据，避免列表闪空与滚动位置丢失
    if (!preserve) items.value = [];
  }
  const sequence = ++requestSequence;
  const requestedKind = kind.value;
  const requestedPage = pageNum.value;
  loading.value = true;
  loadError.value = '';
  try {
    const page = await projection.list(requestedKind, {
      keyword: appliedKeyword.value || undefined,
      pageNum: requestedPage,
      pageSize,
    });
    if (sequence !== requestSequence || requestedKind !== kind.value) return;
    items.value = reset ? page.items : [...items.value, ...page.items];
    pageNum.value = requestedPage + 1;
    finished.value = items.value.length >= page.total;
  } catch (reason) {
    if (sequence !== requestSequence) return;
    loadError.value = errorMessage(reason);
    finished.value = false;
  } finally {
    if (sequence === requestSequence) {
      loading.value = false;
      refreshing.value = false;
    }
  }
}

watch(keyword, (value) => {
  if (searchTimer) clearTimeout(searchTimer);
  searchTimer = setTimeout(() => {
    const next = value.trim();
    if (next === appliedKeyword.value) return;
    appliedKeyword.value = next;
    void load(true);
  }, 300);
});

const removeResume = events.on('app:resume', () => void load(true, true));
const removeNetwork = events.on('network:change', (online) => {
  if (online && loadError.value) void load(true, true);
});
watch(kind, () => void load(true), { immediate: true });
onBeforeUnmount(() => {
  requestSequence += 1;
  if (searchTimer) clearTimeout(searchTimer);
  removeResume();
  removeNetwork();
});
</script>

<template>
  <MudPage :title="t('pages.app.tasks.list.title')">
    <div class="task-toolbar">
      <MudSearchBar
        v-model="keyword"
        :placeholder="t('pages.app.tasks.list.searchPlaceholder')"
      />
      <MudSegmented v-model="kindModel" :options="tabs" />
    </div>

    <MudPullRefresh
      v-model:loading="refreshing"
      :disabled="!network.online"
      @refresh="load(true)"
    >
      <List
        v-model:loading="loading"
        :error="!!loadError && items.length > 0"
        :error-text="loadError || t('pages.app.tasks.list.loadFailed')"
        :finished="finished"
        :immediate-check="false"
        @load="load()"
      >
        <div v-if="items.length" class="task-list">
          <MudListItem
            v-for="item in items"
            :key="`${kind}-${item.id}`"
            :subtitle="subtitleOf(item)"
            :title="item.title"
            :to="{ name: 'task-detail', params: { kind, taskId: item.id } }"
            :unread="kind === 'copy' && item.unread"
          >
            <template #meta>
              <span class="task-list__time">
                {{ formatDateTime(item.createTime) }}
              </span>
            </template>
          </MudListItem>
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
          :description="
            appliedKeyword
              ? t('pages.app.tasks.list.emptySearch')
              : t('pages.app.tasks.list.emptyDefault')
          "
          icon="todo-list-o"
          :title="t('pages.app.tasks.list.emptyTitle')"
        />
        <template #finished>
          <span v-if="items.length" class="task-list__end">
            {{ t('pages.app.tasks.list.noMore') }}
          </span>
        </template>
      </List>
    </MudPullRefresh>
  </MudPage>
</template>

<style scoped>
.task-toolbar {
  display: grid;
  gap: var(--mud-space-3);
  padding: var(--mud-space-3) var(--mud-mobile-page-gutter);
}

.task-list {
  margin: 0 var(--mud-mobile-page-gutter);
  overflow: hidden;
  background: var(--mud-color-surface);
  border-radius: var(--mud-radius-lg);
}

.task-list :deep(.mud-list-item + .mud-list-item) {
  border-top: 1px solid var(--mud-color-border);
  border-radius: 0;
}

.task-list :deep(.mud-list-item:first-child) {
  border-radius: var(--mud-radius-lg) var(--mud-radius-lg) 0 0;
}

.task-list :deep(.mud-list-item:last-child) {
  border-radius: 0 0 var(--mud-radius-lg) var(--mud-radius-lg);
}

.task-list :deep(.mud-list-item:only-child) {
  border-radius: var(--mud-radius-lg);
}

.task-list__time {
  font-size: var(--mud-font-size-xs);
  color: var(--mud-color-text-tertiary);
}

.task-list__end {
  display: block;
  padding: var(--mud-space-4);
  font-size: var(--mud-font-size-xs);
  color: var(--mud-color-text-tertiary);
  text-align: center;
}
</style>
