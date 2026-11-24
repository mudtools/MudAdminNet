<!-- 流程发起(启动)的弹窗 -->

<script setup lang="ts">
import type { User } from '@/api/system/user/model';
import type { CompleteTaskReqData } from '@/api/workflow/task/model';
import type { FormInstance } from 'antdv-next';

import { ref } from 'vue';

import { completeTask, getTaskByTaskId } from '@/api/workflow/task';
import { useVbenModal } from '@/components';
import { FileUpload } from '@/components/upload';
import { FORM_LABEL_COL } from '@/constants';
import { CheckboxGroup, Form, FormItem } from 'antdv-next';
import { cloneDeep } from 'lodash-es';

import { CopyComponent } from '.';

interface Emits {
  /**
   * 完成
   */
  complete: [];
  /**
   * 取消 此时已经变成草稿状态了
   */
  cancel: [];
}

const emit = defineEmits<Emits>();

interface ModalProps {
  taskId: string;
  /** 节点级默认流程变量（流程变量会被带进本次办理） */
  taskVariables: Record<string, any>;
  /** 本次办理补充的流程变量（与 taskVariables 合并后提交） */
  variables?: Record<string, any>;
}

interface FormData {
  attachment?: string;
  flowCopyList: User[];
  messageType: string[];
}

function getDefaultValues(): FormData {
  return {
    attachment: '',
    flowCopyList: [],
    messageType: ['1'],
  };
}

const formData = ref<FormData>(getDefaultValues());
const formInstance = ref<FormInstance>();
const copyPermission = ref(false);

// 引擎当前只投递站内信（WarmFlowEngine 按 messageType 含 "1" 处理）；
// 邮件/短信属平台 P3 通道能力，未接入前不展示选项，避免"选了没效果"。
const messageTypeOptions = [{ disabled: true, label: '站内信', value: '1' }];

const uploadAccept = 'png, jpg, jpeg, doc, docx, xlsx, xls, ppt, pdf';

const [BasicModal, modalApi] = useVbenModal({
  title: '流程发起',
  fullscreenButton: false,
  onConfirm: handleSubmit,
  onCancel: () => {
    emit('cancel');
    modalApi.close();
    handleReset();
  },
  async onOpenChange(isOpen) {
    if (!isOpen) {
      handleReset();
      return null;
    }
    modalApi.modalLoading(true);

    const { taskId } = modalApi.getData() as ModalProps;

    const resp = await getTaskByTaskId(taskId);
    const buttonPermissions: Record<string, boolean> = {};
    resp.buttonList.forEach((item) => {
      buttonPermissions[item.code] = item.show;
    });

    copyPermission.value = buttonPermissions?.copy ?? false;

    modalApi.modalLoading(false);
  },
});

async function handleSubmit() {
  try {
    modalApi.modalLoading(true);
    const { messageType, flowCopyList, attachment } = cloneDeep(formData.value);
    const { taskId, taskVariables, variables } =
      modalApi.getData() as ModalProps;
    const flowCCList = flowCopyList.map((item) => ({
      userId: item.userId,
      userName: item.nickName,
    }));
    const requestData = {
      fileId: attachment,
      messageType,
      flowCopyList: flowCCList,
      taskId,
      taskVariables,
      variables,
    } as CompleteTaskReqData;
    await completeTask(requestData);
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
  copyPermission.value = false;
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
      <FormItem label="附件上传" name="attachment" class="items-start">
        <FileUpload
          :accept="uploadAccept"
          :max-count="10"
          :max-size="20"
          v-model:value="formData.attachment"
        />
      </FormItem>
      <FormItem v-if="copyPermission" label="抄送人" name="flowCopyList">
        <CopyComponent v-model:user-list="formData.flowCopyList" />
      </FormItem>
    </Form>
  </BasicModal>
</template>
