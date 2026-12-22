<!--
  通用在线表单渲染器：唯一渲染入口（白名单由 @mud/workflow/core 表单 Schema 校验保证）。
  - 只在挂载后动态加载 @form-create/antdv-next，避免进入首屏
  - 不注册 html/raw/v-html 组件；不执行任何表达式或函数
  - 字段权限：hidden → 不渲染，readonly → 禁用（服务端仍会二次兜底）
-->
<script setup lang="ts">
import type { FieldPermission } from '@mud/workflow/core';

import { onBeforeUnmount, onMounted, ref, useTemplateRef, watch } from 'vue';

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

const container = useTemplateRef<HTMLDivElement>('container');
const error = ref('');
let fapi: any = null;
let generation = 0;
/** 已应用字段权限的 rule，提交剥离与公式回算都基于它 */
let appliedRule: any[] = [];
/** 公式回写触发 onChange 时避免递归重算 */
let applyingFormula = false;

/** 创建/重建表单实例（内容或权限变化时销毁重来，避免引擎内部状态残留） */
async function rebuild() {
  const current = ++generation;
  destroy();
  error.value = '';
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
    appliedRule = schema.rule;
    const formCreate = await loadFormRuntime(
      undefined,
      context.api.form,
      context.i18n,
    );
    if (current !== generation) {
      return;
    }
    fapi = formCreate.create(schema.rule, {
      ...(schema.option ?? {}),
      el: element,
      formData: props.modelValue ?? {},
      submitBtn: false,
      resetBtn: false,
      onChange: (...args: any[]) => {
        if (current !== generation || applyingFormula) {
          return;
        }
        const api = args[2]?.api ?? fapi;
        const data =
          (typeof api?.formData === 'function' ? api.formData() : getData()) ??
          {};
        const formula = applyFormulaValues(appliedRule, data);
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
            { permissions: props.fieldPermissions, rule: appliedRule },
          ),
        );
      },
    });
    if (props.disabled && typeof fapi?.disabled === 'function') {
      fapi.disabled(true);
    }
    // 初始数据同样按公式重算（前端只影响交互，服务端发起/办理时再次覆盖）
    const initial = applyFormulaValues(appliedRule, props.modelValue ?? {});
    if (initial.changed && typeof fapi?.setValue === 'function') {
      applyingFormula = true;
      try {
        fapi.setValue(initial.values);
      } finally {
        applyingFormula = false;
      }
    }
  } catch (cause) {
    if (current === generation) {
      error.value = cause instanceof Error ? cause.message : '表单内容解析失败';
    }
  }
}

function destroy() {
  if (fapi && typeof fapi.destroy === 'function') {
    fapi.destroy();
  }
  fapi = null;
  appliedRule = [];
  if (container.value) {
    container.value.innerHTML = '';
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
    rule: appliedRule,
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
  destroy();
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
    <div
      v-show="!error"
      ref="container"
      class="w-full"
      data-workflow-form-root
    />
  </div>
</template>
