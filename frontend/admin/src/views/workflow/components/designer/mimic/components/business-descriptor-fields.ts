import type { WorkflowBusinessFormFieldDescriptor } from '@mud/contracts/workflow';

import {
  CONDITION_OPERATORS,
  deriveFieldDescriptor,
  workflowFormControls,
} from '@mud/workflow/core';

/**
 * 业务描述符字段行的编辑规则（纯函数，组件与单测共用）。
 * 推导一律复用核心包 getControlSemantics / deriveFieldDescriptor，不新造规则。
 */

/** 控件类型候选：清单 controls[].types 展开去重（label 带面板分组名） */
export const CONTROL_TYPE_OPTIONS: { label: string; value: string }[] = (() => {
  const seen = new Set<string>();
  const options: { label: string; value: string }[] = [];
  for (const group of workflowFormControls.controls ?? []) {
    for (const type of group.types ?? []) {
      if (seen.has(type)) continue;
      seen.add(type);
      options.push({ label: `${group.label} · ${type}`, value: type });
    }
  }
  return options;
})();

/** 运算符候选受可视化条件支持的运算符约束 */
export function operatorOptions(field: WorkflowBusinessFormFieldDescriptor) {
  return [...CONDITION_OPERATORS].filter((operator) =>
    field.allowedOperators.includes(operator),
  );
}

/** 新增行：按控件语义整体推导默认值 */
export function createFieldDescriptor(
  field: string,
  title: string,
  controlType = 'input',
): WorkflowBusinessFormFieldDescriptor {
  return deriveFieldDescriptor({
    field,
    title,
    type: controlType,
    props: {},
  });
}

/**
 * 变更控件：按新控件语义重推 valueType/valueShape/operators 等，
 * 保留字段名/标题/路径、静态选项与用户显式勾选的 conditionable/permissionable。
 */
export function rederiveFieldDescriptor(
  field: WorkflowBusinessFormFieldDescriptor,
  controlType: string,
): WorkflowBusinessFormFieldDescriptor {
  const next = createFieldDescriptor(field.field, field.title, controlType);
  return {
    ...next,
    path: field.path || next.path,
    ...(field.options ? { options: field.options } : {}),
    ...(field.optionSource ? { optionSource: field.optionSource } : {}),
    conditionable: field.serverOwned ? false : field.conditionable,
    permissionable: field.serverOwned ? false : field.permissionable,
  };
}

/**
 * 服务端托管互斥：开启后清空运算符、不再参与条件/字段权限；
 * 关闭时按控件语义重建默认值（保留路径、静态选项与选项来源）。
 */
export function applyServerOwnedFlag(
  field: WorkflowBusinessFormFieldDescriptor,
  serverOwned: boolean,
  reason?: string,
): WorkflowBusinessFormFieldDescriptor {
  if (!serverOwned) {
    const base = createFieldDescriptor(
      field.field,
      field.title,
      field.controlType,
    );
    return {
      ...base,
      path: field.path || base.path,
      ...(field.options ? { options: field.options } : {}),
      ...(field.optionSource ? { optionSource: field.optionSource } : {}),
      serverOwned: false,
      unsupportedReason: undefined,
    };
  }
  return {
    ...field,
    allowedOperators: [],
    conditionable: false,
    permissionable: false,
    serverOwned: true,
    unsupportedReason: reason,
  };
}

/** 可条件开关：服务端托管开启时禁止打开；关闭时清空运算符 */
export function applyConditionableFlag(
  field: WorkflowBusinessFormFieldDescriptor,
  conditionable: boolean,
): WorkflowBusinessFormFieldDescriptor {
  if (field.serverOwned && conditionable) return field;
  return {
    ...field,
    allowedOperators: conditionable ? field.allowedOperators : [],
    conditionable,
  };
}

/** 序列化编辑态输入（无 route；route 由绑定注入） */
export function serializeFieldsInput(
  fields: readonly WorkflowBusinessFormFieldDescriptor[],
): string {
  return JSON.stringify(
    { schemaVersion: 1, engine: 'business-descriptor', fields },
    null,
    2,
  );
}
