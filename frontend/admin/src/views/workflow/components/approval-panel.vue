<!--
加载顺序：先取流程信息（flowInfo）再渲染业务表单；审批（approve）与流程监控（admin）额外请求 getTask，
分别用于按钮权限与认领所需的 taskVersion 乐观锁。
-->
<script setup lang="ts">
import type { FlowExecuteVo } from '@/api/workflow/designer/model';
import type { FlowInfoResponse } from '@/api/workflow/instance/model';
import type { FlowTaskInfo, WorkflowListItem } from '@/api/workflow/task/model';
import type { TabsProps } from 'antdv-next';

import type { ApprovalType, OnlineFormHandle } from './type';

import { computed, h, onBeforeUnmount, reactive, ref, watch } from 'vue';

import {
  executeHisLoad,
  executeInstance,
  executeLoad,
} from '@/api/workflow/designer';
import { flowInfo } from '@/api/workflow/instance';
import { getTaskByTaskId } from '@/api/workflow/task';
import { Fallback, VbenAvatar } from '@/components';
import { useAccess } from '@/components/access';
import { renderDict } from '@/utils/render';
import { CopyOutlined } from '@antdv-next/icons';
import { cn, DictEnum, formatDateTime } from '@mud/foundation';
import { useI18n } from '@mud/ui/locales';
import { useClipboard } from '@vueuse/core';
import { Alert, Button, Card, Divider, Tabs } from 'antdv-next';

import { FlowActions } from './actions';
import ApprovalDetails from './approval-details.vue';
import FlowPreview from './flow-preview.vue';

defineOptions({
  name: 'ApprovalPanel',
  inheritAttrs: false,
});

const props = defineProps<Props>();

/**
 * 下面按钮点击后会触发的事件
 */
defineEmits<{ reload: [] }>();

const { t } = useI18n() as unknown as {
  t: (key: string, args?: Record<string, unknown>) => string;
};

interface Props {
  /**
   * 行数据(list)的info
   */
  task?: WorkflowListItem;
  /**
   * 审批类型
   */
  type: ApprovalType;
}

/**
 * 任务详情：list 行数据不含按钮权限与 taskVersion，需按 taskId 单独获取
 */
const taskDetail = ref<FlowTaskInfo>();
/**
 * 按钮权限
 */
const buttonPermissions = computed(() => {
  const record: Record<string, boolean> = {};
  if (!taskDetail.value) {
    return record;
  }
  (taskDetail.value.buttonList ?? []).forEach((code) => {
    record[code] = true;
  });
  return record;
});

const { hasAccessByCodes } = useAccess();

const showFooter = computed(() => {
  if (props.type === 'readonly') {
    return false;
  }
  // 审批类动作与「撤回(拿回)」后端均要求 workflow:task:edit；
  // 无该码时不渲染空页脚（否则留一条空白操作栏）
  if (
    ['approve', 'finish'].includes(props.type) &&
    !hasAccessByCodes(['workflow:task:edit'])
  ) {
    return false;
  }
  // 我发起的 && [已完成, 已作废] 不显示
  if (
    props.type === 'myself' &&
    ['finish', 'invalid'].includes(props.task?.flowStatus ?? '')
  ) {
    return false;
  }
  // 我的已办：只有流程仍在运行态时才可能出现「撤回(拿回)」
  if (
    props.type === 'finish' &&
    !['back', 'draft', 'waiting'].includes(props.task?.flowStatus ?? '')
  ) {
    return false;
  }
  if (loadError.value) {
    return false;
  }
  if (props.type === 'approve') {
    if (!taskDetail.value) {
      return false;
    }
    // 在线表单未就绪时不能按普通表单提交，否则会丢失编辑结果。
    if (
      props.task?.formCustom === 'Y' &&
      (!onlineForm.value?.form || onlineFormError.value)
    ) {
      return false;
    }
  }
  return true;
});

const currentFlowInfo = ref<FlowInfoResponse>();
/**
 * 在线表单加载结果（formCustom=Y 时才有值）
 */
const onlineForm = ref<FlowExecuteVo>();
const onlineFormLoading = ref(false);
const onlineFormError = ref('');

/**
 * 在线表单句柄：渲染器挂载后回填真实方法，审批弹窗据此校验/取数。
 * 使用可变对象透传，避免跨多级组件透传 ref。
 */
const onlineFormHandle = reactive<OnlineFormHandle>({
  validate: async () => false,
  getData: () => ({}),
});
onlineFormHandle.bind = (renderer) => {
  // 解绑同样覆盖旧方法，防止任务切换后提交到上一个渲染器
  onlineFormHandle.validate = renderer
    ? () => renderer.validate()
    : async () => false;
  onlineFormHandle.getData = renderer ? () => renderer.getData() : () => ({});
  onlineFormHandle.waitForUploads = renderer
    ? () => renderer.waitForUploads()
    : undefined;
};

let loadToken = 0;

/** 按审批类型选择在线表单来源；令牌与任务快照共同防止旧响应覆盖新任务 */
async function loadOnlineForm(task: WorkflowListItem, token: number) {
  if (token !== loadToken || props.task !== task) {
    return;
  }
  onlineForm.value = undefined;
  onlineFormError.value = '';
  onlineFormLoading.value = false;
  onlineFormHandle.validate = async () => false;
  onlineFormHandle.getData = () => ({});
  onlineFormHandle.waitForUploads = undefined;
  if (task.formCustom !== 'Y') {
    return;
  }
  onlineFormLoading.value = true;
  try {
    const result =
      props.type === 'myself'
        ? await executeInstance(task.id)
        : ['admin', 'approve'].includes(props.type)
          ? await executeLoad(task.id)
          : await executeHisLoad(task.id);
    if (token === loadToken && props.task === task) {
      onlineForm.value = result;
    }
  } catch (error) {
    if (token === loadToken && props.task === task) {
      onlineFormError.value =
        error instanceof Error
          ? error.message
          : t('pages.workflow.components.common.onlineFormLoadFailed');
    }
  } finally {
    if (token === loadToken && props.task === task) {
      onlineFormLoading.value = false;
    }
  }
}

/**
 * card的loading状态
 */
const loading = ref(false);
const loadError = ref('');

// 存放所有请求取消函数
const abortList: (() => void)[] = [];
let loadingTimer: ReturnType<typeof setTimeout>;

async function handleLoadInfo(task: undefined | WorkflowListItem) {
  const token = ++loadToken;
  clearTimeout(loadingTimer);
  loading.value = false;
  // 先失效全部旧请求，再重置当前任务可见状态
  abortList.forEach((abort) => abort());
  abortList.length = 0;
  currentFlowInfo.value = undefined;
  taskDetail.value = undefined;
  loadError.value = '';
  const onlinePromise = task ? loadOnlineForm(task, token) : Promise.resolve();
  if (!task) {
    return;
  }
  try {
    loadingTimer = setTimeout(() => {
      if (token === loadToken) {
        loading.value = true;
      }
    }, 300);

    /**
     * 只读类型（我发起的/我的已办/已办只读）不取任务详情
     */
    if (props.type !== 'approve' && props.type !== 'admin') {
      const flowRespApi = flowInfo(task.businessId ?? '');
      abortList.push(flowRespApi.abort);
      const [flowResp] = await Promise.all([flowRespApi, onlinePromise]);
      if (token === loadToken && props.task === task) {
        currentFlowInfo.value = flowResp;
      }
      return;
    }

    /**
     * getTaskByTaskId 提供按钮权限与 taskVersion；
     * admin 入口的「认领」同样要按版本做乐观锁，否则并发认领会互相覆盖
     */
    const flowInfoApi = flowInfo(task.businessId ?? '');
    const taskRespApi = getTaskByTaskId(task.id);
    abortList.push(flowInfoApi.abort, taskRespApi.abort);

    const [flowResp, taskResp] = await Promise.all([
      flowInfoApi,
      taskRespApi,
      onlinePromise,
    ]);

    if (token === loadToken && props.task === task) {
      currentFlowInfo.value = flowResp;
      taskDetail.value = taskResp;
    }
  } catch (error) {
    if (token === loadToken) {
      loadError.value =
        error instanceof Error
          ? error.message
          : t('pages.workflow.components.approvalPanel.loadFailed');
    }
  } finally {
    clearTimeout(loadingTimer);
    if (token === loadToken) {
      loading.value = false;
    }
  }
}

watch(() => props.task, handleLoadInfo, { immediate: true });
onBeforeUnmount(() => {
  ++loadToken;
  abortList.forEach((abort) => abort());
});

/**
 * 不加legacy在本地开发没有问题
 * 打包后在一些设备会无法复制 使用legacy来保证兼容性
 */
const { copy } = useClipboard({ legacy: true });
async function handleCopy(text: string) {
  await copy(text);
  window.message.success(
    t('pages.workflow.components.approvalPanel.copySuccess'),
  );
}

const tabItems = computed<TabsProps['items']>(() => {
  if (!currentFlowInfo.value) {
    return [];
  }
  return [
    {
      key: '1',
      label: t('pages.workflow.components.approvalPanel.tabDetail'),
      content: h(ApprovalDetails, {
        currentFlowInfo: currentFlowInfo.value,
        task: props.task!,
        onlineForm: onlineForm.value,
        onlineFormLoading: onlineFormLoading.value,
        onlineFormError: onlineFormError.value,
        formReadonly: props.type !== 'approve',
        formHandle: onlineFormHandle,
      }),
    },
    {
      forceRender: false,
      key: '2',
      label: t('pages.workflow.components.approvalPanel.tabChart'),
      content: h(FlowPreview, {
        businessId: props.task?.businessId ?? '',
        instanceId: currentFlowInfo.value.instanceId,
      }),
    },
  ];
});
</script>

<template>
  <div :class="cn('thin-scrollbar', 'flex flex-1 overflow-y-hidden')">
    <Card
      v-if="task"
      :styles="{ body: { overflowY: 'auto', height: '100%' } }"
      :loading="loading"
      class="thin-scrollbar flex-1 overflow-y-hidden"
      size="small"
    >
      <template #title>
        <div class="flex items-center gap-2">
          <div>
            {{
              $t('pages.workflow.components.approvalPanel.number', {
                id: task.id,
              })
            }}
          </div>
          <CopyOutlined class="cursor-pointer" @click="handleCopy(task.id)" />
        </div>
      </template>

      <template #extra>
        <a-button size="small" @click="() => handleLoadInfo(task)">
          <div class="flex items-center justify-center">
            <span class="size-24px icon-[material-symbols--refresh]"></span>
          </div>
        </a-button>
      </template>

      <div class="flex flex-col gap-5 p-4">
        <div class="flex flex-col gap-3">
          <div class="flex items-center gap-2">
            <div class="text-2xl font-bold">
              {{ task.businessTitle ?? task.flowName }}
            </div>
            <div>
              <component
                :is="
                  renderDict(task.flowStatus ?? '', DictEnum.WF_BUSINESS_STATUS)
                "
              />
            </div>
          </div>

          <div class="flex items-center gap-2">
            <VbenAvatar
              :alt="task?.createByName ?? ''"
              class="bg-primary! size-[28px] rounded-full text-white"
              src=""
            />

            <span>{{ task.createByName }}</span>

            <div class="flex items-center opacity-50">
              <div class="flex items-center gap-1">
                <span class="icon-[bxs--category-alt] size-[16px]"></span>
                {{
                  $t(
                    'pages.workflow.components.approvalPanel.flowCategoryLabel',
                    {
                      name: task.categoryName,
                    },
                  )
                }}
              </div>

              <Divider type="vertical" />

              <div class="flex items-center gap-1">
                <span class="icon-[mdi--clock-outline] size-[16px]"></span>
                {{
                  $t(
                    'pages.workflow.components.approvalPanel.submitTimeLabel',
                    {
                      time: formatDateTime(task.createTime ?? undefined),
                    },
                  )
                }}
              </div>
            </div>
          </div>
        </div>

        <Alert
          v-if="loadError"
          type="error"
          show-icon
          :message="loadError"
          class="mb-4"
        >
          <template #action>
            <Button size="small" @click="handleLoadInfo(task)">
              {{ $t('pages.workflow.components.common.retry') }}
            </Button>
          </template>
        </Alert>
        <Tabs
          v-else-if="currentFlowInfo"
          :key="task.id"
          class="flex-1"
          :items="tabItems"
          :destroy-on-hidden="true"
        />
      </div>

      <!-- 固定底部 占位高度 -->
      <div class="h-[58px]"></div>
      <FlowActions
        v-if="showFooter"
        :type="type"
        :task="task"
        :button-permissions="buttonPermissions"
        :online-form="onlineForm?.form ? onlineFormHandle : undefined"
        :task-version="taskDetail?.taskVersion"
        @reload="$emit('reload')"
      />
    </Card>

    <slot v-else name="empty">
      <Fallback
        :title="$t('pages.workflow.components.approvalPanel.selectFromLeft')"
      />
    </slot>
  </div>
</template>
