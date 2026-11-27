<script setup lang="ts">
import type {
  WorkflowListItem,
  WorkflowTaskActionResult,
  WorkflowTaskPanel,
} from '../../core/index.js';

import { computed, reactive, ref, watch } from 'vue';

import { Alert, Button, Empty, Input, Space } from 'antdv-next';

import { useWorkflowTaskList } from '../composables/use-workflow-task-list.js';
import { useWorkflowContext } from '../context.js';
import TaskCard from './TaskCard.vue';
import WorkflowDetailPanel from './WorkflowDetailPanel.vue';

const props = withDefaults(
  defineProps<{
    markReadOnOpen?: boolean;
    pageSize?: number;
    panel: WorkflowTaskPanel;
    title?: string;
  }>(),
  {
    markReadOnOpen: false,
    pageSize: 10,
  },
);

const emit = defineEmits<{
  completed: [result: WorkflowTaskActionResult];
  openBusiness: [
    payload: { businessId: string; formPath: string; item: WorkflowListItem },
  ];
}>();

const context = useWorkflowContext();
const filters = ref<Record<string, unknown>>({});
const draftFilters = reactive({
  category: '',
  flowCode: '',
  flowName: '',
  nodeName: '',
});
const list = useWorkflowTaskList({
  context,
  filters,
  markReadOnOpen: props.markReadOnOpen,
  pageSize: props.pageSize,
  panel: props.panel,
});

const defaultTitles: Record<WorkflowTaskPanel, string> = {
  copies: '我的抄送',
  finished: '已办任务',
  instances: '我的申请',
  waiting: '待办任务',
};

const heading = computed(() => props.title || defaultTitles[props.panel]);

function search(): void {
  filters.value = { ...draftFilters };
}

function reset(): void {
  Object.assign(draftFilters, {
    category: '',
    flowCode: '',
    flowName: '',
    nodeName: '',
  });
  filters.value = {};
}

async function handleCompleted(
  result: WorkflowTaskActionResult,
): Promise<void> {
  emit('completed', result);
  await list.reload();
}

watch(
  () => list.selectedId.value,
  (id) => {
    if (props.markReadOnOpen && id) void list.selectItem(id);
  },
);
</script>

<template>
  <div class="flex min-h-0 flex-col gap-3">
    <!-- 默认查询区（移动端/未注入外壳时使用）；PC 端可由应用传入 SearchForm 覆盖 -->
    <slot name="filters" :draft="draftFilters" :reset="reset" :search="search">
      <div class="flex flex-wrap items-end gap-2">
        <label
          class="flex min-w-44 flex-col gap-1 text-xs text-[var(--ant-color-text-secondary)]"
        >
          流程名称
          <Input
            v-model:value="draftFilters.flowName"
            allow-clear
            placeholder="流程名称"
            @press-enter="search"
          />
        </label>
        <label
          class="flex min-w-40 flex-col gap-1 text-xs text-[var(--ant-color-text-secondary)]"
        >
          当前节点
          <Input
            v-model:value="draftFilters.nodeName"
            allow-clear
            placeholder="节点名称"
            @press-enter="search"
          />
        </label>
        <label
          class="flex min-w-40 flex-col gap-1 text-xs text-[var(--ant-color-text-secondary)]"
        >
          流程编码
          <Input
            v-model:value="draftFilters.flowCode"
            allow-clear
            placeholder="flowCode"
            @press-enter="search"
          />
        </label>
        <label
          class="flex min-w-40 flex-col gap-1 text-xs text-[var(--ant-color-text-secondary)]"
        >
          分类
          <Input
            v-model:value="draftFilters.category"
            allow-clear
            placeholder="分类 ID"
            @press-enter="search"
          />
        </label>
        <Space>
          <Button type="primary" @click="search">查询</Button>
          <Button @click="reset">重置</Button>
        </Space>
      </div>
    </slot>

    <Alert
      v-if="list.error.value"
      :message="list.error.value"
      show-icon
      type="error"
    />

    <div
      class="grid min-h-0 flex-1 grid-cols-1 gap-3 lg:grid-cols-[320px_minmax(0,1fr)]"
      style="height: min(720px, calc(100vh - 250px)); min-height: 560px"
    >
      <section
        class="flex min-h-0 flex-col rounded-lg border border-[var(--ant-color-border-secondary)] bg-[var(--ant-color-bg-container)]"
      >
        <header
          class="flex items-center justify-between border-b border-[var(--ant-color-border-secondary)] px-4 py-3"
        >
          <div>
            <h2 class="m-0 text-base font-semibold">{{ heading }}</h2>
            <span class="text-xs text-[var(--ant-color-text-tertiary)]"
              >共 {{ list.total.value }} 条</span
            >
          </div>
          <Button
            :loading="list.loading.value"
            size="small"
            @click="list.reload"
            >刷新</Button
          >
        </header>
        <div class="min-h-0 flex-1 space-y-2 overflow-y-auto p-3">
          <Empty
            v-if="!list.loading.value && list.items.value.length === 0"
            description="暂无任务记录"
            :image="Empty.PRESENTED_IMAGE_SIMPLE"
          />
          <TaskCard
            v-for="item in list.items.value"
            :key="item.id"
            :active="list.selectedId.value === item.id"
            :item="item"
            @select="list.selectItem"
          />
          <Button
            v-if="list.hasMore.value"
            block
            :loading="list.loadingMore.value"
            @click="list.loadMore"
          >
            加载更多
          </Button>
        </div>
      </section>

      <section
        class="min-h-0 overflow-hidden rounded-lg border border-[var(--ant-color-border-secondary)] bg-[var(--ant-color-bg-container)] p-4"
      >
        <WorkflowDetailPanel
          :item="list.selectedItem.value"
          :panel="panel"
          @completed="handleCompleted"
          @open-business="emit('openBusiness', $event)"
        >
          <template #form="slotProps">
            <slot name="form" v-bind="slotProps" />
          </template>
        </WorkflowDetailPanel>
      </section>
    </div>
  </div>
</template>
