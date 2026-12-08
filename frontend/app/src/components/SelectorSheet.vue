<script setup lang="ts">
import type {
  SelectorItem,
  SelectorMode,
  SelectorSource,
  SelectorStore,
} from '@mud/selectors';

import { computed, onBeforeUnmount, ref, shallowRef, watch } from 'vue';

import { Button, Icon, Loading } from '@/adapters/mobile-ui';
import MudEmptyState from '@/components/MudEmptyState.vue';
import MudSearchBar from '@/components/MudSearchBar.vue';
import MudSheet from '@/components/MudSheet.vue';
import { createSelectorStore } from '@mud/selectors';

const props = withDefaults(
  defineProps<{
    initialKeys?: string[];
    maxSelect?: number;
    mode?: SelectorMode;
    modelValue: boolean;
    pageSize?: number;
    source: SelectorSource;
    title?: string;
  }>(),
  {
    initialKeys: () => [],
    maxSelect: 0,
    mode: 'multiple',
    pageSize: 20,
    title: '',
  },
);

const emit = defineEmits<{
  finish: [items: SelectorItem[], keys: string[]];
  'update:modelValue': [value: boolean];
}>();

const store = shallowRef<SelectorStore>();
const sentinel = ref<HTMLElement | null>(null);
/** 触底加载用 IntersectionObserver；不支持时退回「加载更多」按钮。 */
const canObserve = typeof IntersectionObserver !== 'undefined';
let observer: IntersectionObserver | undefined;

const rows = computed<SelectorItem[]>(() => store.value?.rows.value ?? []);
const selectedKeys = computed<string[]>(
  () => store.value?.selectedKeys.value ?? [],
);
const selectedCount = computed(() => selectedKeys.value.length);
const hasMore = computed(() => store.value?.hasMore.value ?? false);
const loading = computed(() => store.value?.loading.value ?? false);
const error = computed(() => store.value?.error.value ?? '');
const keyword = computed({
  get: () => store.value?.keyword.value ?? '',
  set: (value: string) => store.value?.setKeyword(value),
});

function ensureStore(): SelectorStore {
  if (!store.value) {
    store.value = createSelectorStore({
      append: true,
      maxSelect: props.maxSelect,
      mode: props.mode,
      pageSize: props.pageSize,
      source: props.source,
    });
  }
  return store.value;
}

function observeSentinel(element: HTMLElement | null) {
  if (!canObserve || !element) {
    return;
  }
  // sentinel 随列表增删重建，重建前先断开旧观察器，避免同一页被重复触发加载
  disconnect();
  observer = new IntersectionObserver((entries) => {
    if (entries.some((entry) => entry.isIntersecting)) {
      void loadMore();
    }
  });
  observer.observe(element);
}

function disconnect() {
  observer?.disconnect();
  observer = undefined;
}

async function loadMore() {
  const current = store.value;
  if (!current || current.loading.value || !current.hasMore.value) {
    return;
  }
  await current.setPage(current.pageNum.value + 1);
}

async function open() {
  const current = ensureStore();
  current.reset();
  current.setSelected(props.initialKeys);
  await Promise.all([current.search(), current.loadGroups()]);
  await current.resolveMissing();
}

function onSheetUpdate(value: boolean) {
  if (!value) {
    close();
    return;
  }
  if (!props.modelValue) {
    emit('update:modelValue', true);
  }
}

function close() {
  disconnect();
  emit('update:modelValue', false);
}

function finish() {
  const current = store.value;
  if (!current) {
    close();
    return;
  }
  emit('finish', current.items.value, [...current.selectedKeys.value]);
  close();
}

async function pick(item: SelectorItem) {
  const current = store.value;
  if (!current) {
    return;
  }
  if (!current.toggle(item)) {
    return;
  }
  if (props.mode === 'single') {
    finish();
  }
}

watch(
  () => props.modelValue,
  (value) => {
    if (value) {
      void open();
    } else {
      disconnect();
    }
  },
  { immediate: true },
);

// sentinel 在首屏列表渲染完成后才出现，用 watch 跟随元素生命周期挂载/重建观察器，
// 避免 open() 的 await 期间元素不存在导致观察器永远挂不上
watch(sentinel, (element) => {
  observeSentinel(element);
});

onBeforeUnmount(() => {
  disconnect();
  store.value?.destroy();
  store.value = undefined;
});
</script>

<template>
  <MudSheet
    :model-value="modelValue"
    :title="title"
    @update:model-value="onSheetUpdate"
  >
    <MudSearchBar
      :model-value="keyword"
      :placeholder="$t('pages.components.selector.searchName')"
      @search="store?.search()"
      @update:model-value="keyword = $event"
    />

    <p v-if="error" class="selector-sheet__error" role="alert">
      {{ error }}
      <button type="button" @click="store?.search()">
        {{ $t('pages.components.selector.retry') }}
      </button>
    </p>

    <div
      v-else-if="loading && rows.length === 0"
      class="selector-sheet__loading"
    >
      <Loading size="24px" />
    </div>

    <div v-else-if="rows.length" class="selector-sheet__list">
      <button
        v-for="item in rows"
        :key="item.key"
        class="selector-sheet__item"
        :class="{ 'is-selected': selectedKeys.includes(item.key) }"
        :disabled="
          store?.limitReached.value && !selectedKeys.includes(item.key)
        "
        type="button"
        @click="pick(item)"
      >
        <span class="selector-sheet__label">
          {{ item.label }}
          <small v-if="item.description">{{ item.description }}</small>
        </span>
        <Icon v-if="selectedKeys.includes(item.key)" name="success" size="16" />
      </button>
      <div ref="sentinel" class="selector-sheet__sentinel">
        <Loading v-if="loading" size="20px" />
        <button
          v-else-if="hasMore && !canObserve"
          type="button"
          @click="loadMore"
        >
          {{ $t('pages.components.selector.loadMore') }}
        </button>
      </div>
    </div>

    <MudEmptyState
      v-else-if="!loading"
      :description="$t('pages.components.selector.emptyHandler')"
      icon="search"
      :title="$t('pages.components.selector.emptyTitle')"
    />

    <Button
      v-if="mode === 'multiple'"
      block
      class="selector-sheet__done"
      type="primary"
      @click="finish"
    >
      {{ $t('pages.components.selector.done') }}
      <template v-if="selectedCount">（{{ selectedCount }}）</template>
    </Button>
  </MudSheet>
</template>

<style scoped>
.selector-sheet__list {
  display: flex;
  flex-direction: column;
  gap: var(--mud-space-2);
  margin-top: var(--mud-space-3);
}

.selector-sheet__item {
  display: flex;
  gap: var(--mud-space-2);
  align-items: center;
  justify-content: space-between;
  width: 100%;
  min-height: var(--mud-mobile-touch-target);
  padding: 0 var(--mud-space-3);
  font-size: var(--mud-font-size-medium);
  color: var(--mud-color-text);
  text-align: left;
  background: var(--mud-color-surface-sunken);
  border: 1px solid transparent;
  border-radius: var(--mud-radius-md);
}

.selector-sheet__item.is-selected {
  color: var(--mud-color-primary);
  background: var(--mud-color-primary-soft);
  border-color: var(--mud-color-primary);
}

.selector-sheet__label {
  display: flex;
  flex-direction: column;
  gap: 2px;
  min-width: 0;
}

.selector-sheet__label small {
  overflow: hidden;
  text-overflow: ellipsis;
  font-size: var(--mud-font-size-sm);
  color: var(--mud-color-text-tertiary);
  white-space: nowrap;
}

.selector-sheet__sentinel {
  display: flex;
  justify-content: center;
  padding: var(--mud-space-3) 0;
}

.selector-sheet__loading {
  display: flex;
  justify-content: center;
  padding: var(--mud-space-6) 0;
}

.selector-sheet__error {
  margin: var(--mud-space-3) 0 0;
  font-size: var(--mud-font-size-sm);
  line-height: var(--mud-line-height-base);
  color: var(--mud-color-danger);
}

.selector-sheet__error button {
  min-height: var(--mud-mobile-touch-target);
  padding: 0 var(--mud-space-2);
  font-size: var(--mud-font-size-sm);
  color: var(--mud-color-primary);
  background: none;
  border: 0;
}

.selector-sheet__done {
  margin-top: var(--mud-space-4);
}
</style>
