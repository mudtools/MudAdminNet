<!--
  通用在线表单渲染器：唯一渲染入口（白名单由 @mud/workflow/core 表单 Schema 校验保证）。
  - 只在挂载后动态加载 @form-create/antdv-next，避免进入首屏
  - 不注册 html/raw/v-html 组件；不执行任何表达式或函数
  - 字段权限：hidden → 不渲染，readonly → 禁用（服务端仍会二次兜底）
  - form-create 必须作为宿主应用内的组件渲染：它默认 create() 会另起独立 Vue 应用，
    拿不到宿主的 ConfigProvider 主题上下文，导致皮肤色与明暗模式失效。
-->
<script setup lang="ts">
import type { FieldPermissionMap } from '@mud/workflow/core';

import {
  getCurrentInstance,
  onBeforeUnmount,
  onMounted,
  provide,
  useTemplateRef,
  watch,
} from 'vue';

import { Alert } from 'antdv-next';

import { useWorkflowContext } from '../context.js';
import { useFormRenderEngine } from './form-render-engine';
import { waitForFormUploadTasks, workflowFormRuntimeKey } from './form-runtime';

const props = withDefaults(
  defineProps<{
    /** 包装后的 rule JSON */
    content?: null | string;
    /** 整体只读 */
    disabled?: boolean;
    /** 字段权限 */
    fieldPermissions?: FieldPermissionMap | null;
    /** 初始数据（实例变量 formData） */
    modelValue?: Record<string, unknown>;
  }>(),
  {
    content: null,
    modelValue: undefined,
    disabled: false,
    fieldPermissions: null,
  },
);

const emit = defineEmits<{ change: [data: Record<string, unknown>] }>();

const context = useWorkflowContext();
// 当前宿主应用：form-create 运行在宿主树内才能继承 ConfigProvider 主题与 i18n
const hostApp = getCurrentInstance()?.appContext.app;
// 组件级注入：每个表单实例只向自己的子树提供 API，避免宿主应用上全局覆盖
provide(workflowFormRuntimeKey, context.api.form ?? null);

const container = useTemplateRef<HTMLDivElement>('container');

const {
  appliedRule,
  bindApi,
  dispose,
  error,
  generation,
  getData,
  optionSeed,
  rebuild,
  reset,
  runtimeComponent,
  setData,
  validate,
} = useFormRenderEngine({
  content: () => props.content,
  fieldPermissions: () => props.fieldPermissions,
  formApi: context.api.form,
  hostApp,
  i18n: context.i18n,
  modelValue: () => props.modelValue,
  onChange: (data) => emit('change', data),
});

async function waitForUploads() {
  await waitForFormUploadTasks(container.value);
}

onMounted(() => {
  void rebuild();
});
onBeforeUnmount(dispose);
watch(
  () => [props.content, props.fieldPermissions, props.disabled],
  () => void rebuild(),
);
watch(
  () => props.modelValue,
  (data) => setData(data ?? {}),
);

defineExpose({ validate, getData, setData, reset, waitForUploads });
</script>

<template>
  <div class="w-full">
    <Alert v-if="error" type="error" show-icon :message="error" />
    <div v-show="!error" ref="container" class="w-full" data-workflow-form-root>
      <!-- 键随重建代数变化：内容/权限变更时整体卸载重建，避免引擎残留状态 -->
      <component
        :is="runtimeComponent"
        v-if="runtimeComponent"
        :key="generation"
        :disabled="props.disabled"
        :option="optionSeed"
        :rule="appliedRule"
        @update:api="bindApi"
      />
    </div>
  </div>
</template>
