<script setup lang="ts">
import type { StartWorkFlowReqData } from '@/api/workflow/task/model';
import type { ExtendedModalApi } from '@/components';
import type { AntdFormRules } from '@/types/form';
import type { FormInstance } from 'antdv-next';

import type { LeaveForm } from './api/model';

import { computed, ref, shallowRef } from 'vue';

import { getStartContext, startWorkFlow } from '@/api/workflow/task';
import { useVbenModal } from '@/components';
import {
  FormInputNumber as InputNumber,
  FormSelect as Select,
  FormTextArea as Textarea,
} from '@/components/global/form';
import { $t } from '@/locales';
import { cloneDeep, getPopupContainer } from '@/utils';
import { FORM_LABEL_COL } from '@mud/foundation';
import { DateRangePicker, Form, FormItem } from 'antdv-next';
import dayjs, { Dayjs } from 'dayjs';
import { omit } from 'lodash-es';

import {
  leaveAdd,
  leaveInfo,
  leaveUpdate,
  submitAndStartWorkflow,
} from './api';
import { LEAVE_FLOW_CODE, leaveTypeOptions } from './data';
import { toLeaveBusinessId } from './route-query';

const emit = defineEmits<{ reload: [] }>();

const isUpdate = ref(false);
const title = computed(() => {
  return isUpdate.value ? $t('pages.common.edit') : $t('pages.common.add');
});

interface FormData extends LeaveForm {
  dateRange?: [Dayjs, Dayjs];
  type?: string;
}

function getDefaultValues(): FormData {
  return {
    dateRange: undefined,
    id: undefined,
    leaveDays: undefined,
    leaveType: undefined,
    remark: '',
    type: 'frontend',
  };
}

const formData = ref<FormData>(getDefaultValues());
const formInstance = ref<FormInstance>();

const formRules = ref<AntdFormRules<FormData>>({
  dateRange: [{ required: true, message: $t('ui.formRules.required') }],
  leaveType: [{ required: true, message: $t('ui.formRules.selectRequired') }],
});

const startTypeOptions = [
  {
    label: '前端发起 (可选审批人, 选抄送人, 上传附件)',
    value: 'frontend',
  },
  {
    label: '后端发起 (自行编写后端逻辑, 由后端发起流程)',
    value: 'backend',
  },
];

const modalApi = shallowRef<ExtendedModalApi | null>(null);

const [BasicModal, leaveModalApi] = useVbenModal({
  closeOnClickModal: false,
  onClosed: handleClosed,
  onConfirm: handleStartWorkFlow,
  async onOpenChange(isOpen) {
    if (!isOpen) {
      return null;
    }
    leaveModalApi.modalLoading(true);

    const { id, applyModalApi } = leaveModalApi.getData() as {
      applyModalApi: ExtendedModalApi;
      id?: number | string;
    };
    modalApi.value = applyModalApi;
    isUpdate.value = !!id;
    // 赋值
    if (isUpdate.value && id) {
      const resp = await leaveInfo(id);
      formData.value = {
        ...getDefaultValues(),
        ...resp,
        dateRange: [dayjs(resp.startDate), dayjs(resp.endDate)],
      };
    }

    leaveModalApi.modalLoading(false);
  },
});

async function handleClosed() {
  formData.value = getDefaultValues();
  formInstance.value?.resetFields();
}

function handleDateRangeChange(dates: Dayjs[] | null) {
  if (!dates || dates.length < 2) {
    formData.value.leaveDays = undefined;
    return;
  }
  const [start, end] = dates;
  formData.value.leaveDays = dayjs(end).diff(dayjs(start), 'day') + 1;
}

/**
 * 获取已经处理好的表单参数
 */
async function getFormData() {
  await formInstance.value?.validate();
  let data = cloneDeep(formData.value) as any;
  data = omit(data, 'type');
  // 处理日期
  data.startDate = dayjs(data.dateRange[0]).format('YYYY-MM-DD');
  data.endDate = dayjs(data.dateRange[1]).format('YYYY-MM-DD');
  return data;
}

/**
 * 暂存/提交 提取通用逻辑
 */
async function handleSaveOrUpdate() {
  const data = await getFormData();
  return await (isUpdate.value ? leaveUpdate(data) : leaveAdd(data));
}

/**
 * 暂存 草稿状态
 */
async function handleTempSave() {
  try {
    await handleSaveOrUpdate();
    emit('reload');
    leaveModalApi.close();
  } catch (error) {
    console.error(error);
  }
}

/**
 * 保存业务 & 发起流程
 */
async function handleStartWorkFlow() {
  leaveModalApi.lock(true);
  try {
    await formInstance.value?.validate();
    // 获取发起类型
    const { type } = formData.value;
    /**
     * 这里只是demo 实际只会用到一种
     */
    switch (type) {
      // 后端发起流程
      case 'backend': {
        const data = await getFormData();
        const context = await getStartContext(LEAVE_FLOW_CODE);
        await submitAndStartWorkflow({
          ...data,
          expectedRevision: context.designRevision,
        });
        emit('reload');
        leaveModalApi.close();
        break;
      }
      // 前端发起流程
      case 'frontend': {
        // 保存业务
        const leaveResp = await handleSaveOrUpdate();
        // 启动流程：办理人由流程定义的 permission_flag 解析（种子节点 manager 为 role:2），前端不传 userList
        const taskVariables = {
          leaveDays: leaveResp!.leaveDays,
          leaveType: leaveResp!.leaveType,
        };
        const context = await getStartContext(LEAVE_FLOW_CODE);
        const startWorkFlowData: StartWorkFlowReqData = {
          businessId: toLeaveBusinessId(leaveResp!.id),
          definitionId: context.definitionId,
          expectedRevision: context.designRevision,
          flowCode: LEAVE_FLOW_CODE,
          variables: taskVariables,
          businessTitle: `请假申请 ${leaveResp!.startDate}~${leaveResp!.endDate}`,
          businessCode: leaveResp!.applyCode,
        };
        const { taskId } = await startWorkFlow(startWorkFlowData);
        // 打开窗口
        modalApi.value?.setData({
          taskId,
          taskVariables,
          variables: {},
        });
        modalApi.value?.open();
        break;
      }
    }
    emit('reload');
    leaveModalApi.close();
  } catch (error) {
    console.error(error);
  } finally {
    leaveModalApi.lock(false);
  }
}
</script>

<template>
  <BasicModal :title="title" :width="600">
    <Form ref="formInstance" :label-col="FORM_LABEL_COL" :model="formData">
      <FormItem label="绑定流程">
        <span class="text-muted-foreground">
          请假流程（{{ LEAVE_FLOW_CODE }}）
        </span>
      </FormItem>
      <FormItem label="发起类型" name="type">
        <Select
          class="w-full"
          :get-popup-container="getPopupContainer"
          :options="startTypeOptions"
          v-model:value="formData.type"
        />
      </FormItem>
      <FormItem label="请假类型" name="leaveType" :rules="formRules.leaveType">
        <Select
          class="w-full"
          :get-popup-container="getPopupContainer"
          :options="leaveTypeOptions"
          v-model:value="formData.leaveType"
        />
      </FormItem>
      <FormItem label="开始时间" name="dateRange" :rules="formRules.dateRange">
        <DateRangePicker
          class="w-full"
          format="YYYY-MM-DD"
          v-model:value="formData.dateRange"
          @change="handleDateRangeChange"
        />
      </FormItem>
      <FormItem label="请假天数" name="leaveDays">
        <InputNumber
          disabled
          class="w-full"
          v-model:value="formData.leaveDays"
        />
      </FormItem>
      <FormItem label="请假原因" name="remark">
        <Textarea :rows="4" class="w-full" v-model:value="formData.remark" />
      </FormItem>
    </Form>
    <template #center-footer>
      <a-button @click="handleTempSave">暂存</a-button>
    </template>
  </BasicModal>
</template>
