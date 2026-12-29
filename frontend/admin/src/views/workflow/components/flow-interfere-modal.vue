<script setup lang="tsx">
import type { User } from '@/api/system/user/model';
import type { FlowTaskInfo } from '@/api/workflow/task/model';
import type { SelectorItem } from '@mud/selectors';
import type { DescriptionsProps } from 'antdv-next';

import { computed, ref } from 'vue';

import {
  getTaskByTaskId,
  taskOperation,
  terminationTask,
} from '@/api/workflow/task';
import { useVbenModal } from '@/components';
import {
  createUserSelectorSource,
  userSelectorColumns,
  userSelectorLabels,
  userStatusOptions,
} from '@/components/selectors';
import { useModalOpenTask } from '@/hooks/use-modal-open-task';
import { formatDateTime } from '@mud/foundation';
import { SelectorDialog } from '@mud/ui/business/selector';
import { useI18n } from '@mud/ui/locales';
import { Alert, Descriptions } from 'antdv-next';

import FlowJumpModal from './flow-jump-modal.vue';

const emit = defineEmits<{ complete: [] }>();

const { t } = useI18n() as unknown as {
  t: (key: string, args?: Record<string, unknown>) => string;
};

const taskInfo = ref<FlowTaskInfo>();
const loadError = ref('');

/** 一次选人请求：转办/加签/减签共用同一个弹窗 */
interface UserPickRequest {
  apply: (users: User[]) => void;
  mode: 'multiple' | 'single';
  title: string;
}

const userSource = createUserSelectorSource();
const userPick = ref<null | UserPickRequest>(null);
const userPickOpen = ref(false);
/** 模式在打开时确定，用 key 重建弹窗避免复用上一次的会话状态 */
const userPickKey = ref(0);

function openUserPick(request: UserPickRequest) {
  userPick.value = request;
  userPickKey.value += 1;
  userPickOpen.value = true;
}

function handleUserPicked(items: SelectorItem[]) {
  const users = items
    .map((item) => item.raw as undefined | User)
    .filter((user): user is User => Boolean(user));
  userPick.value?.apply(users);
  userPickOpen.value = false;
}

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

const openTask = useModalOpenTask({
  setLoading: (loading) => modalApi.modalLoading(loading),
  onError: (error) => {
    loadError.value =
      error instanceof Error
        ? error.message
        : t('pages.workflow.components.flowInterfere.loadFailed');
  },
});

const [BasicModal, modalApi] = useVbenModal({
  title: t('pages.workflow.components.flowInterfere.title'),
  width: 800,
  fullscreenButton: false,
  onOpenChange(isOpen) {
    if (!isOpen) {
      taskInfo.value = undefined;
      loadError.value = '';
    }
    return openTask.run(isOpen, async (isCurrent) => {
      const { taskId } = modalApi.getData() as { taskId: string };
      const info = await getTaskByTaskId(taskId);
      if (!isCurrent()) return;
      taskInfo.value = info;
    });
  },
});

/**
 * 转办
 */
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
    <Alert
      v-if="loadError"
      class="mb-4"
      type="error"
      show-icon
      :message="loadError"
    />
    <Descriptions
      v-if="taskInfo"
      :column="2"
      :items="items"
      bordered
      size="small"
    />
    <SelectorDialog
      :key="userPickKey"
      v-model:open="userPickOpen"
      :columns="userSelectorColumns(t)"
      :labels="userSelectorLabels(t)"
      :mode="userPick?.mode ?? 'single'"
      :source="userSource"
      :status-options="userStatusOptions(t)"
      :title="userPick?.title ?? ''"
      @finish="handleUserPicked"
    />
    <JumpModal @complete="emit('complete')" />
    <template #footer>
      <template v-if="showMultiActions">
        <a-button
          @click="
            openUserPick({
              apply: handleAddSignature,
              mode: 'multiple',
              title: $t('pages.workflow.components.common.addSign'),
            })
          "
        >
          {{ $t('pages.workflow.components.common.addSign') }}
        </a-button>
        <a-button
          @click="
            openUserPick({
              apply: handleReductionSignature,
              mode: 'multiple',
              title: $t('pages.workflow.components.common.reduceSign'),
            })
          "
        >
          {{ $t('pages.workflow.components.common.reduceSign') }}
        </a-button>
      </template>
      <a-button
        @click="
          openUserPick({
            apply: handleTransfer,
            mode: 'single',
            title: $t('pages.workflow.components.common.transfer'),
          })
        "
      >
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
