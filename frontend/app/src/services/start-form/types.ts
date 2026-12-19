/** 移动端在线表单引擎类型：包装契约、节点树与联动/校验模型。 */

import type { FieldPermission, FormRuleSchema } from '@mud/workflow/core';

export type StartFormFieldPermission = FieldPermission;
export type StartFormSchema = FormRuleSchema;

export type StartFormOptionValue = boolean | number | string;

export interface StartFormOption {
  disabled?: boolean;
  label: string;
  value: StartFormOptionValue;
}

export type StartFormOptionSource =
  | { dictType: string; kind: 'dict' }
  // i18n-ignore 后端办理人类型枚举值
  | { handlerType: '用户' | '部门'; kind: 'handler' }
  | { kind: 'remote'; sourceKey: string }
  | { kind: 'static' };

export type StartFormControl =
  | 'billCode'
  | 'date'
  | 'dateRange'
  | 'multi'
  | 'number'
  | 'password'
  | 'rate'
  | 'single'
  | 'slider'
  | 'switch'
  | 'text'
  | 'textarea'
  | 'time'
  | 'timeRange'
  | 'unsupported'
  | 'upload';

export type StartFormNodeKind = 'container' | 'display' | 'field' | 'rows';

export interface StartFormValidateRule {
  max?: number;
  message?: string;
  min?: number;
  pattern?: string;
  required: boolean;
}

/** 声明式联动条目（rule.control），语义与后端兜底一致。 */
export interface StartFormControlRule {
  condition: string;
  method: 'disabled' | 'display' | 'required';
  targets: string[];
  value?: unknown;
}

export interface StartFormDisplay {
  text: string;
  variant: 'alert' | 'divider' | 'text' | 'title';
}

export interface StartFormNode {
  accept: string;
  children?: StartFormNode[];
  control: StartFormControl;
  controlRules: StartFormControlRule[];
  defaultValue?: unknown;
  disabled: boolean;
  display?: StartFormDisplay;
  field?: string;
  hidden: boolean;
  info: string;
  key: string;
  kind: StartFormNodeKind;
  max?: number;
  maxCount?: number;
  min?: number;
  multiple: boolean;
  optionSource?: StartFormOptionSource;
  options: StartFormOption[];
  path: string;
  placeholder: string;
  required: boolean;
  step?: number;
  title: string;
  type: string;
  unsupportedReason?: string;
  validate: StartFormValidateRule[];
}

export interface StartFormLinkageState {
  disabled?: boolean;
  hidden?: boolean;
  required?: boolean;
}
