import type { FieldPermissionMap, RuleNode } from '@mud/workflow/core';

import type { App, Component } from 'vue';
import type { I18n } from 'vue-i18n';

import type { WorkflowFormRuntimeApi } from '../api.js';

import { ref, shallowRef } from 'vue';

import {
  applyFieldPermissions,
  applyFormulaValues,
  parseFormRule,
  stripSubmitFormData,
} from '@mud/workflow/core';

import { loadFormRuntime } from './form-runtime.js';

/** form-create 运行期表单 API 的最小接口（仅使用到的成员）。 */
export interface FormApiLike {
  clearValidateState?: () => void;
  coverValue?: (values: Record<string, unknown>) => void;
  formData?: () => Record<string, unknown>;
  resetFields?: () => void;
  setValue?: (values: Record<string, unknown>) => void;
  validate?: () => Promise<unknown>;
}

export interface FormRenderEngineOptions {
  content: () => null | string | undefined;
  fieldPermissions: () => FieldPermissionMap | null | undefined;
  formApi?: WorkflowFormRuntimeApi;
  hostApp?: App;
  i18n?: I18n;
  modelValue: () => Record<string, unknown> | undefined;
  onChange: (data: Record<string, unknown>) => void;
}

function readChangeData(
  args: unknown[],
  fallback: FormApiLike | null,
): {
  api: FormApiLike | undefined;
  data: Record<string, unknown>;
} {
  const argApi = (args[2] as undefined | { api?: FormApiLike })?.api;
  const api = argApi ?? fallback ?? undefined;
  const data =
    (typeof api?.formData === 'function' ? api.formData() : undefined) ??
    (typeof fallback?.formData === 'function' ? fallback.formData() : {}) ??
    {};
  return { api, data };
}

/**
 * 表单渲染引擎：解析规则、应用字段权限、接入公式回写与提交前数据剥离，
 * 并把 form-create 的实例生命周期收敛在闭包内（内容/权限变化时整体重建）。
 */
export function useFormRenderEngine(options: FormRenderEngineOptions) {
  const error = ref('');
  const runtimeComponent = shallowRef<Component | null>(null);
  const appliedRule = ref<RuleNode[]>([]);
  const optionSeed = ref<Record<string, unknown>>({});
  const generation = ref(0);
  let fapi: FormApiLike | null = null;
  /** 公式回写触发 onChange 时避免递归重算 */
  let applyingFormula = false;

  /** 创建/重建表单实例（内容或权限变化时销毁重来，避免引擎内部状态残留） */
  async function rebuild(): Promise<void> {
    const current = ++generation.value;
    fapi = null;
    error.value = '';
    runtimeComponent.value = null;
    try {
      const schema = applyFieldPermissions(
        parseFormRule(options.content(), {
          empty: 'throw',
          emptyMessage: '该流程尚未配置可填写的表单内容。',
        }),
        options.fieldPermissions(),
      );
      appliedRule.value = schema.rule;
      optionSeed.value = {
        ...(schema.option ?? {}),
        formData: options.modelValue() ?? {},
        submitBtn: false,
        resetBtn: false,
        onChange: (...args: unknown[]) => {
          if (current !== generation.value || applyingFormula) {
            return;
          }
          const { api, data } = readChangeData(args, fapi);
          const formula = applyFormulaValues(appliedRule.value, data);
          if (formula.changed) {
            applyingFormula = true;
            try {
              api?.setValue?.(formula.values);
            } finally {
              applyingFormula = false;
            }
          }
          options.onChange(
            stripSubmitFormData(
              {
                ...data,
                ...(formula.changed ? formula.values : {}),
              },
              {
                permissions: options.fieldPermissions(),
                rule: appliedRule.value,
              },
            ),
          );
        },
      };
      const formCreate = await loadFormRuntime(
        options.hostApp,
        options.formApi,
        options.i18n,
      );
      if (current !== generation.value) {
        return;
      }
      runtimeComponent.value = formCreate as unknown as Component;
    } catch (cause) {
      if (current === generation.value) {
        error.value =
          cause instanceof Error ? cause.message : '表单内容解析失败';
      }
    }
  }

  function applyFormula(api: FormApiLike, data: Record<string, unknown>): void {
    const formula = applyFormulaValues(appliedRule.value, data);
    if (!formula.changed || typeof api.setValue !== 'function') return;
    applyingFormula = true;
    try {
      api.setValue(formula.values);
    } finally {
      applyingFormula = false;
    }
  }

  /** form-create 组件 created 时回传 fapi，此时再按公式重算初始值 */
  function bindApi(api: FormApiLike): void {
    fapi = api;
    applyFormula(api, options.modelValue() ?? {});
  }

  async function validate(): Promise<boolean> {
    if (!fapi || typeof fapi.validate !== 'function') {
      return false;
    }
    try {
      await fapi.validate();
      return true;
    } catch {
      return false;
    }
  }

  function getData(): Record<string, unknown> {
    const data =
      fapi && typeof fapi.formData === 'function' ? fapi.formData() : {};
    return stripSubmitFormData(data, {
      permissions: options.fieldPermissions(),
      rule: appliedRule.value,
    });
  }

  function setData(data: Record<string, unknown>): void {
    if (!fapi || typeof fapi.setValue !== 'function') return;
    fapi.setValue(data);
    applyFormula(fapi, data);
  }

  function reset(): void {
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

  function dispose(): void {
    generation.value += 1;
    fapi = null;
  }

  return {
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
  };
}
