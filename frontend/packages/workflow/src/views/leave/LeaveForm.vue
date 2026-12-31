<script setup lang="ts">
import type { Dayjs } from 'dayjs';

import type { LeaveFormValues, LeaveVO } from '../../core/index.js';

import { computed, reactive, ref, watch } from 'vue';

import { FormActionBar } from '@mud/ui/business';
import {
  Alert,
  Button,
  DateRangePicker,
  Form,
  FormItem,
  InputNumber,
  Select,
  TextArea,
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

function emptyForm(): LeaveFormValues {
  return {
    endDate: '',
    leaveDays: 0,
    leaveType: '',
    remark: undefined,
    startDate: '',
  };
}

const error = ref('');
const form = reactive<LeaveFormValues>(emptyForm());

const days = computed(() =>
  form.startDate && form.endDate
    ? calculateLeaveDays(form.startDate, form.endDate)
    : null,
);

const dateRange = computed<[Dayjs, Dayjs] | undefined>(() =>
  form.startDate && form.endDate
    ? [dayjs(form.startDate), dayjs(form.endDate)]
    : undefined,
);

watch(
  () => props.initialValue,
  (value) => {
    Object.assign(form, value ? normalizeLeaveValues(value) : emptyForm());
    error.value = '';
  },
  { immediate: true },
);

function changeRange(
  _dates: Dayjs[] | null,
  values?: [string, string] | null,
): void {
  form.startDate = values?.[0] ?? '';
  form.endDate = values?.[1] ?? '';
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

// 供父级（页面 footer）通过模板 ref 触发提交/保存草稿
defineExpose({ saveDraft, submit });
</script>

<template>
  <Form layout="vertical">
    <Alert v-if="error" :message="error" show-icon type="error" />
    <FormItem label="请假类型" required>
      <Select
        v-model:value="form.leaveType"
        :disabled="submitting"
        :options="leaveTypeOptions.map((item) => ({ ...item }))"
        placeholder="请选择请假类型"
      />
    </FormItem>
    <FormItem label="请假日期" required>
      <DateRangePicker
        :disabled="submitting"
        :value="dateRange"
        allow-clear
        class="w-full"
        value-format="YYYY-MM-DD"
        @change="changeRange"
      />
    </FormItem>
    <FormItem label="请假天数">
      <InputNumber
        :disabled="true"
        :min="0"
        :value="days ?? undefined"
        class="w-full"
      />
    </FormItem>
    <FormItem label="请假事由">
      <TextArea
        v-model:value="form.remark"
        :auto-size="{ minRows: 3, maxRows: 6 }"
        :disabled="submitting"
        :maxlength="500"
        placeholder="请填写请假事由"
        show-count
      />
    </FormItem>
    <FormActionBar v-if="showFooter">
      <Button :disabled="submitting" @click="emit('cancel')">取消</Button>
      <Button :disabled="submitting" @click="saveDraft">保存草稿</Button>
      <Button :loading="submitting" type="primary" @click="submit"
        >提交申请</Button
      >
    </FormActionBar>
  </Form>
</template>
