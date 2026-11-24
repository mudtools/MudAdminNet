<!-- 审批驳回窗口：在线表单节点走 execute/handle 携带表单，业务表单节点走 backProcess -->
<script setup lang="ts">
import type { AntdFormRules } from '@/types/form';
import type { FormInstance } from 'antdv-next';

import type { OnlineFormHandle } from './type';

import { ref } from 'vue';

import { executeHandle } from '@/api/workflow/designer';
import { backProcess, getBackTaskNode } from '@/api/workflow/task';
import { useVbenModal } from '@/components';
import {
  FormSelect as Select,
  FormTextArea as TextArea,
} from '@/components/global/form';
import { FileUpload } from '@/components/upload';
import { FORM_LABEL_COL } from '@/constants';
import { $t } from '@/locales';
import { cloneDeep, getPopupContainer } from '@/utils';
import { CheckboxGroup, Form, FormItem } from 'antdv-next';

const emit = defineEmits<{ complete: [] }>();

interface ModalProps {
  taskId: string;
  definitionId: string;
  nodeCode: string;
  /** 在线表单句柄（存在时驳回也提交表单数据） */
  onlineForm?: OnlineFormHandle;
}

interface FormData {
  attachment?: string;
  message?: string;
  messageType: string[];
  nodeCode?: string;
  taskId: string;
}

function getDefaultValues(): FormData {
  return {
    attachment: '',
    message: '',
    messageType: ['1'],
    nodeCode: undefined,
    taskId: '',
  };
}

const formData = ref<FormData>(getDefaultValues());
const formInstance = ref<FormInstance>();
const nodeOptions = ref<{ label: string; value: string }[]>([]);
const onlineForm = ref<OnlineFormHandle>();

// 引擎当前只投递站内信；邮件/短信属平台 P3 通道能力，未接入前不展示选项
const messageTypeOptions = [{ disabled: true, label: '站内信', value: '1' }];

const uploadAccept = 'png, jpg, jpeg, doc, docx, xlsx, xls, ppt, pdf';

const formRules = ref<AntdFormRules<FormData>>({
  nodeCode: [{ required: true, message: $t('ui.formRules.selectRequired') }],
});

const [BasicModal, modalApi] = useVbenModal({
  title: '审批驳回',
  fullscreenButton: false,
  class: 'min-h-[365px]',
  onConfirm: handleSubmit,
  async onOpenChange(isOpen) {
    if (!isOpen) {
      handleReset();
      return null;
    }
    modalApi.modalLoading(true);

    const {
      taskId,
      nodeCode,
      onlineForm: formHandle,
    } = modalApi.getData() as ModalProps;
    formData.value.taskId = taskId;
    onlineForm.value = formHandle;

    const resp = await getBackTaskNode(taskId, nodeCode);
    nodeOptions.value = resp.map((item) => ({
      label: item.nodeName,
      value: item.nodeCode,
    }));
    if (nodeOptions.value.length > 0) {
      formData.value.nodeCode = nodeOptions.value[0]?.value;
    }

    modalApi.modalLoading(false);
  },
});

async function handleSubmit() {
  try {
    modalApi.modalLoading(true);
    await formInstance.value?.validate();
    const data = cloneDeep(formData.value) as FormData & {
      attachment?: string | undefined;
      fileId?: string;
    };
    data.fileId = data.attachment;
    data.attachment = undefined;

    if (onlineForm.value) {
      // 在线表单节点：驳回同样携带表单编辑结果，避免审批人修改被丢弃
      const valid = await onlineForm.value.validate();
      if (!valid) {
        window.message.warning('请完善在线表单必填项');
        return;
      }
      await executeHandle(
        {
          taskId: data.taskId,
          skipType: 'REJECT',
          message: data.message,
          nodeCode: data.nodeCode,
        },
        {
          formData: onlineForm.value.getData(),
          fileId: data.fileId,
        },
      );
    } else {
      await backProcess(data);
    }
    modalApi.close();
    emit('complete');
  } catch (error) {
    console.error(error);
  } finally {
    modalApi.modalLoading(false);
  }
}

function handleReset() {
  formData.value = getDefaultValues();
  nodeOptions.value = [];
  onlineForm.value = undefined;
  formInstance.value?.resetFields();
}
</script>

<template>
  <BasicModal>
    <Form ref="formInstance" :model="formData" :label-col="FORM_LABEL_COL">
      <FormItem label="通知方式" name="messageType">
        <CheckboxGroup
          :options="messageTypeOptions"
          v-model:value="formData.messageType"
        />
      </FormItem>
      <FormItem label="驳回节点" name="nodeCode" :rules="formRules.nodeCode">
        <Select
          class="w-full"
          :get-popup-container="getPopupContainer"
          :options="nodeOptions"
          v-model:value="formData.nodeCode"
        />
      </FormItem>
      <FormItem label="附件上传" name="attachment" class="items-start">
        <FileUpload
          :accept="uploadAccept"
          :max-count="10"
          :max-size="20"
          v-model:value="formData.attachment"
        />
      </FormItem>
      <FormItem label="审批意见" name="message" class="items-start">
        <TextArea
          :rows="4"
          allow-clear
          class="w-full"
          v-model:value="formData.message"
        />
      </FormItem>
    </Form>
  </BasicModal>
</template>
