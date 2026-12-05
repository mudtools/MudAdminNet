<script setup lang="ts">
import type { DocumentCategory } from '@/api/document/model';
import type { CategorySelectOption } from '@/views/document/shared';

import { computed } from 'vue';

import {
  categorySelectOptions,
  excludeCategorySubtree,
} from '@/views/document/shared';
import { IconifyIcon } from '@mud/ui/icons';
import { useI18n } from '@mud/ui/locales';
import { TreeSelect } from 'antdv-next';

defineOptions({ name: 'DocumentCategorySelect' });

const props = withDefaults(
  defineProps<{
    /** 仅 filter 模式生效；form 模式不提供清空 */
    allowClear?: boolean;
    categories?: DocumentCategory[];
    disabled?: boolean;
    /** 编辑分类时排除自身及子树，避免把节点挂到自己的下级 */
    excludeId?: null | string;
    loading?: boolean;
    /**
     * filter：搜索栏筛选，追加「全部分类」兜底项；
     * form：表单选择，仅展示分类树。
     */
    mode?: 'filter' | 'form';
    placeholder?: string;
    value?: string;
  }>(),
  {
    allowClear: false,
    categories: () => [],
    disabled: false,
    excludeId: null,
    loading: false,
    mode: 'form',
    placeholder: '',
    value: '',
  },
);

const emit = defineEmits<{ 'update:value': [value: string | undefined] }>();

const { t } = useI18n() as unknown as {
  t: (key: string, params?: Record<string, unknown>) => string;
};

/** 「全部分类」固定图标；未配置图标的分类用文件夹兜底，保证下拉项左侧对齐 */
const ALL_CATEGORY_ICON = 'mdi:folder-multiple-outline';
const FALLBACK_CATEGORY_ICON = 'lucide:folder-open';

const treeData = computed<CategorySelectOption[]>(() => {
  const tree = excludeCategorySubtree(props.categories, props.excludeId);
  const options = categorySelectOptions(tree);
  return props.mode === 'filter'
    ? [
        {
          icon: ALL_CATEGORY_ICON,
          label: t('pages.document.components.allCategories'),
          value: 'ALL',
        },
        ...options,
      ]
    : options;
});

const resolvedPlaceholder = computed(
  () =>
    props.placeholder ||
    (props.mode === 'filter'
      ? t('pages.document.components.allCategories')
      : t('pages.document.components.selectCategory')),
);
</script>

<template>
  <TreeSelect
    class="w-full"
    :allow-clear="allowClear"
    :disabled="disabled"
    :loading="loading"
    :placeholder="resolvedPlaceholder"
    :tree-data="treeData"
    tree-default-expand-all
    :value="value"
    @update:value="emit('update:value', $event)"
  >
    <template #treeTitleRender="{ icon, label }">
      <span class="inline-flex items-center gap-2">
        <IconifyIcon
          class="text-muted-foreground size-4 shrink-0"
          :icon="icon || FALLBACK_CATEGORY_ICON"
        />
        <span>{{ label }}</span>
      </span>
    </template>
  </TreeSelect>
</template>
