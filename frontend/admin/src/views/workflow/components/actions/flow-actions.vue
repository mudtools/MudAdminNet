<script setup lang="ts">
import type { User } from '@/api/core/user';
import type { WorkflowListItem } from '@/api/workflow/task/model';
import type { DropdownEmits, MenuItemType } from 'antdv-next';

import type { ApprovalType, OnlineFormHandle } from '../type';

import { computed, h } from 'vue';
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
import { Dropdown, Space } from 'antdv-next';

import { approvalModal, approvalRejectionModal, flowInterfereModal } from '..';
import { approveWithReasonModal } from '../helper';
import userSelectModal from '../user-select-modal.vue';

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
}
const props = defineProps<Props>();

const emit = defineEmits<{
  reload: [];
}>();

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

async function handleCancel() {
  window.modal.confirm({
    title: '提示',
    content: '确定要撤销该申请吗？',
    centered: true,
    okButtonProps: { danger: true },
    onOk: async () => {
      await cancelProcessApply({
        businessId: props.task!.businessId ?? '',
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
    title: '当前办理人',
    content: users.length
      ? users.map((user) => user.nickName || String(user.userId)).join('、')
      : '当前任务没有办理人',
  });
}

function handleRemove() {
  window.modal.confirm({
    title: '提示',
    content: '确定删除该申请吗？',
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
 * 「我发起的」的载体是实例行，taskId 由后端 FlowInstanceVo.currentTaskIds 下发（ADR-10）；
 * 「全部待办」（admin）行本身就是任务行，直接用 row.id。
 */
function handleUrge(taskIds: (number | string | undefined)[]) {
  const taskIdList = taskIds
    .filter((id): id is number | string => id !== undefined && id !== '')
    .map((id) => String(id));
  if (taskIdList.length === 0) {
    window.message.warning('当前没有待办任务可催办');
    return;
  }
  approveWithReasonModal({
    title: '催办',
    description: `将向 ${taskIdList.length} 个待办节点发送站内信提醒，可填写催办说明`,
    okDanger: false,
    onOk: async (reason) => {
      const count = await urgeTask({
        taskIdList,
        message: reason || undefined,
      });
      window.message.success(`已通知 ${count} 人`);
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
    title: '提示',
    content: '确认撤回该审批？撤回后该任务会重新回到你的待办。',
    centered: true,
    onOk: async () => {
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
  });
  rejectionModalApi.open();
}

/**
 * 审批终止
 */
function handleTermination() {
  approveWithReasonModal({
    title: '审批终止',
    description: '确定终止当前审批流程吗？',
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
  });
  approvalModalApi.open();
}

/**
 * 委托
 */
const [DelegationModal, delegationModalApi] = useVbenModal({
  connectedComponent: userSelectModal,
});
function handleDelegation(userList: User[]) {
  if (userList.length === 0) return;
  const current = userList[0];
  approveWithReasonModal({
    title: '委托',
    description: `确定委托给[${current?.nickName}]吗?`,
    onOk: async (reason) => {
      await taskOperation(
        { taskId: props.task!.id, userId: current!.userId, message: reason },
        'delegateTask',
      );
      emit('reload');
    },
  });
}

/**
 * 转办
 */
const [TransferModal, transferModalApi] = useVbenModal({
  connectedComponent: userSelectModal,
});
function handleTransfer(userList: User[]) {
  if (userList.length === 0) return;
  const current = userList[0];
  approveWithReasonModal({
    title: '转办',
    description: `确定转办给[${current?.nickName}]吗?`,
    onOk: async (reason) => {
      await taskOperation(
        { taskId: props.task!.id, userId: current!.userId, message: reason },
        'transferTask',
      );
      emit('reload');
    },
  });
}

const [AddSignatureModal, addSignatureModalApi] = useVbenModal({
  connectedComponent: userSelectModal,
});
function handleAddSignature(userList: User[]) {
  if (userList.length === 0) return;
  const userIds = userList.map((user) => user.userId);
  window.modal.confirm({
    title: '提示',
    content: '确认加签吗?',
    centered: true,
    onOk: async () => {
      await taskOperation({ taskId: props.task!.id, userIds }, 'addSignature');
      emit('reload');
    },
  });
}

const [ReductionSignatureModal, reductionSignatureModalApi] = useVbenModal({
  connectedComponent: userSelectModal,
});
function handleReductionSignature(userList: User[]) {
  if (userList.length === 0) return;
  const userIds = userList.map((user) => user.userId);
  window.modal.confirm({
    title: '提示',
    content: '确认减签吗?',
    centered: true,
    onOk: async () => {
      await taskOperation(
        { taskId: props.task!.id, userIds },
        'reductionSignature',
      );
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
const [UpdateAssigneeModal, updateAssigneeModalApi] = useVbenModal({
  connectedComponent: userSelectModal,
});
function handleUpdateAssignee(userList: User[]) {
  if (userList.length === 0) return;
  const current = userList[0];
  if (!current) return;
  window.modal.confirm({
    title: '修改办理人',
    content: `确定修改办理人为${current?.nickName}吗?`,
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
    title: '认领任务',
    content: '认领后该待办将由你办理，确定认领吗？',
    centered: true,
    onOk: async () => {
      await claimTask(props.task!.id);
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
      label: '委托',
      icon: h(UserOutlined),
    });
  }
  if (buttonPermissions?.transfer) {
    list.push({
      key: 'transfer',
      label: '转办',
      icon: h(RollbackOutlined),
    });
  }
  if (showMultiActions.value && buttonPermissions?.addSign) {
    list.push({
      key: 'addSign',
      label: '加签',
      icon: h(UsergroupAddOutlined),
    });
  }
  if (showMultiActions.value && buttonPermissions?.subSign) {
    list.push({
      key: 'subSign',
      label: '减签',
      icon: h(UsergroupDeleteOutlined),
    });
  }
  return list;
});

const handleMenuClick: DropdownEmits['menuClick'] = (e) => {
  const { key } = e;
  switch (key) {
    case 'addSign': {
      addSignatureModalApi.open();
      break;
    }
    case 'subSign': {
      reductionSignatureModalApi.open();
      break;
    }
    case 'transfer': {
      transferModalApi.open();
      break;
    }
    case 'trust': {
      delegationModalApi.open();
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
          撤销申请
        </a-button>
        <a-button
          variant="outlined"
          color="primary"
          v-if="editable"
          :icon="h(EditOutlined)"
          @click="handleEdit"
        >
          重新编辑
        </a-button>
        <a-button
          v-if="editableAndRemoveable && canRemoveInstance"
          variant="outlined"
          color="danger"
          :icon="h(EditOutlined)"
          @click="handleRemove"
        >
          删除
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
          催办
        </a-button>
      </Space>
      <Space v-if="type === 'finish' && canEditTask">
        <a-button
          variant="outlined"
          color="primary"
          :icon="h(RollbackOutlined)"
          @click="handleTakeBack"
        >
          撤回审批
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
          通过
        </a-button>
        <a-button
          v-if="buttonPermissions?.termination"
          variant="outlined"
          color="danger"
          :icon="h(ExclamationCircleOutlined)"
          @click="handleTermination"
        >
          终止
        </a-button>
        <a-button
          v-if="buttonPermissions?.back"
          variant="outlined"
          color="orange"
          :icon="h(ArrowLeftOutlined)"
          @click="handleRejection"
        >
          驳回
        </a-button>
        <Dropdown
          :get-popup-container="getPopupContainer"
          placement="bottomRight"
          :menu="{ items }"
          @menu-click="handleMenuClick"
        >
          <a-button v-if="showButtonOther" :icon="h(MenuOutlined)">
            其他
          </a-button>
        </Dropdown>
        <ApprovalModal @complete="$emit('reload')" />
        <RejectionModal @complete="$emit('reload')" />
        <DelegationModal
          modal-title="选择委托人"
          mode="single"
          @finish="handleDelegation"
        />
        <TransferModal
          modal-title="选择转办人"
          mode="single"
          @finish="handleTransfer"
        />
        <AddSignatureModal
          modal-title="选择加签人员"
          mode="multiple"
          @finish="handleAddSignature"
        />
        <ReductionSignatureModal
          :allow-user-ids="reductionUserIds"
          modal-title="选择减签人员"
          mode="multiple"
          @finish="handleReductionSignature"
        />
      </Space>
      <Space v-if="type === 'admin' && canEditTask">
        <a-button v-if="claimable" type="primary" @click="handleClaim">
          认领任务
        </a-button>
        <a-button @click="handleFlowInterfere"> 流程干预 </a-button>
        <a-button @click="handleCurrentUsers"> 当前办理人 </a-button>
        <a-button @click="() => updateAssigneeModalApi.open()">
          修改办理人
        </a-button>
        <a-button :icon="h(BellOutlined)" @click="handleUrge([task?.id])">
          催办
        </a-button>
        <FlowInterfereModal @complete="$emit('reload')" />
        <UpdateAssigneeModal
          modal-title="修改办理人"
          mode="single"
          @finish="handleUpdateAssignee"
        />
      </Space>
    </div>
  </div>
</template>
