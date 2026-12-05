<script setup lang="ts">
import type { DocumentCategory } from '@/api/document/model';
import type { SearchField, SearchFormInstance } from '@/components/table';

import { computed, ref, useTemplateRef } from 'vue';

import { documentTagList } from '@/api/document';
import { SearchForm } from '@/components/table';
import DocumentCategorySelect from '@/views/document/components/document-category-select.vue';
import { Select } from 'antdv-next';

const props = defineProps<{
  categories: DocumentCategory[];
  tagOptions: { label: string; value: string }[];
}>();

const emit = defineEmits<{
  reset: [];
  submit: [record: Record<string, any>];
}>();

const tagLoading = ref(false);
const remoteTagOptions = ref<{ label: string; value: string }[]>([]);

/** 已选项始终合并本地初始选项；搜索结果只覆盖远端部分，避免选中后标签名丢失。 */
const tagSelectOptions = computed(() => {
  const merged = new Map(props.tagOptions.map((item) => [item.value, item]));
  for (const item of remoteTagOptions.value) {
    merged.set(item.value, item);
  }
  return [...merged.values()];
});

async function handleTagSearch(keyword: string) {
  const trimmed = keyword.trim();
  if (!trimmed) {
    remoteTagOptions.value = [];
    return;
  }
  tagLoading.value = true;
  try {
    const result = await documentTagList({
      keyword: trimmed,
      pageNum: 1,
      pageSize: 50,
    });
    remoteTagOptions.value = (result?.rows ?? []).map((item) => ({
      label: item.name,
      value: String(item.id),
    }));
  } catch {
    remoteTagOptions.value = [];
  } finally {
    tagLoading.value = false;
  }
}

const fields: SearchField[] = [
  {
    label: 'pages.document.list.category',
    name: 'categoryId',
    type: 'slot',
    defaultValue: 'ALL',
    alwaysVisible: true,
  },
  {
    label: 'pages.document.list.tags',
    name: 'tagIds',
    type: 'slot',
    defaultValue: [],
  },
  {
    label: 'pages.common.status',
    name: 'status',
    type: 'select',
    options: [
      { label: 'pages.document.list.statusDraft', value: 'Draft' },
      { label: 'pages.document.list.statusPublished', value: 'Published' },
      { label: 'pages.document.list.statusArchived', value: 'Archived' },
    ],
  },
];

const formRef = useTemplateRef<SearchFormInstance>('formRef');

function getValues() {
  return formRef.value?.getValues() ?? {};
}

function resetFields() {
  formRef.value?.resetFields();
}

defineExpose({ getValues, resetFields });
</script>

<template>
  <SearchForm
    ref="formRef"
    :fields="fields"
    :keyword="{ placeholder: 'pages.document.list.keywordPlaceholder' }"
    @reset="emit('reset')"
    @submit="emit('submit', $event)"
  >
    <template #field-categoryId="{ model }">
      <DocumentCategorySelect
        v-model:value="model.categoryId"
        :categories="categories"
        mode="filter"
      />
    </template>
    <template #field-tagIds="{ model }">
      <Select
        v-model:value="model.tagIds"
        allow-clear
        class="w-full"
        :filter-option="false"
        :loading="tagLoading"
        mode="multiple"
        :options="tagSelectOptions"
        :placeholder="$t('pages.document.list.allTags')"
        show-search
        @search="handleTagSearch"
      />
    </template>
    <template #toolbar>
      <slot name="toolbar"></slot>
    </template>
  </SearchForm>
</template>
