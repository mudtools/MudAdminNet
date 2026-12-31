<script setup lang="ts">
import type { DescriptionsProps } from 'antdv-next';

import type { LeaveVO } from '../../core/index.js';

import { computed, watch } from 'vue';

import { Alert, Descriptions, Empty, Spin } from 'antdv-next';

import {
  getLeaveTypeLabel,
  normalizeCalendarDate,
  parseLeaveId,
} from '../../core/index.js';
import { useWorkflowLeave } from '../composables/use-workflow-leave.js';
import { useWorkflowContext } from '../context.js';

const props = defineProps<{
  businessId?: null | string;
  leave?: LeaveVO | null;
}>();

const emit = defineEmits<{ loaded: [leave: LeaveVO] }>();
const context = useWorkflowContext();
const leaveState = useWorkflowLeave({ context });
const leave = computed(() => props.leave ?? leaveState.leave.value);
const invalidBusinessId = computed(
  () =>
    !props.leave &&
    Boolean(props.businessId) &&
    !parseLeaveId(props.businessId),
);

const items = computed<DescriptionsProps['items']>(() => {
  const value = leave.value;
  if (!value) return [];
  return [
    {
      key: 'type',
      label: '请假类型',
      content: getLeaveTypeLabel(value.leaveType),
    },
    {
      key: 'range',
      label: '请假日期',
      content: `${normalizeCalendarDate(value.startDate)} 至 ${normalizeCalendarDate(value.endDate)}`,
    },
    { key: 'days', label: '请假天数', content: `${value.leaveDays} 天` },
    { key: 'reason', label: '请假事由', content: value.remark || '—' },
    { key: 'code', label: '申请编号', content: value.applyCode || '—' },
    { key: 'status', label: '状态', content: value.status ?? '—' },
  ];
});

watch(
  () => [props.businessId, props.leave],
  () => {
    if (props.leave) {
      leaveState.reset();
      return;
    }
    const id = parseLeaveId(props.businessId);
    if (id) {
      void leaveState.load(id);
      return;
    }
    leaveState.reset();
  },
  { immediate: true },
);

watch(leave, (value) => {
  if (value) emit('loaded', value);
});
</script>

<template>
  <Spin :spinning="leaveState.loading.value">
    <Alert
      v-if="invalidBusinessId"
      message="当前业务编号不是有效的请假记录"
      show-icon
      type="warning"
    />
    <Alert
      v-else-if="leaveState.error.value"
      :message="leaveState.error.value"
      show-icon
      type="error"
    />
    <Empty
      v-else-if="!leave"
      :description="!businessId ? '未提供请假业务编号' : '暂无请假详情'"
      :image="Empty.PRESENTED_IMAGE_SIMPLE"
    />
    <Descriptions v-else :column="2" :items="items" size="small" />
  </Spin>
</template>
