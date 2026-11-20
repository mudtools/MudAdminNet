<!--
审批详情
动态渲染要显示的内容 需要再flowComponentsMap先定义好组件
-->
<script setup lang="ts">
import type { FlowInfoResponse } from '@/api/workflow/instance/model';
import type { TaskInfo } from '@/api/workflow/task/model';

import type { FlowComponentsMapMapKey } from '../register';

import { computed } from 'vue';

import { Divider } from 'antdv-next';

import { ApprovalTimeline } from '.';
import { flowComponentsMap } from '../register';

defineOptions({
  name: 'ApprovalDetails',
  inheritAttrs: false,
});

const props = defineProps<{
  currentFlowInfo: FlowInfoResponse;
  task: TaskInfo;
}>();

/**
 * 业务表单渲染：按 formPath 精确命中编译期注册表。
 * formCustom=Y 走在线表单（S4，未启用）→ 不查组件映射，避免把数字表单 id 当业务路由用。
 */
const formComponent = computed(() => {
  if (props.task.formCustom === 'Y') {
    return undefined;
  }
  const key = props.task.formPath;
  return key ? flowComponentsMap[key as FlowComponentsMapMapKey] : undefined;
});

/** 未命中时的明确空态：静默空白会让「表单没渲染」被误判成加载失败 */
const emptyText = computed(() => {
  if (props.task.formCustom === 'Y') {
    return '该流程节点绑定了在线表单，在线表单模块尚未启用，请改用业务表单路径。';
  }
  if (!props.task.formPath) {
    return '该流程未绑定业务表单，审批详情仅展示流程时间线。';
  }
  return `业务表单未注册：${props.task.formPath}（需在 views/workflow/register.ts 的 flowComponentsMap 中登记）`;
});
</script>

<template>
  <div>
    <!--
     动态渲染要显示的内容 需要再flowDescriptionsMap先定义好组件
     business-id为业务ID 必传
    -->
    <component
      :is="formComponent"
      v-if="formComponent"
      :business-id="task.businessId"
    />
    <div
      v-else
      class="text-muted-foreground border-border rounded-md border border-dashed px-4 py-6 text-center text-sm"
    >
      {{ emptyText }}
    </div>
    <Divider />
    <ApprovalTimeline :list="currentFlowInfo.list" />
  </div>
</template>
