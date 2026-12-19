/** 移动端控件映射：form-create 类型归一为端内可渲染控件，不支持类型显式降级。 */

import type { RuleNode } from '@mud/workflow/core';

import type {
  StartFormControl,
  StartFormOption,
  StartFormOptionSource,
} from './types.js';

import { $t as t } from '@/locales';
import { REMOTE_SOURCE_KEY_PATTERN } from '@mud/workflow/core';

const UNSUPPORTED_REASON_KEYS: Record<string, string> = {
  aTransfer: 'pages.app.start.unsupportedReasons.aTransfer',
  cascader: 'pages.app.start.unsupportedReasons.cascader',
  fcEditor: 'pages.app.start.unsupportedReasons.fcEditor',
  signaturePad: 'pages.app.start.unsupportedReasons.signaturePad',
  tableForm: 'pages.app.start.unsupportedReasons.tableForm',
  tree: 'pages.app.start.unsupportedReasons.tree',
};

export interface ControlResolution {
  control: StartFormControl;
  multiple: boolean;
  optionSource?: StartFormOptionSource;
  options: StartFormOption[];
  unsupportedReason?: string;
}

function isRecord(value: unknown): value is RuleNode {
  return Boolean(value) && typeof value === 'object' && !Array.isArray(value);
}

function textOf(value: unknown): string {
  return typeof value === 'string' ? value.trim() : '';
}

function boolOf(value: unknown): boolean {
  return value === true;
}

export function normalizeOptions(raw: unknown): StartFormOption[] {
  if (!Array.isArray(raw)) return [];
  const result: StartFormOption[] = [];
  for (const item of raw) {
    if (!isRecord(item)) continue;
    const value = item.value;
    if (
      typeof value !== 'string' &&
      typeof value !== 'boolean' &&
      !(typeof value === 'number' && Number.isFinite(value))
    ) {
      continue;
    }
    const label = item.label;
    result.push({
      label: typeof label === 'string' && label.trim() ? label : String(value),
      value,
      ...(item.disabled === true ? { disabled: true } : {}),
    });
  }
  return result;
}

/** 静态选项是否为单层结构（含 children 的树形选项移动端不渲染）。 */
function isFlatOptions(raw: unknown): boolean {
  if (!Array.isArray(raw)) return false;
  return raw.every((item) => !isRecord(item) || item.children === undefined);
}

export function resolveControl(
  type: string,
  node: RuleNode,
  props: RuleNode,
): ControlResolution {
  const multiple = boolOf(props.multiple);
  const staticOptions = normalizeOptions(node.options);
  const unsupported = (reason: string): ControlResolution => ({
    control: 'unsupported',
    multiple,
    options: [],
    unsupportedReason: reason,
  });

  switch (type) {
    case 'aTreeSelect': {
      if (!isFlatOptions(node.options)) {
        return unsupported(t('pages.app.start.unsupported.treeHierarchy'));
      }
      return {
        control: multiple ? 'multi' : 'single',
        multiple,
        optionSource: { kind: 'static' },
        options: staticOptions,
      };
    }
    case 'billCode':
      return { control: 'billCode', multiple: false, options: [] };
    case 'checkbox':
      return {
        control: 'multi',
        multiple: true,
        optionSource: { kind: 'static' },
        options: staticOptions,
      };
    case 'datePicker':
    case 'timePicker': {
      const kind = textOf(props.type).toLowerCase();
      const range = kind.endsWith('range') || boolOf(props.range) || multiple;
      const isDate = type === 'datePicker';
      return {
        control: isDate
          ? range
            ? 'dateRange'
            : 'date'
          : range
            ? 'timeRange'
            : 'time',
        multiple: range,
        options: [],
      };
    }
    case 'deptSelect':
      return {
        control: multiple ? 'multi' : 'single',
        multiple,
        // i18n-ignore 后端办理人类型枚举值
        optionSource: { handlerType: '部门', kind: 'handler' },
        options: [],
      };
    case 'dictSelect': {
      const dictType = textOf(props.dictType);
      if (!dictType) {
        return unsupported(t('pages.app.start.unsupported.dictTypeMissing'));
      }
      return {
        control: multiple ? 'multi' : 'single',
        multiple,
        optionSource: { dictType, kind: 'dict' },
        options: [],
      };
    }
    case 'div':
      return { control: 'text', multiple: false, options: [] };
    case 'group':
    case 'subForm':
      return { control: 'text', multiple: false, options: [] };
    case 'input': {
      const inputType = textOf(props.type);
      return {
        control:
          inputType === 'textarea'
            ? 'textarea'
            : inputType === 'password'
              ? 'password'
              : 'text',
        multiple: false,
        options: [],
      };
    }
    case 'inputNumber':
      return { control: 'number', multiple: false, options: [] };
    case 'radio':
      return {
        control: 'single',
        multiple: false,
        optionSource: { kind: 'static' },
        options: staticOptions,
      };
    case 'rate':
      return { control: 'rate', multiple: false, options: [] };
    case 'remoteSelect': {
      const sourceKey = textOf(props.sourceKey);
      if (!REMOTE_SOURCE_KEY_PATTERN.test(sourceKey)) {
        return unsupported(
          t('pages.app.start.unsupported.remoteSourceKeyMissing'),
        );
      }
      return {
        control: multiple ? 'multi' : 'single',
        multiple,
        optionSource: { kind: 'remote', sourceKey },
        options: [],
      };
    }
    case 'select':
      return {
        control: multiple ? 'multi' : 'single',
        multiple,
        optionSource: { kind: 'static' },
        options: staticOptions,
      };
    case 'slider':
      return boolOf(props.range)
        ? unsupported(t('pages.app.start.unsupported.rangeSlider'))
        : { control: 'slider', multiple: false, options: [] };
    case 'switch':
      return { control: 'switch', multiple: false, options: [] };
    case 'upload':
      return { control: 'upload', multiple: true, options: [] };
    case 'userSelect':
      return {
        control: multiple ? 'multi' : 'single',
        multiple,
        // i18n-ignore 后端办理人类型枚举值
        optionSource: { handlerType: '用户', kind: 'handler' },
        options: [],
      };
    default: {
      const key = UNSUPPORTED_REASON_KEYS[type];
      return unsupported(
        key
          ? t(key)
          : t('pages.app.start.unsupported.unknownControl', { type }),
      );
    }
  }
}
