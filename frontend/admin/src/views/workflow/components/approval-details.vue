<!--
审批详情
- formCustom=N：动态渲染业务表单（views/workflow/register.ts 的 flowComponentsMap）
- formCustom=Y：渲染在线表单（execute/load|hisLoad|instance 返回的 form + data + 字段权限）
-->
<script setup lang="ts">
import type { FlowExecuteVo } from '@/api/workflow/designer/model';
import type { FlowInfoResponse } from '@/api/workflow/instance/model';
import type { WorkflowListItem } from '@/api/workflow/task/model';

import type { OnlineFormHandle } from './type';

import { computed } from 'vue';
import { useRouter } from 'vue-router';

import { useI18n } from '@mud/ui/locales';
import { FormRender } from '@mud/workflow/views/start';
import { Divider, Spin } from 'antdv-next';

import { flowComponentsMap } from '../register';
import ApprovalTimeline from './approval-timeline.vue';

defineOptions({
  name: 'ApprovalDetails',
  inheritAttrs: false,
});

const props = defineProps<{
  currentFlowInfo: FlowInfoResponse;
  /** 渲染器句柄（供审批弹窗校验/取数） */
  formHandle?: OnlineFormHandle;
  /** 表单是否只读（非审批态） */
  formReadonly?: boolean;
  /** 在线表单加载结果 */
  onlineForm?: FlowExecuteVo | null;
  /** 在线表单加载失败文案 */
  onlineFormError?: string;
  /** 在线表单加载中 */
  onlineFormLoading?: boolean;
  task: WorkflowListItem;
}>();

const { t } = useI18n() as unknown as {
  t: (key: string, args?: Record<string, unknown>) => string;
};

/** 业务表单渲染：按 formPath 精确命中编译期注册表 */
const formComponent = computed(() => {
  if (props.task.formCustom === 'Y') {
    return undefined;
  }
  const key = props.task.formPath;
  return key ? flowComponentsMap.get(key) : undefined;
});

/** 实例变量中的 formData 统一转为对象 */
const onlineData = computed<Record<string, any>>(() => {
  const data = props.onlineForm?.data;
  if (!data) {
    return {};
  }
  if (typeof data === 'string') {
    try {
      return JSON.parse(data);
    } catch {
      return {};
    }
  }
  return data as Record<string, any>;
});

/** 仅审批态可编辑；已办/我发起的/只读详情整体禁用 */
const onlineReadonly = computed(() => props.formReadonly ?? true);

function bindRenderer(renderer: any) {
  props.formHandle?.bind?.(renderer ?? null);
}

/** 未命中时的明确空态：静默空白会让「表单没渲染」被误判成加载失败 */
const emptyText = computed(() => {
  if (props.task.formCustom === 'Y') {
    return (
      props.onlineFormError ||
      t('pages.workflow.components.common.onlineFormInvalid')
    );
  }
  if (!props.task.formPath) {
    return t('pages.workflow.components.approvalDetails.noBusinessForm');
  }
  return t('pages.workflow.components.approvalDetails.businessFormRouted', {
    path: businessRoute.value,
  });
});

/** 外挂表单只做登记：form_custom='N' 时为业务页面路由，提供跳转入口 */
const businessRoute = computed(() =>
  (props.task.formPath ?? '').replace(/^\/+/, ''),
);

const router = useRouter();

function openBusinessPage() {
  if (!businessRoute.value) {
    return;
  }
  router
    .push({
      path: `/${businessRoute.value}`,
      query: { id: props.task.businessId ?? '' },
    })
    .catch(() => {
      window.message.warning(
        t('pages.workflow.components.common.businessPageMissing', {
          path: businessRoute.value,
        }),
      );
    });
}
</script>

<template>
  <div>
    <template v-if="task.formCustom === 'Y'">
      <div v-if="onlineFormLoading" class="flex justify-center py-6">
        <Spin />
      </div>
      <FormRender
        v-else-if="onlineForm?.form?.formContent"
        :key="task.id"
        :ref="bindRenderer"
        :content="onlineForm.form.formContent"
        :model-value="onlineData"
        :disabled="onlineReadonly"
        :field-permissions="onlineForm.fieldPermissions"
      />
      <div
        v-else
        class="text-muted-foreground border-border rounded-md border border-dashed px-4 py-6 text-center text-sm"
      >
        {{ emptyText }}
      </div>
    </template>
    <component
      :is="formComponent"
      v-else-if="formComponent"
      :business-id="task.businessId ?? ''"
    />
    <div
      v-else
      class="text-muted-foreground border-border flex flex-col items-center gap-3 rounded-md border border-dashed px-4 py-6 text-center text-sm"
    >
      <span>{{ emptyText }}</span>
      <a v-if="businessRoute" @click="openBusinessPage">
        {{ $t('pages.workflow.components.common.goToBusinessPage') }}
      </a>
    </div>
    <Divider />
    <ApprovalTimeline :list="currentFlowInfo.list" />
  </div>
</template>
