<script setup lang="ts">
import type { Component } from 'vue';

import type {
  ToolFilterState,
  ToolGrantStateFilter,
  ToolSortKey,
} from './tool-filter';

import { computed, onBeforeUnmount, ref, watch } from 'vue';

import {
  ApiOutlined,
  AppstoreOutlined,
  ClusterOutlined,
  CodeOutlined,
  EllipsisOutlined,
  FileSearchOutlined,
  ThunderboltOutlined,
} from '@antdv-next/icons';
import { useI18n } from '@mud/ui/locales';
import { Button, Dropdown, Input, Select, Tag } from 'antdv-next';

import {
  ALL_CATEGORY,
  ALL_EFFECT,
  GRANT_STATE_FILTERS,
  MORE_CATEGORY_CODES,
  normalizeToolFilters,
  QUICK_CATEGORY_CODES,
  TOOL_SORT_KEYS,
} from './tool-filter';
import { categoryLabel } from './tool-labels';

defineOptions({ name: 'ToolFilterBar' });

const props = defineProps<{
  categoryCounts: Record<string, number>;
  effectKinds: string[];
  filters: ToolFilterState;
}>();

const emit = defineEmits<{
  'update:filters': [value: ToolFilterState];
}>();

/** 来源 chips 图标：与卡片视图工具图标体系一致，key 为来源大类码 */
const CATEGORY_ICONS: Record<string, Component> = {
  [ALL_CATEGORY]: AppstoreOutlined,
  builtin: CodeOutlined,
  business: ApiOutlined,
  mcp: ClusterOutlined,
  retrieval: FileSearchOutlined,
  skill: ThunderboltOutlined,
};

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};

const GRANT_STATE_LABEL_KEYS: Record<ToolGrantStateFilter, string> = {
  all: 'pages.ai.tool.grantState.all',
  grantFree: 'pages.ai.tool.grantState.grantFree',
  granted: 'pages.ai.tool.grantState.granted',
  invalidOnly: 'pages.ai.tool.grantState.invalidOnly',
  superAdminOnly: 'pages.ai.tool.grantState.superAdminOnly',
};

const SORT_LABEL_KEYS: Record<ToolSortKey, string> = {
  default: 'pages.ai.tool.sort.default',
  nameAsc: 'pages.ai.tool.sort.nameAsc',
  pendingFirst: 'pages.ai.tool.sort.pendingFirst',
};

const quickCategories: string[] = [ALL_CATEGORY, ...QUICK_CATEGORY_CODES];
const moreCategories: string[] = [...MORE_CATEGORY_CODES];

function patch(partial: Partial<ToolFilterState>) {
  emit(
    'update:filters',
    normalizeToolFilters({ ...props.filters, ...partial }),
  );
}

function categoryText(code: string) {
  return code === ALL_CATEGORY
    ? t('pages.ai.tool.filter.all')
    : categoryLabel(t, code);
}

function toggleCategory(code: string) {
  const next =
    code !== ALL_CATEGORY && props.filters.category === code
      ? ALL_CATEGORY
      : code;
  patch({ category: next });
}

function onGrantStateChange(value: unknown) {
  patch({ grantState: value as ToolGrantStateFilter });
}

function onEffectChange(value: unknown) {
  patch({ effect: String(value ?? ALL_EFFECT) });
}

function onSortChange(value: unknown) {
  patch({ sort: value as ToolSortKey });
}

function clearAll() {
  if (keywordTimer) {
    clearTimeout(keywordTimer);
    keywordTimer = undefined;
  }
  keywordInput.value = '';
  emit('update:filters', normalizeToolFilters(null));
}

const keywordInput = ref(props.filters.keyword);
let keywordTimer: ReturnType<typeof setTimeout> | undefined;

watch(
  () => props.filters.keyword,
  (value) => {
    if (value !== keywordInput.value) {
      keywordInput.value = value;
    }
  },
);

function flushKeyword() {
  if (keywordTimer) {
    clearTimeout(keywordTimer);
    keywordTimer = undefined;
  }
  if (props.filters.keyword !== keywordInput.value) {
    patch({ keyword: keywordInput.value });
  }
}

function handleKeywordInput(value: string) {
  keywordInput.value = value;
  if (keywordTimer) {
    clearTimeout(keywordTimer);
  }
  keywordTimer = setTimeout(() => {
    keywordTimer = undefined;
    flushKeyword();
  }, 150);
}

function clearKeyword() {
  if (keywordTimer) {
    clearTimeout(keywordTimer);
    keywordTimer = undefined;
  }
  keywordInput.value = '';
  patch({ keyword: '' });
}

onBeforeUnmount(() => {
  if (keywordTimer) {
    clearTimeout(keywordTimer);
  }
});

const grantStateChoices = computed(() =>
  GRANT_STATE_FILTERS.map((value) => ({
    label: t(GRANT_STATE_LABEL_KEYS[value]),
    value,
  })),
);

const effectChoices = computed(() => [
  { label: t('pages.ai.tool.filter.effectAll'), value: ALL_EFFECT },
  ...props.effectKinds.map((kind) => ({
    label: categoryEffectLabel(kind),
    value: kind,
  })),
]);

function categoryEffectLabel(kind: string) {
  return t(`pages.ai.tool.effect.${kind}`);
}

const sortChoices = computed(() =>
  TOOL_SORT_KEYS.map((value) => ({
    label: t(SORT_LABEL_KEYS[value]),
    value,
  })),
);

const moreCount = computed(() =>
  moreCategories.reduce(
    (sum, code) => sum + (props.categoryCounts[code] ?? 0),
    0,
  ),
);

const moreSelected = computed(() =>
  moreCategories.includes(props.filters.category),
);

const moreItems = computed(() =>
  moreCategories.map((code) => ({
    key: code,
    label: `${categoryText(code)} (${props.categoryCounts[code] ?? 0})`,
  })),
);

function handleMoreClick({ key }: { key: number | string }) {
  toggleCategory(String(key));
}

interface SummaryTag {
  clear: () => void;
  key: string;
  label: string;
}

const summaryTags = computed<SummaryTag[]>(() => {
  const values = props.filters;
  const tags: SummaryTag[] = [];
  if (values.category !== ALL_CATEGORY) {
    tags.push({
      clear: () => patch({ category: ALL_CATEGORY }),
      key: 'category',
      label: t('pages.ai.tool.filter.summarySource', {
        value: categoryText(values.category),
      }),
    });
  }
  if (values.keyword.trim()) {
    tags.push({
      clear: clearKeyword,
      key: 'keyword',
      label: t('pages.ai.tool.filter.summaryKeyword', {
        value: values.keyword.trim(),
      }),
    });
  }
  if (values.effect !== ALL_EFFECT) {
    tags.push({
      clear: () => patch({ effect: ALL_EFFECT }),
      key: 'effect',
      label: t('pages.ai.tool.filter.summaryEffect', {
        value: categoryEffectLabel(values.effect),
      }),
    });
  }
  if (values.grantState !== 'all') {
    tags.push({
      clear: () => patch({ grantState: 'all' }),
      key: 'grantState',
      label: t('pages.ai.tool.filter.summaryGrantState', {
        value: t(GRANT_STATE_LABEL_KEYS[values.grantState]),
      }),
    });
  }
  if (values.sort !== 'default') {
    tags.push({
      clear: () => patch({ sort: 'default' }),
      key: 'sort',
      label: t('pages.ai.tool.filter.summarySort', {
        value: t(SORT_LABEL_KEYS[values.sort]),
      }),
    });
  }
  return tags;
});
</script>

<template>
  <div class="bg-card flex flex-col gap-2 rounded-lg border px-3 py-2.5">
    <div
      class="flex flex-wrap items-center gap-1.5"
      data-testid="source-filter"
    >
      <span class="text-muted-foreground mr-1 text-xs">
        {{ $t('pages.ai.tool.filter.sourceLabel') }}
      </span>
      <button
        v-for="code in quickCategories"
        :key="code"
        class="cursor-pointer rounded-md border px-2 py-1 text-xs transition-colors"
        :class="
          filters.category === code
            ? 'border-primary bg-primary/10 text-primary'
            : 'border-border text-muted-foreground hover:text-foreground'
        "
        :data-category="code"
        type="button"
        @click="toggleCategory(code)"
      >
        <component
          :is="CATEGORY_ICONS[code]"
          class="mr-1 inline-block align-[-1.5px] text-[12px]"
        />
        {{ categoryText(code) }} ({{ categoryCounts[code] ?? 0 }})
      </button>
      <Dropdown
        :menu="{ items: moreItems, onClick: handleMoreClick }"
        :trigger="['click']"
      >
        <button
          class="cursor-pointer rounded-md border px-2 py-1 text-xs transition-colors"
          :class="
            moreSelected
              ? 'border-primary bg-primary/10 text-primary'
              : 'border-border text-muted-foreground hover:text-foreground'
          "
          data-testid="more-sources"
          type="button"
        >
          <EllipsisOutlined
            class="mr-1 inline-block align-[-1.5px] text-[12px]"
          />
          {{ $t('pages.ai.tool.filter.moreSources', { count: moreCount }) }}
        </button>
      </Dropdown>
    </div>

    <div class="flex flex-wrap items-center gap-2">
      <Input
        allow-clear
        class="max-w-72"
        data-testid="keyword-input"
        :placeholder="$t('pages.ai.tool.filter.keywordPlaceholder')"
        :value="keywordInput"
        @clear="clearKeyword"
        @press-enter="flushKeyword"
        @update:value="handleKeywordInput"
      />
      <Select
        class="w-44"
        data-testid="grant-state-select"
        :options="grantStateChoices"
        :value="filters.grantState"
        @update:value="onGrantStateChange"
      />
      <Select
        v-if="effectChoices.length > 1"
        class="w-36"
        data-testid="effect-select"
        :options="effectChoices"
        :value="filters.effect"
        @update:value="onEffectChange"
      />
      <Select
        class="w-36"
        data-testid="sort-select"
        :options="sortChoices"
        :value="filters.sort"
        @update:value="onSortChange"
      />
      <span class="flex-1"></span>
      <slot name="toolbar"></slot>
    </div>

    <div
      v-if="summaryTags.length > 0"
      class="flex flex-wrap items-center gap-1.5"
      data-testid="filter-summary"
    >
      <Tag
        v-for="tag in summaryTags"
        :key="tag.key"
        closable
        :data-summary-tag="tag.key"
        @close="tag.clear()"
      >
        {{ tag.label }}
      </Tag>
      <Button
        data-testid="clear-filters"
        size="small"
        type="link"
        @click="clearAll"
      >
        {{ $t('pages.common.clearFilters') }}
      </Button>
    </div>
  </div>
</template>
