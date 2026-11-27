<!-- 审批同意的弹窗 -->
<script setup lang="ts">
import type { User } from '@/api/system/user/model';
import type {
  CompleteTaskReqData,
  NextNodeInfo,
} from '@/api/workflow/task/model';
import type { FormInstance } from 'antdv-next';

import type { OnlineFormHandle } from './type';

import { ref } from 'vue';

import { executeHandle } from '@/api/workflow/designer';
import { completeTask, getNextNodeList } from '@/api/workflow/task';
import { useVbenModal } from '@/components';
import { FormTextArea as TextArea } from '@/components/global/form';
import { FileUpload } from '@/components/upload';
import { cloneDeep } from '@/utils';
import { FORM_LABEL_COL } from '@mud/foundation';
import { Alert, Form, FormItem } from 'antdv-next';

import { CopyComponent } from '.';

const emit = defineEmits<{ complete: [] }>();

interface ModalProps {
  taskId: string;
  copyPermission: boolean;
  assignPermission: boolean;
  onlineForm?: OnlineFormHandle;
}

interface FormData {
  assigneeMap?: Record<string, string>;
  attachment?: string;
  flowCopyList: User[];
  message?: string;
  taskId: string;
}

function getDefaultValues(): FormData {
  return {
    assigneeMap: undefined,
    attachment: '',
    flowCopyList: [],
    message: '',
    taskId: '',
  };
}

const formData = ref<FormData>(getDefaultValues());
const formInstance = ref<FormInstance>();
const copyPermission = ref(false);
const assignPermission = ref(false);
const onlineForm = ref<OnlineFormHandle>();
const openError = ref('');
const uploadAccept = 'png, jpg, jpeg, doc, docx, xlsx, xls, ppt, pdf';
const nextNodeInfo = ref<(NextNodeInfo & { selectUserList: User[] })[]>([]);

const [BasicModal, modalApi] = useVbenModal({
  title: '审批通过',
  fullscreenButton: false,
  class: 'min-h-[365px]',
  onConfirm: handleSubmit,
  async onOpenChange(isOpen) {
    if (!isOpen) {
      handleReset();
      return null;
    }
    handleReset();
    modalApi.modalLoading(true);
    try {
      const data = modalApi.getData() as ModalProps;
      const { taskId } = data;
      copyPermission.value = data.copyPermission;
      assignPermission.value = data.assignPermission;
      onlineForm.value = data.onlineForm;
      formData.value.taskId = taskId;

      if (assignPermission.value) {
        const resp = await getNextNodeList({ taskId });
        nextNodeInfo.value = resp.map((item) => ({
          ...item,
          selectUserList: [],
        }));
      }
    } catch (error) {
      openError.value =
        error instanceof Error ? error.message : '下一节点信息加载失败';
    } finally {
      modalApi.modalLoading(false);
    }
  },
});

async function handleSubmit() {
  if (openError.value) {
    window.message.warning('下一节点信息加载失败，请重新打开后再审批');
    return;
  }
  try {
    modalApi.modalLoading(true);
    await formInstance.value?.validate();
    const data = cloneDeep(formData.value);
    const flowCopyList = data.flowCopyList.map((item) => ({
      userId: item.userId,
      userName: item.nickName,
    }));
    const requestData: CompleteTaskReqData = {
      taskId: data.taskId,
      skipType: 'PASS',
      message: data.message,
      fileId: data.attachment || undefined,
      flowCopyList,
      messageType: ['1'],
      notice: data.message,
    };

    if (assignPermission.value) {
      for (const item of nextNodeInfo.value) {
        if (!item.nodeCode || item.selectUserList.length === 0) {
          window.message.warning(`未选择节点[${item.nodeName}]审批人`);
          return;
        }
      }
      requestData.assigneeMap = Object.fromEntries(
        nextNodeInfo.value.map((item) => [
          item.nodeCode!,
          item.selectUserList.map((user) => user.userId).join(','),
        ]),
      );
    }

    if (onlineForm.value) {
      await onlineForm.value.waitForUploads?.();
      const valid = await onlineForm.value.validate();
      if (!valid) {
        window.message.warning('请完善在线表单必填项');
        return;
      }
      await executeHandle(
        {
          taskId: data.taskId,
          skipType: 'PASS',
          message: data.message,
        },
        {
          formData: onlineForm.value.getData(),
          fileId: data.attachment || undefined,
          flowCopyList,
          assigneeMap: requestData.assigneeMap,
          messageType: ['1'],
          notice: data.message,
        },
      );
    } else {
      await completeTask(requestData);
    }
    modalApi.close();
    emit('complete');
  } catch (error) {
    window.message.error(
      error instanceof Error ? error.message : '审批提交失败，请稍后重试',
    );
  } finally {
    modalApi.modalLoading(false);
  }
}

function handleReset() {
  formData.value = getDefaultValues();
  copyPermission.value = false;
  assignPermission.value = false;
  onlineForm.value = undefined;
  openError.value = '';
  nextNodeInfo.value = [];
  formInstance.value?.resetFields();
}
</script>

<template>
  <BasicModal>
    <Alert
      v-if="openError"
      class="mb-4"
      type="error"
      show-icon
      :message="openError"
    />
    <Form ref="formInstance" :model="formData" :label-col="FORM_LABEL_COL">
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
      <FormItem v-if="assignPermission" label="下一步审批人" name="assigneeMap">
        <div class="flex flex-col gap-2">
          <div
            v-for="item in nextNodeInfo"
            :key="item.nodeCode ?? item.nodeName ?? ''"
            class="flex items-center gap-2"
          >
            <template v-if="item.permissionFlag">
              <span class="opacity-70">{{ item.nodeName }}</span>
              <CopyComponent
                :allow-user-ids="item.permissionFlag"
                v-model:user-list="item.selectUserList"
              />
            </template>
            <span v-else class="text-red-500">没有权限, 请联系管理员</span>
          </div>
        </div>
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
