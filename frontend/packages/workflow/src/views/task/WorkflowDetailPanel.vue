<script setup lang="ts">
import type { DescriptionsProps } from 'antdv-next';

import type {
  WorkflowListItem,
  WorkflowTaskActionResult,
  WorkflowTaskPanel,
} from '../../core/index.js';

import { computed } from 'vue';

import { formatDateTime } from '@mud/foundation';
import { Alert, Button, Descriptions, Empty, Spin, Tag } from 'antdv-next';

import { normalizeBusinessTitle } from '../../core/index.js';
import { useWorkflowTaskDetail } from '../composables/use-workflow-task-detail.js';
import { useWorkflowContext } from '../context.js';
import WorkflowReadonlyForm from './WorkflowReadonlyForm.vue';
import WorkflowTaskActions from './WorkflowTaskActions.vue';
import WorkflowTimeline from './WorkflowTimeline.vue';

const props = defineProps<{
  item: null | WorkflowListItem;
  panel: WorkflowTaskPanel;
}>();

const emit = defineEmits<{
  completed: [result: WorkflowTaskActionResult];
  openBusiness: [
    payload: { businessId: string; formPath: string; item: WorkflowListItem },
  ];
}>();

const context = useWorkflowContext();
const detail = useWorkflowTaskDetail({
  context,
  item: () => props.item,
  panel: props.panel,
});
const projection = detail.projection;

const headerItems = computed<DescriptionsProps['items']>(() => {
  const item = projection.value?.item;
  if (!item) return [];
  return [
    { key: 'flowName', label: '流程名称', content: item.flowName || '—' },
    {
      key: 'status',
      label: '流程状态',
      content: item.flowStatusName || item.flowStatus || '—',
    },
    { key: 'applicant', label: '申请人', content: item.createByName || '—' },
    { key: 'category', label: '流程分类', content: item.categoryName || '—' },
    {
      key: 'businessCode',
      label: '业务编号',
      content: item.businessCode || '—',
    },
    {
      key: 'createTime',
      label: '发起时间',
      content: formatDateTime(item.createTime ?? undefined) || '—',
    },
    { key: 'id', label: '流程实例', content: item.id },
  ];
});

function openBusiness(): void {
  const item = projection.value?.item;
  if (!item?.businessId || !item.formPath) return;
  emit('openBusiness', {
    businessId: item.businessId,
    formPath: item.formPath,
    item,
  });
}
</script>

<template>
  <section class="flex h-full min-h-0 flex-col">
    <Empty
      v-if="!item"
      description="从左侧选择一条流程记录"
      :image="Empty.PRESENTED_IMAGE_SIMPLE"
    />
    <Spin v-else :spinning="detail.loading.value">
      <div v-if="projection" class="h-full space-y-5 overflow-y-auto pr-1">
        <header class="space-y-3">
          <div class="flex flex-wrap items-center gap-2">
            <h2 class="m-0 text-lg font-semibold text-[var(--ant-color-text)]">
              {{
                normalizeBusinessTitle(projection.item.businessTitle) ||
                projection.item.flowName ||
                '流程详情'
              }}
            </h2>
            <Tag color="processing">
              {{
                projection.item.flowStatusName ||
                projection.item.flowStatus ||
                '未知状态'
              }}
            </Tag>
          </div>
          <Descriptions :column="2" :items="headerItems" size="small" />
          <Alert
            v-if="detail.error.value"
            :message="detail.error.value"
            show-icon
            type="error"
          />
          <Alert
            v-if="projection.invalidReason"
            :message="projection.invalidReason"
            show-icon
            type="warning"
          />
        </header>

        <div
          class="rounded-lg border border-[var(--ant-color-border-secondary)] p-4"
        >
          <div class="mb-3 flex items-center justify-between gap-3">
            <h3 class="m-0 text-sm font-semibold">表单信息</h3>
            <Button
              v-if="item.formCustom !== 'Y' && item.formPath"
              size="small"
              @click="openBusiness"
            >
              打开业务表单
            </Button>
          </div>
          <Alert
            v-if="item.formCustom !== 'Y' && item.formPath"
            :message="`业务表单路由：${projection.businessRoute}。组合根可通过 form 插槽注册共享或业务只读组件。`"
            class="mb-3"
            show-icon
            type="info"
          />
          <slot
            name="form"
            :execution-form="detail.executionForm.value"
            :projection="projection"
            :task="projection.task"
          >
            <WorkflowReadonlyForm :projection="projection.form" />
          </slot>
        </div>

        <div
          class="rounded-lg border border-[var(--ant-color-border-secondary)] p-4"
        >
          <h3 class="m-0 text-sm font-semibold">审批轨迹</h3>
          <WorkflowTimeline :items="projection.timeline" />
        </div>

        <WorkflowTaskActions
          v-if="panel === 'waiting' && projection.task"
          :execution-form="detail.executionForm.value"
          :form-data="projection.form.data"
          :task="projection.task"
          :variables="projection.task.varList || undefined"
          @completed="emit('completed', $event)"
        />
      </div>
    </Spin>
  </section>
</template>
