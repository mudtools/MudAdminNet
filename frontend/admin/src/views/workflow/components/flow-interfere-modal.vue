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
import userSelectModal from '@/components/user-select/user-select-modal.vue';
import { formatDateTime } from '@mud/foundation';
import { useI18n } from '@mud/ui/locales';
import { Descriptions } from 'antdv-next';

import FlowJumpModal from './flow-jump-modal.vue';

const emit = defineEmits<{ complete: [] }>();

const { t } = useI18n() as unknown as {
  t: (key: string, args?: Record<string, unknown>) => string;
};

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
  title: t('pages.workflow.components.flowInterfere.title'),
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
    title: t('pages.workflow.components.common.transfer'),
    content: t('pages.workflow.components.flowInterfere.transferConfirm', {
      name: current?.nickName,
    }),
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
    title: t('pages.workflow.components.flowActions.terminate'),
    content: t('pages.workflow.components.common.terminateConfirm'),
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
    title: t('pages.common.tip'),
    content: t('pages.workflow.components.common.addSignConfirm'),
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
    title: t('pages.common.tip'),
    content: t('pages.workflow.components.common.reduceSignConfirm'),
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
      label: t('pages.workflow.components.flowInterfere.taskName'),
    },
    {
      content: data.nodeCode,
      label: t('pages.workflow.components.flowInterfere.nodeCode'),
    },
    {
      content: formatDateTime(data.createTime ?? undefined) || '-',
      label: t('pages.workflow.components.flowInterfere.startTime'),
    },
    {
      content: data.instanceId,
      label: t('pages.workflow.components.flowInterfere.instanceId'),
    },
    {
      content: data.version,
      label: t('pages.workflow.components.flowInterfere.version'),
    },
    {
      content: data.businessId,
      label: t('pages.workflow.components.flowInterfere.businessId'),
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
        <a-button @click="() => addSignatureModalApi.open()">
          {{ $t('pages.workflow.components.common.addSign') }}
        </a-button>
        <a-button @click="() => reductionSignatureModalApi.open()">
          {{ $t('pages.workflow.components.common.reduceSign') }}
        </a-button>
      </template>
      <a-button @click="() => transferModalApi.open()">
        {{ $t('pages.workflow.components.common.transfer') }}
      </a-button>
      <a-button @click="handleJump">
        {{ $t('pages.workflow.components.flowInterfere.jump') }}
      </a-button>
      <a-button danger type="primary" @click="handleTermination">
        {{ $t('pages.workflow.components.common.terminate') }}
      </a-button>
    </template>
  </BasicModal>
</template>
