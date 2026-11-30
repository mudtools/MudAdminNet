<script setup lang="tsx">
import type { User } from '@/api/system/user/model';
import type { FlowTaskInfo } from '@/api/workflow/task/model';
import type { DescriptionsProps } from 'antdv-next';

import { computed, ref } from 'vue';

import {
  getTaskByTaskId,
  taskOperation,
  terminationTask,
} from '@/api/workflow/task';
import { useVbenModal } from '@/components';
import { formatDateTime } from '@mud/foundation';
import { Descriptions } from 'antdv-next';

import { userSelectModal } from '.';
import FlowJumpModal from './flow-jump-modal.vue';

const emit = defineEmits<{ complete: [] }>();

const taskInfo = ref<FlowTaskInfo>();

/**
 * 是否显示 加签/减签操作
 */
const showMultiActions = computed(() => {
  if (!taskInfo.value) {
    return false;
  }
  if (Number(taskInfo.value.nodeRatio) > 0) {
    return true;
  }
  return false;
});

const [BasicModal, modalApi] = useVbenModal({
  title: '流程干预',
  width: 800,
  fullscreenButton: false,
  async onOpenChange(isOpen) {
    if (!isOpen) {
      return null;
    }
    const { taskId } = modalApi.getData() as { taskId: string };
    taskInfo.value = await getTaskByTaskId(taskId);
  },
});

/**
 * 转办
 */
const [TransferModal, transferModalApi] = useVbenModal({
  connectedComponent: userSelectModal,
});
function handleTransfer(userList: User[]) {
  if (userList.length === 0 || !taskInfo.value) return;
  const current = userList[0];
  window.modal.confirm({
    title: '转办',
    content: `确定转办给${current?.nickName}吗?`,
    centered: true,
    onOk: async () => {
      await taskOperation(
        { taskId: taskInfo.value!.id, userId: current!.userId },
        'transferTask',
      );
      emit('complete');
    },
  });
}

/**
 * 强制跳转（作废当前待办，落到指定审批节点）
 */
const [JumpModal, jumpModalApi] = useVbenModal({
  connectedComponent: FlowJumpModal,
});
function handleJump() {
  if (!taskInfo.value) {
    return;
  }
  jumpModalApi.setData({ taskId: taskInfo.value.id });
  jumpModalApi.open();
}

/**
 * 审批终止
 */
function handleTermination() {
  if (!taskInfo.value) {
    return;
  }
  window.modal.confirm({
    title: '审批终止',
    content: '确定终止当前审批流程吗？',
    centered: true,
    okButtonProps: { danger: true },
    onOk: async () => {
      await terminationTask({ taskId: taskInfo.value!.id });
      emit('complete');
    },
  });
}

const [AddSignatureModal, addSignatureModalApi] = useVbenModal({
  connectedComponent: userSelectModal,
});
function handleAddSignature(userList: User[]) {
  if (userList.length === 0 || !taskInfo.value) return;
  const userIds = userList.map((user) => user.userId);
  window.modal.confirm({
    title: '提示',
    content: '确认加签吗?',
    centered: true,
    onOk: async () => {
      await taskOperation(
        { taskId: taskInfo.value!.id, userIds },
        'addSignature',
      );
      emit('complete');
    },
  });
}

const [ReductionSignatureModal, reductionSignatureModalApi] = useVbenModal({
  connectedComponent: userSelectModal,
});
function handleReductionSignature(userList: User[]) {
  if (userList.length === 0 || !taskInfo.value) return;
  const userIds = userList.map((user) => user.userId);
  window.modal.confirm({
    title: '提示',
    content: '确认减签吗?',
    centered: true,
    onOk: async () => {
      await taskOperation(
        { taskId: taskInfo.value!.id, userIds },
        'reductionSignature',
      );
      emit('complete');
    },
  });
}

const items = computed<DescriptionsProps['items']>(() => {
  if (!taskInfo.value) {
    return [];
  }
  const data = taskInfo.value;
  return [
    {
      content: data.nodeName,
      label: '任务名称',
    },
    {
      content: data.nodeCode,
      label: '节点编码',
    },
    {
      content: formatDateTime(data.createTime ?? undefined) || '-',
      label: '开始时间',
    },
    {
      content: data.instanceId,
      label: '流程实例ID',
    },
    {
      content: data.version,
      label: '版本号',
    },
    {
      content: data.businessId,
      label: '业务ID',
    },
  ];
});
</script>

<template>
  <BasicModal>
    <Descriptions
      v-if="taskInfo"
      :column="2"
      :items="items"
      bordered
      size="small"
    />
    <TransferModal mode="single" @finish="handleTransfer" />
    <AddSignatureModal mode="multiple" @finish="handleAddSignature" />
    <ReductionSignatureModal
      mode="multiple"
      @finish="handleReductionSignature"
    />
    <JumpModal @complete="emit('complete')" />
    <template #footer>
      <template v-if="showMultiActions">
        <a-button @click="() => addSignatureModalApi.open()">加签</a-button>
        <a-button @click="() => reductionSignatureModalApi.open()">
          减签
        </a-button>
      </template>
      <a-button @click="() => transferModalApi.open()">转办</a-button>
      <a-button @click="handleJump">跳转</a-button>
      <a-button danger type="primary" @click="handleTermination">终止</a-button>
    </template>
  </BasicModal>
</template>
