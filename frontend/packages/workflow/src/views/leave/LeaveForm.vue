<script setup lang="ts">
import type { LeaveFormValues, LeaveVO } from '../../core/index.js';

import { computed, reactive, ref, watch } from 'vue';

import {
  Alert,
  Button,
  DateRangePicker,
  Form,
  InputNumber,
  Select,
  Textarea,
} from 'antdv-next';
import dayjs from 'dayjs';

import {
  calculateLeaveDays,
  leaveTypeOptions,
  normalizeLeaveValues,
} from '../../core/index.js';

const props = withDefaults(
  defineProps<{
    initialValue?: LeaveFormValues | LeaveVO;
    showFooter?: boolean;
    submitting?: boolean;
  }>(),
  { showFooter: true, submitting: false },
);

const emit = defineEmits<{
  cancel: [];
  draft: [values: LeaveFormValues];
  submit: [values: LeaveFormValues];
}>();

const error = ref('');
const form = reactive<LeaveFormValues>(emptyForm());

const days = computed(() =>
  form.startDate && form.endDate
    ? calculateLeaveDays(form.startDate, form.endDate)
    : null,
);

const dateRange = computed<[string, string] | undefined>(() =>
  form.startDate && form.endDate ? [form.startDate, form.endDate] : undefined,
);

watch(
  () => props.initialValue,
  (value) => {
    Object.assign(form, value ? normalizeLeaveValues(value) : emptyForm());
    error.value = '';
  },
  { immediate: true },
);

function changeRange(value: [string, string] | null): void {
  if (!value?.[0] || !value[1]) {
    form.startDate = '';
    form.endDate = '';
    return;
  }
  [form.startDate, form.endDate] = value;
}

function values(): LeaveFormValues | null {
  if (!form.leaveType) {
    error.value = '请选择请假类型';
    return null;
  }
  if (!days.value) {
    error.value = '请选择有效的请假日期范围';
    return null;
  }
  error.value = '';
  return {
    endDate: form.endDate,
    leaveDays: days.value,
    leaveType: form.leaveType,
    remark: form.remark?.trim() || undefined,
    startDate: form.startDate,
  };
}

function submit(): void {
  const result = values();
  if (result) emit('submit', result);
}

function saveDraft(): void {
  const result = values();
  if (result) emit('draft', result);
}
</script>

<template>
  <Form layout="vertical">
    <Alert v-if="error" :message="error" show-icon type="error" />
    <Form.Item label="请假类型" required>
      <Select
        v-model:value="form.leaveType"
        :disabled="submitting"
        :options="leaveTypeOptions.map((item) => ({ ...item }))"
        placeholder="请选择请假类型"
      />
    </Form.Item>
    <Form.Item label="请假日期" required>
      <DateRangePicker
        :disabled="submitting"
        :value="dateRange ? dateRange.map((date) => dayjs(date)) : undefined"
        allow-clear
        class="w-full"
        value-format="YYYY-MM-DD"
        @change="changeRange"
      />
    </Form.Item>
    <Form.Item label="请假天数">
      <InputNumber
        :disabled="true"
        :min="0"
        :value="days ?? undefined"
        class="w-full"
      />
    </Form.Item>
    <Form.Item label="请假事由">
      <Textarea
        v-model:value="form.remark"
        :auto-size="{ minRows: 3, maxRows: 6 }"
        :disabled="submitting"
        :maxlength="500"
        placeholder="请填写请假事由"
        show-count
      />
    </Form.Item>
    <div v-if="showFooter" class="flex justify-end gap-2">
      <Button :disabled="submitting" @click="emit('cancel')">取消</Button>
      <Button :disabled="submitting" @click="saveDraft">保存草稿</Button>
      <Button :loading="submitting" type="primary" @click="submit"
        >提交申请</Button
      >
    </div>
  </Form>
</template>
