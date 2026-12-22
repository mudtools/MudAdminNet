<!--
  发起中心工具栏（纯展示）：左侧分类 Tab（超出折叠），右侧搜索框与搜索按钮。
  状态统计入口在页头 extra 区，由发起中心在 Page 中渲染。
-->
<script setup lang="ts">
import type { StartCategoryTab } from '../composables/use-start-catalog.js';

import { computed, ref } from 'vue';

import { DownOutlined, SearchOutlined } from '@antdv-next/icons';
import { Button, Input } from 'antdv-next';

const props = defineProps<{
  activeTab: string;
  keyword: string;
  tabs: StartCategoryTab[];
}>();

const emit = defineEmits<{
  selectTab: [key: string];
  'update:keyword': [value: string];
}>();

const expanded = ref(false);
const visibleTabs = computed(() =>
  expanded.value ? props.tabs : props.tabs.slice(0, 8),
);
const canExpand = computed(() => props.tabs.length > 8);

/** 点击搜索按钮：应用当前输入过滤（过滤本身已随输入实时生效） */
function onSearch() {
  emit('update:keyword', props.keyword);
}
</script>

<template>
  <div class="flex flex-wrap items-center gap-3">
    <div class="flex flex-wrap items-center gap-2">
      <button
        v-for="tab in visibleTabs"
        :key="tab.key"
        type="button"
        class="start-tab"
        :class="{ active: activeTab === tab.key }"
        @click="emit('selectTab', tab.key)"
      >
        {{ tab.label }}
      </button>
      <Button
        v-if="canExpand"
        size="small"
        type="link"
        @click="expanded = !expanded"
      >
        {{ expanded ? '收起' : '更多' }}
        <DownOutlined />
      </Button>
    </div>
    <div class="ml-auto flex items-center gap-2">
      <Input
        :value="keyword"
        allow-clear
        class="w-64"
        placeholder="搜索流程 / 表单 / 编码 / 分类"
        @update:value="emit('update:keyword', $event)"
      >
        <template #prefix>
          <SearchOutlined />
        </template>
      </Input>
      <Button type="primary" @click="onSearch">搜索</Button>
    </div>
  </div>
</template>

<style scoped>
.start-tab {
  padding: 4px 12px;
  font-size: 13px;
  color: var(--ant-color-text-secondary, #6b7280);
  cursor: pointer;
  background: transparent;
  border: none;
  border-radius: 999px;
}

.start-tab:hover {
  background: var(--ant-color-fill-tertiary, #f3f4f6);
}

.start-tab.active {
  font-weight: 600;
  color: var(--ant-color-primary, #1677ff);
  background: var(--ant-color-primary-bg, #e6f4ff);
}
</style>
