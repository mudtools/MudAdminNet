<script setup lang="ts">
import type { User } from '@/api/core/user';
import type { WorkflowListItem } from '@/api/workflow/task/model';
import type { SelectorItem } from '@mud/selectors';
import type { DropdownEmits, MenuItemType } from 'antdv-next';

import type { ApprovalType, OnlineFormHandle } from '../type';

import { computed, h, ref } from 'vue';
import { useRouter } from 'vue-router';

import {
  cancelProcessApply,
  deleteByInstanceIds,
} from '@/api/workflow/instance';
import {
  claimTask,
  currentTaskAllUser,
  takeBack,
  taskOperation,
  terminationTask,
  updateAssignee,
  urgeTask,
} from '@/api/workflow/task';
import { useVbenModal } from '@/components';
import { useAccess } from '@/components/access';
import {
  createUserSelectorSource,
  userSelectorColumns,
  userSelectorLabels,
  userStatusOptions,
} from '@/components/selectors';
import { getPopupContainer } from '@/utils';
import {
  ArrowLeftOutlined,
  BellOutlined,
  CheckOutlined,
  EditOutlined,
  ExclamationCircleOutlined,
  MenuOutlined,
  RollbackOutlined,
  UsergroupAddOutlined,
  UsergroupDeleteOutlined,
  UserOutlined,
} from '@antdv-next/icons';
import { cn } from '@mud/foundation';
import { SelectorDialog } from '@mud/ui/business/selector';
import { useI18n } from '@mud/ui/locales';
import { Dropdown, Space } from 'antdv-next';

import approvalModal from '../approval-modal.vue';
import approvalRejectionModal from '../approval-rejection-modal.vue';
import {
  completeApprovalWrite,
  createApprovalWriteMeta,
} from '../approval-write';
import flowInterfereModal from '../flow-interfere-modal.vue';
import { approveWithReasonModal } from '../helper';

interface Props {
  /**
   * 行数据的taskInfo?
   */
  task?: WorkflowListItem;
  /**
   * 审批类型 根据不同类型显示按钮
   */
  type: ApprovalType;
  /**
   * 为审批类型时候 显示的按钮(按钮权限)
   */
  buttonPermissions: Record<string, boolean>;
  /**
   * 在线表单句柄（节点 formCustom=Y 时由审批面板传入；存在即走 execute/handle）
   */
  onlineForm?: OnlineFormHandle;
  /**
   * 任务乐观锁版本（来自 getTaskByTaskId 详情）；缺失时仅携带幂等键
   */
  taskVersion?: null | number;
}
const props = defineProps<Props>();

const emit = defineEmits<{
  reload: [];
}>();

const { t } = useI18n() as unknown as {
  t: (key: string, args?: Record<string, unknown>) => string;
};

/**
 * 拿回/催办/改派/流程干预在后端均要求 workflow:task:edit，
 * 前端必须同一口径显隐，否则无权限用户"点得到但 403"。
 */
const { hasAccessByCodes } = useAccess();
const canEditTask = computed(() => hasAccessByCodes(['workflow:task:edit']));
/** 撤销申请 / 删除实例分别对应后端 workflow:instance:cancel / workflow:instance:remove */
const canCancelInstance = computed(() =>
  hasAccessByCodes(['workflow:instance:cancel']),
);
const canRemoveInstance = computed(() =>
  hasAccessByCodes(['workflow:instance:remove']),
);

// 是否显示 `其他` 按钮
const showButtonOther = computed(() => {
  const moreCollections = new Set(['addSign', 'subSign', 'transfer', 'trust']);
  return Object.keys(props.buttonPermissions).some(
    (key) => moreCollections.has(key) && props.buttonPermissions[key],
  );
});

// 进行中 可以撤销
const revocable = computed(() => props.task?.flowStatus === 'waiting');

/** 「我发起的」可催办：实例审批中且后端回填了当前待办任务 id */
const urgeable = computed(
  () =>
    props.task?.flowStatus === 'waiting' &&
    'currentTaskIds' in props.task &&
    (props.task.currentTaskIds?.length ?? 0) > 0,
);
/**
 * 「全部待办」行（FlowTaskVo）才带认领标记；实例/历史行没有该字段。
 */
const claimable = computed(
  () => !!props.task && 'claimable' in props.task && props.task.claimable,
);
/** 减签候选人来自待办行的 assigneeIds；其他行没有该字段，传空表示不限制。 */
const reductionUserIds = computed(() =>
  props.task && 'assigneeIds' in props.task
    ? (props.task.assigneeIds ?? '')
    : '',
);

/** 一次选人请求：由触发者提供提交动作与模式，弹窗本身与业务无关 */
interface UserPickRequest {
  allowKeys?: string[];
  apply: (users: User[]) => void;
  mode: 'multiple' | 'single';
  title: string;
}

const userSource = createUserSelectorSource();
const userPick = ref<null | UserPickRequest>(null);
const userPickOpen = ref(false);
/** 模式/允许范围在打开时确定，用 key 重建弹窗避免复用上一次的会话状态 */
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

function handleUpdateAssigneeClick() {
  openUserPick({
    apply: handleUpdateAssignee,
    mode: 'single',
    title: t('pages.workflow.components.flowActions.updateAssignee'),
  });
}

async function handleCancel() {
  window.modal.confirm({
    title: t('pages.common.tip'),
    content: t('pages.workflow.components.flowActions.cancelConfirm'),
    centered: true,
    okButtonProps: { danger: true },
    onOk: async () => {
      await cancelProcessApply({
        businessId: props.task!.businessId ?? '',
        // i18n-ignore：提交后端的审批意见，属业务数据
        message: '申请人撤销流程！',
      });
      emit('reload');
    },
  });
}

/**
 * 是否可编辑/删除
 */
const editableAndRemoveable = computed(() => {
  if (!props.task) {
    return false;
  }
  return ['back', 'cancel', 'draft'].includes(props.task.flowStatus ?? '');
});

const router = useRouter();
/** 在线表单由发起页承载，不能把 formPath（flow_form.id）当成业务路由重新编辑。 */
const editable = computed(
  () =>
    editableAndRemoveable.value &&
    props.task?.formCustom !== 'Y' &&
    Boolean(props.task?.formPath),
);
function handleEdit() {
  const path = props.task?.formPath;
  const businessId = props.task?.businessId;
  if (path && businessId) {
    router.push({ path, query: { businessId } });
  }
}

async function handleCurrentUsers() {
  const taskId = props.task?.id;
  if (!taskId) {
    return;
  }
  const users = await currentTaskAllUser(taskId);
  window.modal.info({
    title: t('pages.workflow.components.flowActions.currentAssignees'),
    content: users.length
      ? users
          .map((user) => user.nickName || String(user.userId))
          .join(t('pages.workflow.components.flowActions.nameSeparator'))
      : t('pages.workflow.components.flowActions.noAssignee'),
  });
}

function handleRemove() {
  window.modal.confirm({
    title: t('pages.common.tip'),
    content: t('pages.workflow.components.flowActions.removeConfirm'),
    centered: true,
    okButtonProps: { danger: true },
    onOk: async () => {
      await deleteByInstanceIds([props.task!.id]);
      emit('reload');
    },
  });
}

/**
 * 催办：向当前待办办理人发站内信。
 * 「我发起的」的载体是实例行，taskId 由后端 FlowInstanceVo.currentTaskIds 下发；
 * 「全部待办」（admin）行本身就是任务行，直接用 row.id。
 */
function handleUrge(taskIds: (number | string | undefined)[]) {
  const taskIdList = taskIds
    .filter((id): id is number | string => id !== undefined && id !== '')
    .map((id) => String(id));
  if (taskIdList.length === 0) {
    window.message.warning(
      t('pages.workflow.components.flowActions.noUrgeTask'),
    );
    return;
  }
  approveWithReasonModal({
    title: t('pages.workflow.components.flowActions.urge'),
    description: t('pages.workflow.components.flowActions.urgeDescription', {
      count: taskIdList.length,
    }),
    okDanger: false,
    onOk: async (reason) => {
      const count = await urgeTask({
        taskIdList,
        message: reason || undefined,
      });
      window.message.success(
        t('pages.workflow.components.flowActions.urgeSuccess', { count }),
      );
      emit('reload');
    },
  });
}

/**
 * 拿回（撤回自己刚办结的任务，流程回到该节点重新待办）。
 * hisTaskId 即「我的已办」行 id（后端 FlowHisTaskVo.Id）；后续节点已办理时后端拒绝并给出文案。
 */
function handleTakeBack() {
  window.modal.confirm({
    title: t('pages.common.tip'),
    content: t('pages.workflow.components.flowActions.takeBackConfirm'),
    centered: true,
    onOk: async () => {
      // i18n-ignore：提交后端的审批意见，属业务数据
      await takeBack({ hisTaskId: props.task!.id, message: '审批人撤回' });
      emit('reload');
    },
  });
}

/**
 * 审批驳回
 */
const [RejectionModal, rejectionModalApi] = useVbenModal({
  connectedComponent: approvalRejectionModal,
});
function handleRejection() {
  rejectionModalApi.setData({
    taskId: props.task?.id,
    nodeCode: props.task?.nodeCode,
    onlineForm: props.onlineForm,
    taskVersion: props.taskVersion,
  });
  rejectionModalApi.open();
}

/**
 * 审批终止
 */
function handleTermination() {
  approveWithReasonModal({
    title: t('pages.workflow.components.flowActions.terminate'),
    description: t('pages.workflow.components.common.terminateConfirm'),
    onOk: async (reason) => {
      await terminationTask({ taskId: props.task!.id, comment: reason });
      emit('reload');
    },
  });
}

/**
 * 审批通过
 */
const [ApprovalModal, approvalModalApi] = useVbenModal({
  connectedComponent: approvalModal,
});
function handleApproval() {
  const { buttonPermissions } = props;
  // 是否具有抄送权限
  const copyPermission = buttonPermissions?.copy ?? false;
  // 是否具有选人权限
  const assignPermission = buttonPermissions?.pop ?? false;
  approvalModalApi.setData({
    taskId: props.task?.id,
    copyPermission,
    assignPermission,
    onlineForm: props.onlineForm,
    taskVersion: props.taskVersion,
  });
  approvalModalApi.open();
}

/**
 * 委托
 */
function handleDelegation(userList: User[]) {
  if (userList.length === 0) return;
  const current = userList[0];
  approveWithReasonModal({
    title: t('pages.workflow.components.flowActions.delegate'),
    description: t('pages.workflow.components.flowActions.delegateConfirm', {
      name: current?.nickName,
    }),
    onOk: async (reason) => {
      const taskId = props.task!.id;
      const meta = createApprovalWriteMeta(
        taskId,
        'delegateTask',
        props.taskVersion,
      );
      await taskOperation(
        { taskId, userId: current!.userId, message: reason },
        'delegateTask',
        meta,
      );
      completeApprovalWrite(taskId, 'delegateTask');
      emit('reload');
    },
  });
}

/**
 * 转办
 */
function handleTransfer(userList: User[]) {
  if (userList.length === 0) return;
  const current = userList[0];
  approveWithReasonModal({
    title: t('pages.workflow.components.flowActions.transfer'),
    description: t('pages.workflow.components.flowActions.transferConfirm', {
      name: current?.nickName,
    }),
    onOk: async (reason) => {
      const taskId = props.task!.id;
      const meta = createApprovalWriteMeta(
        taskId,
        'transferTask',
        props.taskVersion,
      );
      await taskOperation(
        { taskId, userId: current!.userId, message: reason },
        'transferTask',
        meta,
      );
      completeApprovalWrite(taskId, 'transferTask');
      emit('reload');
    },
  });
}

function handleAddSignature(userList: User[]) {
  if (userList.length === 0) return;
  const userIds = userList.map((user) => user.userId);
  window.modal.confirm({
    title: t('pages.common.tip'),
    content: t('pages.workflow.components.common.addSignConfirm'),
    centered: true,
    onOk: async () => {
      const taskId = props.task!.id;
      const meta = createApprovalWriteMeta(
        taskId,
        'addSignature',
        props.taskVersion,
      );
      await taskOperation({ taskId, userIds }, 'addSignature', meta);
      completeApprovalWrite(taskId, 'addSignature');
      emit('reload');
    },
  });
}

function handleReductionSignature(userList: User[]) {
  if (userList.length === 0) return;
  const userIds = userList.map((user) => user.userId);
  window.modal.confirm({
    title: t('pages.common.tip'),
    content: t('pages.workflow.components.common.reduceSignConfirm'),
    centered: true,
    onOk: async () => {
      const taskId = props.task!.id;
      const meta = createApprovalWriteMeta(
        taskId,
        'reductionSignature',
        props.taskVersion,
      );
      await taskOperation({ taskId, userIds }, 'reductionSignature', meta);
      completeApprovalWrite(taskId, 'reductionSignature');
      emit('reload');
    },
  });
}

// 流程干预
const [FlowInterfereModal, flowInterfereModalApi] = useVbenModal({
  connectedComponent: flowInterfereModal,
});
function handleFlowInterfere() {
  flowInterfereModalApi.setData({ taskId: props.task?.id });
  flowInterfereModalApi.open();
}

// 修改办理人
function handleUpdateAssignee(userList: User[]) {
  if (userList.length === 0) return;
  const current = userList[0];
  if (!current) return;
  window.modal.confirm({
    title: t('pages.workflow.components.flowActions.updateAssignee'),
    content: t('pages.workflow.components.flowActions.updateAssigneeConfirm', {
      name: current?.nickName,
    }),
    centered: true,
    onOk: async () => {
      await updateAssignee([props.task!.id], current.userId);
      emit('reload');
    },
  });
}

/**
 * 认领候选池任务：节点无人可审（兜底 candidate）生成的无办理人待办，
 * 首位认领人成为办理人，之后按普通待办处理。
 */
function handleClaim() {
  window.modal.confirm({
    title: t('pages.workflow.components.flowActions.claim'),
    content: t('pages.workflow.components.flowActions.claimConfirm'),
    centered: true,
    onOk: async () => {
      const taskId = props.task!.id;
      const meta = createApprovalWriteMeta(taskId, 'claim', props.taskVersion);
      await claimTask(taskId, meta);
      completeApprovalWrite(taskId, 'claim');
      emit('reload');
    },
  });
}

/**
 * 是否显示 加签/减签操作
 * 加签/减签由节点按钮权限（addSign/subSign）判定
 */
const showMultiActions = computed(() => {
  const { buttonPermissions } = props;
  return Boolean(buttonPermissions?.addSign || buttonPermissions?.subSign);
});

const items = computed(() => {
  const list: MenuItemType[] = [];
  const { buttonPermissions } = props;

  if (buttonPermissions?.trust) {
    list.push({
      key: 'trust',
      label: t('pages.workflow.components.common.delegate'),
      icon: h(UserOutlined),
    });
  }
  if (buttonPermissions?.transfer) {
    list.push({
      key: 'transfer',
      label: t('pages.workflow.components.common.transfer'),
      icon: h(RollbackOutlined),
    });
  }
  if (showMultiActions.value && buttonPermissions?.addSign) {
    list.push({
      key: 'addSign',
      label: t('pages.workflow.components.common.addSign'),
      icon: h(UsergroupAddOutlined),
    });
  }
  if (showMultiActions.value && buttonPermissions?.subSign) {
    list.push({
      key: 'subSign',
      label: t('pages.workflow.components.common.reduceSign'),
      icon: h(UsergroupDeleteOutlined),
    });
  }
  return list;
});

const handleMenuClick: DropdownEmits['menuClick'] = (e) => {
  const { key } = e;
  switch (key) {
    case 'addSign': {
      openUserPick({
        apply: handleAddSignature,
        mode: 'multiple',
        title: t('pages.workflow.components.flowActions.selectAddSign'),
      });
      break;
    }
    case 'subSign': {
      openUserPick({
        allowKeys: reductionUserIds.value
          ? reductionUserIds.value.split(',').filter(Boolean)
          : [],
        apply: handleReductionSignature,
        mode: 'multiple',
        title: t('pages.workflow.components.flowActions.selectReduceSign'),
      });
      break;
    }
    case 'transfer': {
      openUserPick({
        apply: handleTransfer,
        mode: 'single',
        title: t('pages.workflow.components.flowActions.selectTransfer'),
      });
      break;
    }
    case 'trust': {
      openUserPick({
        apply: handleDelegation,
        mode: 'single',
        title: t('pages.workflow.components.flowActions.selectDelegate'),
      });
      break;
    }
  }
};
</script>

<template>
  <div
    :class="
      cn(
        'absolute bottom-0 left-0',
        'border-t-solid border-t-[1px]',
        'bg-card w-full p-3',
        'z-[100]',
      )
    "
  >
    <div class="flex justify-end">
      <Space v-if="type === 'myself'">
        <a-button
          v-if="revocable && canCancelInstance"
          variant="outlined"
          color="danger"
          :icon="h(RollbackOutlined)"
          @click="handleCancel"
        >
          {{ $t('pages.workflow.components.flowActions.cancelApplication') }}
        </a-button>
        <a-button
          variant="outlined"
          color="primary"
          v-if="editable"
          :icon="h(EditOutlined)"
          @click="handleEdit"
        >
          {{ $t('pages.workflow.components.flowActions.reEdit') }}
        </a-button>
        <a-button
          v-if="editableAndRemoveable && canRemoveInstance"
          variant="outlined"
          color="danger"
          :icon="h(EditOutlined)"
          @click="handleRemove"
        >
          {{ $t('pages.common.delete') }}
        </a-button>
        <a-button
          v-if="urgeable && canEditTask"
          variant="outlined"
          color="primary"
          :icon="h(BellOutlined)"
          @click="
            handleUrge(
              task && 'currentTaskIds' in task ? task.currentTaskIds : [],
            )
          "
        >
          {{ $t('pages.workflow.components.flowActions.urge') }}
        </a-button>
      </Space>
      <Space v-if="type === 'finish' && canEditTask">
        <a-button
          variant="outlined"
          color="primary"
          :icon="h(RollbackOutlined)"
          @click="handleTakeBack"
        >
          {{ $t('pages.workflow.components.flowActions.withdrawApproval') }}
        </a-button>
      </Space>
      <!-- 通过/驳回/终止与加签转办等后端均为 workflow:task:edit -->
      <Space v-if="type === 'approve' && canEditTask">
        <a-button
          type="primary"
          variant="outlined"
          color="green"
          :icon="h(CheckOutlined)"
          @click="handleApproval"
        >
          {{ $t('pages.workflow.components.flowActions.approve') }}
        </a-button>
        <a-button
          v-if="buttonPermissions?.termination"
          variant="outlined"
          color="danger"
          :icon="h(ExclamationCircleOutlined)"
          @click="handleTermination"
        >
          {{ $t('pages.workflow.components.common.terminate') }}
        </a-button>
        <a-button
          v-if="buttonPermissions?.back"
          variant="outlined"
          color="orange"
          :icon="h(ArrowLeftOutlined)"
          @click="handleRejection"
        >
          {{ $t('pages.workflow.components.flowActions.reject') }}
        </a-button>
        <Dropdown
          :get-popup-container="getPopupContainer"
          placement="bottomRight"
          :menu="{ items }"
          @menu-click="handleMenuClick"
        >
          <a-button v-if="showButtonOther" :icon="h(MenuOutlined)">
            {{ $t('pages.workflow.components.flowActions.other') }}
          </a-button>
        </Dropdown>
        <ApprovalModal @complete="$emit('reload')" />
        <RejectionModal @complete="$emit('reload')" />
      </Space>
      <Space v-if="type === 'admin' && canEditTask">
        <a-button v-if="claimable" type="primary" @click="handleClaim">
          {{ $t('pages.workflow.components.flowActions.claim') }}
        </a-button>
        <a-button @click="handleFlowInterfere">
          {{ $t('pages.workflow.components.flowActions.flowInterfere') }}
        </a-button>
        <a-button @click="handleCurrentUsers">
          {{ $t('pages.workflow.components.flowActions.currentAssignees') }}
        </a-button>
        <a-button @click="handleUpdateAssigneeClick">
          {{ $t('pages.workflow.components.flowActions.updateAssignee') }}
        </a-button>
        <a-button :icon="h(BellOutlined)" @click="handleUrge([task?.id])">
          {{ $t('pages.workflow.components.flowActions.urge') }}
        </a-button>
        <FlowInterfereModal @complete="$emit('reload')" />
      </Space>
      <!-- 委托/转办/加签/减签/改办理人共用同一个选人弹窗 -->
      <SelectorDialog
        :key="userPickKey"
        v-model:open="userPickOpen"
        :allow-keys="userPick?.allowKeys ?? []"
        :columns="userSelectorColumns(t)"
        :labels="userSelectorLabels(t)"
        :mode="userPick?.mode ?? 'single'"
        :source="userSource"
        :status-options="userStatusOptions(t)"
        :title="userPick?.title ?? ''"
        @finish="handleUserPicked"
      />
    </div>
  </div>
</template>
