<!--
  发起中心工具栏（纯展示）：搜索、快捷统计徽标、分类 Tab（超出折叠）。
  统计跳转由宿主 openTaskList 决定，未注入时只读。
-->
<script setup lang="ts">
import type { WorkflowTaskListKind } from '../../api.js';
import type { StartCategoryTab } from '../composables/use-start-catalog.js';

import { computed, ref } from 'vue';

import { DownOutlined, SearchOutlined } from '@antdv-next/icons';
import { Badge, Button, Input } from 'antdv-next';

export interface StartStatItem {
  count: number;
  kind: WorkflowTaskListKind;
  label: string;
}

const props = defineProps<{
  activeTab: string;
  keyword: string;
  stats: StartStatItem[];
  tabs: StartCategoryTab[];
  taskListEnabled?: boolean;
}>();

const emit = defineEmits<{
  selectTab: [key: string];
  statClick: [kind: WorkflowTaskListKind];
  'update:keyword': [value: string];
}>();

const expanded = ref(false);
const visibleTabs = computed(() =>
  expanded.value ? props.tabs : props.tabs.slice(0, 8),
);
const canExpand = computed(() => props.tabs.length > 8);

function statClick(kind: WorkflowTaskListKind) {
  if (props.taskListEnabled) {
    emit('statClick', kind);
  }
}
</script>

<template>
  <div class="flex flex-col gap-3">
    <div class="flex flex-wrap items-center gap-3">
      <Input
        :value="keyword"
        allow-clear
        class="max-w-xs"
        placeholder="搜索流程 / 表单 / 编码 / 分类"
        @update:value="emit('update:keyword', $event)"
      >
        <template #prefix>
          <SearchOutlined />
        </template>
      </Input>
      <div class="flex flex-wrap items-center gap-3 text-xs">
        <button
          v-for="stat in stats"
          :key="stat.kind"
          type="button"
          class="start-stat"
          :class="{ clickable: taskListEnabled && stat.count > 0 }"
          @click="statClick(stat.kind)"
        >
          <Badge :count="stat.count" :show-zero="false" :offset="[6, -2]">
            <span class="px-2 py-1">{{ stat.label }}</span>
          </Badge>
        </button>
      </div>
      <div class="flex-1" />
    </div>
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

.start-stat {
  color: var(--ant-color-text-secondary, #6b7280);
  background: transparent;
  border: none;
}

.start-stat.clickable {
  cursor: pointer;
}

.start-stat.clickable:hover {
  color: var(--ant-color-primary, #1677ff);
}
</style>
