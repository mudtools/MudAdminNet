<!--
  通用在线表单渲染器：唯一渲染入口（白名单由 @mud/workflow/core 表单 Schema 校验保证）。
  - 只在挂载后动态加载 @form-create/antdv-next，避免进入首屏
  - 不注册 html/raw/v-html 组件；不执行任何表达式或函数
  - 字段权限：hidden → 不渲染，readonly → 禁用（服务端仍会二次兜底）
  - form-create 必须作为宿主应用内的组件渲染：它默认 create() 会另起独立 Vue 应用，
    拿不到宿主的 ConfigProvider 主题上下文，导致皮肤色与明暗模式失效。
-->
<script setup lang="ts">
import type { FieldPermission } from '@mud/workflow/core';

import type { Component } from 'vue';

import {
  getCurrentInstance,
  onBeforeUnmount,
  onMounted,
  ref,
  shallowRef,
  useTemplateRef,
  watch,
} from 'vue';

import {
  applyFieldPermissions,
  applyFormulaValues,
  parseFormRule,
  stripSubmitFormData,
} from '@mud/workflow/core';
import { Alert } from 'antdv-next';

import { useWorkflowContext } from '../context.js';
import { loadFormRuntime, waitForFormUploadTasks } from './form-runtime';

const props = withDefaults(
  defineProps<{
    /** 包装后的 rule JSON */
    content?: null | string;
    /** 整体只读 */
    disabled?: boolean;
    /** 字段权限 */
    fieldPermissions?: null | Record<string, FieldPermission | string>;
    /** 初始数据（实例变量 formData） */
    modelValue?: Record<string, any>;
  }>(),
  {
    content: null,
    modelValue: undefined,
    disabled: false,
    fieldPermissions: null,
  },
);

const emit = defineEmits<{ change: [data: Record<string, any>] }>();

const context = useWorkflowContext();
// 当前宿主应用：form-create 运行在宿主树内才能继承 ConfigProvider 主题与 i18n
const hostApp = getCurrentInstance()?.appContext.app;

const container = useTemplateRef<HTMLDivElement>('container');
const error = ref('');
const runtimeComponent = shallowRef<Component | null>(null);
const appliedRule = ref<any[]>([]);
const optionSeed = ref<Record<string, any>>({});
let fapi: any = null;
let generation = 0;
/** 公式回写触发 onChange 时避免递归重算 */
let applyingFormula = false;

function readChangeData(args: any[]): {
  api: any;
  data: Record<string, any>;
} {
  const api = args[2]?.api ?? fapi;
  const data =
    (typeof api?.formData === 'function' ? api.formData() : undefined) ??
    (typeof fapi?.formData === 'function' ? fapi.formData() : {}) ??
    {};
  return { api, data };
}

/** 创建/重建表单实例（内容或权限变化时销毁重来，避免引擎内部状态残留） */
async function rebuild() {
  const current = ++generation;
  fapi = null;
  error.value = '';
  runtimeComponent.value = null;
  const element = container.value;
  if (!element) {
    return;
  }
  try {
    const schema = applyFieldPermissions(
      parseFormRule(props.content, {
        empty: 'throw',
        emptyMessage: '该流程尚未配置可填写的表单内容。',
      }),
      props.fieldPermissions,
    );
    appliedRule.value = schema.rule;
    optionSeed.value = {
      ...(schema.option ?? {}),
      formData: props.modelValue ?? {},
      submitBtn: false,
      resetBtn: false,
      onChange: (...args: any[]) => {
        if (current !== generation || applyingFormula) {
          return;
        }
        const { api, data } = readChangeData(args);
        const formula = applyFormulaValues(appliedRule.value, data);
        if (formula.changed) {
          applyingFormula = true;
          try {
            api?.setValue?.(formula.values);
          } finally {
            applyingFormula = false;
          }
        }
        emit(
          'change',
          stripSubmitFormData(
            {
              ...data,
              ...(formula.changed ? formula.values : {}),
            },
            { permissions: props.fieldPermissions, rule: appliedRule.value },
          ),
        );
      },
    };
    const formCreate = await loadFormRuntime(
      hostApp,
      context.api.form,
      context.i18n,
    );
    if (current !== generation) {
      return;
    }
    runtimeComponent.value = formCreate;
  } catch (cause) {
    if (current === generation) {
      error.value = cause instanceof Error ? cause.message : '表单内容解析失败';
    }
  }
}

/** form-create 组件 created 时回传 fapi，此时再按公式重算初始值 */
function bindApi(api: any) {
  fapi = api;
  const initial = applyFormulaValues(appliedRule.value, props.modelValue ?? {});
  if (initial.changed && typeof api?.setValue === 'function') {
    applyingFormula = true;
    try {
      api.setValue(initial.values);
    } finally {
      applyingFormula = false;
    }
  }
}

async function validate(): Promise<boolean> {
  if (!fapi) {
    return false;
  }
  try {
    await fapi.validate();
    return true;
  } catch {
    return false;
  }
}

function getData(): Record<string, any> {
  const data =
    fapi && typeof fapi.formData === 'function' ? fapi.formData() : {};
  return stripSubmitFormData(data, {
    permissions: props.fieldPermissions,
    rule: appliedRule.value,
  });
}

async function waitForUploads() {
  await waitForFormUploadTasks(container.value);
}

function setData(data: Record<string, any>) {
  if (fapi && typeof fapi.setValue === 'function') {
    fapi.setValue(data);
  }
}

function reset() {
  if (!fapi) {
    return;
  }
  if (typeof fapi.coverValue === 'function') {
    fapi.coverValue({});
  } else if (typeof fapi.resetFields === 'function') {
    fapi.resetFields();
  }
  fapi.clearValidateState?.();
}

onMounted(rebuild);
onBeforeUnmount(() => {
  ++generation;
  fapi = null;
});
watch(
  () => [props.content, props.fieldPermissions, props.disabled],
  () => rebuild(),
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
