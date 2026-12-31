<script setup lang="ts">
import type {
  SelectorItem,
  SelectorMode,
  SelectorSource,
} from '@mud/selectors';

import { Button, Icon, Loading } from '@/adapters/mobile-ui';
import MudEmptyState from '@/components/MudEmptyState.vue';
import MudSearchBar from '@/components/MudSearchBar.vue';
import MudSheet from '@/components/MudSheet.vue';
import { useSelectorSheet } from '@/composables/use-selector-sheet';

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

const {
  canObserve,
  close,
  error,
  hasMore,
  keyword,
  limitReached,
  loadMore,
  loading,
  pick: toggleItem,
  rows,
  search,
  selectedCount,
  selectedKeys,
  setSentinel,
  snapshot,
} = useSelectorSheet(props);

function onSheetUpdate(value: boolean) {
  if (!value) {
    closeSheet();
    return;
  }
  if (!props.modelValue) {
    emit('update:modelValue', true);
  }
}

function closeSheet() {
  close();
  emit('update:modelValue', false);
}

function finish() {
  const data = snapshot();
  if (!data) {
    closeSheet();
    return;
  }
  emit('finish', data.items, data.keys);
  closeSheet();
}

function pick(item: SelectorItem) {
  if (!toggleItem(item)) {
    return;
  }
  if (props.mode === 'single') {
    finish();
  }
}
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
      @search="search"
      @update:model-value="keyword = $event"
    />

    <p v-if="error" class="selector-sheet__error" role="alert">
      {{ error }}
      <button type="button" @click="search">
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
        :disabled="limitReached && !selectedKeys.includes(item.key)"
        type="button"
        @click="pick(item)"
      >
        <span class="selector-sheet__label">
          {{ item.label }}
          <small v-if="item.description">{{ item.description }}</small>
        </span>
        <Icon v-if="selectedKeys.includes(item.key)" name="success" size="16" />
      </button>
      <div :ref="setSentinel" class="selector-sheet__sentinel">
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
