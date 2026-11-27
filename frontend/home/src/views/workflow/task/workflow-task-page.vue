<script setup lang="ts">
import type { SearchField } from '@mud/ui/business';

import type { Component } from 'vue';

import { Page, SearchForm } from '@mud/ui/business';

defineOptions({ name: 'WorkflowTaskPage' });

withDefaults(defineProps<{ title?: string; view: Component }>(), {
  title: '任务',
});

const fields: SearchField[] = [
  { label: '流程名称', name: 'flowName' },
  { label: '当前节点', name: 'nodeName' },
  { label: '流程编码', name: 'flowCode' },
  { label: '分类', name: 'category' },
];

function handleSubmit(
  values: Record<string, any>,
  draft: Record<string, any>,
  search: () => void,
) {
  Object.assign(draft, {
    category: values.category ?? '',
    flowCode: values.flowCode ?? '',
    flowName: values.flowName ?? '',
    nodeName: values.nodeName ?? '',
  });
  search();
}
</script>

<template>
  <Page :title="title">
    <component :is="view">
      <template #filters="{ draft, reset, search }">
        <SearchForm
          :fields="fields"
          :keyword="false"
          @reset="reset"
          @submit="handleSubmit($event, draft, search)"
        />
      </template>
    </component>
  </Page>
</template>
