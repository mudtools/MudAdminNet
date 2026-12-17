import type { FormRuleSchema } from '@mud/workflow/views/start';

import type { ControlFieldItem, ControlValueType } from './form-control-utils';

import { computed, ref } from 'vue';

import { useI18n } from '@mud/ui/locales';
import {
  CONTROL_CONDITIONS,
  CONTROL_METHODS,
  validateFormRule,
} from '@mud/workflow/views/start';
import { message } from 'antdv-next';

import {
  collectControlFields,
  controlEntryText,
  inferControlValueType,
  parseControlValue as parseControlValueText,
} from './form-control-utils';

export type { ControlFieldItem, ControlValueType };

export interface FormControlModeDeps {
  applySchema: (value: FormRuleSchema) => void;
  disabled: () => boolean;
  getSchema: () => FormRuleSchema;
}

const controlConditionLabels: Record<string, string> = {
  '!=': 'pages.workflow.form.control.conditionNotEqual',
  '<': 'pages.workflow.form.control.conditionLess',
  '<=': 'pages.workflow.form.control.conditionLessEqual',
  '==': 'pages.workflow.form.control.conditionEqual',
  '>': 'pages.workflow.form.control.conditionGreater',
  '>=': 'pages.workflow.form.control.conditionGreaterEqual',
  empty: 'pages.workflow.form.control.conditionEmpty',
  in: 'pages.workflow.form.control.conditionIn',
  notEmpty: 'pages.workflow.form.control.conditionNotEmpty',
  notIn: 'pages.workflow.form.control.conditionNotIn',
};

const controlMethodLabels: Record<string, string> = {
  disabled: 'pages.workflow.form.control.methodDisabled',
  display: 'pages.workflow.form.control.methodDisplay',
  required: 'pages.workflow.form.control.methodRequired',
};

/** 声明式字段联动：源字段按条件触发目标字段方法（禁用/隐藏/必填） */
export function useFormControlMode(deps: FormControlModeDeps) {
  const { t } = useI18n() as unknown as {
    t: (key: string, args?: Record<string, unknown>) => string;
  };

  const controlOpen = ref(false);
  const controlSchema = ref<FormRuleSchema>();
  const controlFields = ref<ControlFieldItem[]>([]);
  const controlSourceKey = ref('');
  const controlTarget = ref('');
  const controlMethod = ref('disabled');
  const controlCondition = ref('==');
  const controlValueType = ref<ControlValueType>('string');
  const controlValue = ref('');
  const controlEditingIndex = ref<null | number>(null);
  const controlError = ref('');

  const controlMethodOptions = computed(() =>
    CONTROL_METHODS.map((value) => ({
      label: t(controlMethodLabels[value] ?? value),
      value,
    })),
  );
  const controlConditionOptions = computed(() =>
    CONTROL_CONDITIONS.map((value) => ({
      label: t('pages.workflow.form.control.optionFormat', {
        label: t(controlConditionLabels[value] ?? value),
        value,
      }),
      value,
    })),
  );
  const controlValueTypeOptions = computed<
    { label: string; value: ControlValueType }[]
  >(() => [
    {
      label: t('pages.workflow.form.control.valueTypeString'),
      value: 'string',
    },
    {
      label: t('pages.workflow.form.control.valueTypeNumber'),
      value: 'number',
    },
    {
      label: t('pages.workflow.form.control.valueTypeBoolean'),
      value: 'boolean',
    },
    { label: t('pages.workflow.form.control.valueTypeJson'), value: 'json' },
  ]);
  const controlSourceOptions = computed(() =>
    controlFields.value.map((item) => ({
      label: t('pages.workflow.form.control.sourceOption', {
        path: item.path,
        title: item.title,
      }),
      value: item.key,
    })),
  );
  const controlSource = computed(() =>
    controlFields.value.find((item) => item.key === controlSourceKey.value),
  );
  const controlTargetOptions = computed(() =>
    controlFields.value
      .filter((item) => item.scopeId === controlSource.value?.scopeId)
      .map((item) => ({
        label: t('pages.workflow.form.control.targetOption', {
          title: item.title,
          field: item.field,
        }),
        value: item.field,
      })),
  );
  const controlEntries = computed(() => {
    const control = controlSource.value?.node.control;
    return Array.isArray(control) ? control : [];
  });
  const controlNeedsValue = computed(
    () => !['empty', 'notEmpty'].includes(controlCondition.value),
  );

  function resetControlEditor() {
    controlTarget.value = '';
    controlMethod.value = 'disabled';
    controlCondition.value = '==';
    controlValueType.value = 'string';
    controlValue.value = '';
    controlEditingIndex.value = null;
    controlError.value = '';
  }

  function openControl() {
    if (deps.disabled()) return;
    controlSchema.value = deps.getSchema();
    controlFields.value = collectControlFields(
      controlSchema.value.rule ?? [],
      t,
    );
    if (controlFields.value.length === 0) {
      message.warning(t('pages.workflow.form.control.noFields'));
      return;
    }
    controlSourceKey.value =
      controlFields.value.find((item) => item.key === controlSourceKey.value)
        ?.key ??
      controlFields.value[0]?.key ??
      '';
    resetControlEditor();
    controlOpen.value = true;
  }

  function editControl(index: number) {
    const entry = controlEntries.value[index];
    if (!entry || typeof entry !== 'object') return;
    controlEditingIndex.value = index;
    controlTarget.value = Array.isArray(entry.rule)
      ? String(entry.rule[0] ?? '')
      : '';
    controlMethod.value = CONTROL_METHODS.includes(entry.method)
      ? entry.method
      : 'disabled';
    controlCondition.value = CONTROL_CONDITIONS.includes(entry.condition)
      ? entry.condition
      : '==';
    controlValueType.value = inferControlValueType(entry.value);
    controlValue.value =
      entry.value === undefined
        ? ''
        : typeof entry.value === 'string'
          ? entry.value
          : JSON.stringify(entry.value);
    controlError.value = '';
  }

  function onControlConditionChange() {
    if (['in', 'notIn'].includes(controlCondition.value)) {
      controlValueType.value = 'json';
    } else if (controlValueType.value === 'json') {
      controlValueType.value = 'string';
    }
    controlError.value = '';
  }

  function parseControlValue() {
    return parseControlValueText(
      controlValue.value,
      controlValueType.value,
      controlCondition.value,
      controlNeedsValue.value,
    );
  }

  function commitControl() {
    if (deps.disabled()) return;
    const source = controlSource.value;
    if (!source || !controlSchema.value) {
      controlError.value = t('pages.workflow.form.control.sourceMissing');
      return;
    }
    if (controlEntries.value.length === 0) delete source.node.control;
    const errors = validateFormRule(controlSchema.value);
    if (errors.length > 0) {
      controlError.value = errors[0] ?? '';
      return;
    }
    deps.applySchema(controlSchema.value);
    controlOpen.value = false;
    message.success(t('pages.workflow.form.control.applied'));
  }

  function applyControl() {
    const source = controlSource.value;
    const target = controlTargetOptions.value.find(
      (item) => item.value === controlTarget.value,
    );
    if (!source || !target) {
      controlError.value = t('pages.workflow.form.control.targetRequired');
      return;
    }
    if (source.field === target.value) {
      controlError.value = t('pages.workflow.form.control.selfTarget');
      return;
    }
    const parsed = parseControlValue();
    if (!parsed.ok) {
      controlError.value =
        controlValueType.value === 'json'
          ? t('pages.workflow.form.control.jsonInvalid')
          : controlValueType.value === 'boolean'
            ? t('pages.workflow.form.control.booleanInvalid')
            : t('pages.workflow.form.control.numberInvalid');
      return;
    }
    const entry: Record<string, unknown> = {
      condition: controlCondition.value,
      method: controlMethod.value,
      rule: [target.value],
    };
    if (controlNeedsValue.value) entry.value = parsed.value;
    const nextControl = Array.isArray(source.node.control)
      ? [...source.node.control]
      : [];
    if (controlEditingIndex.value === null) nextControl.push(entry);
    else nextControl[controlEditingIndex.value] = entry;
    source.node.control = nextControl;
    commitControl();
  }

  function removeControl(index: number) {
    const source = controlSource.value;
    if (!source || !Array.isArray(source.node.control)) return;
    source.node.control.splice(index, 1);
    if (controlEditingIndex.value === index) {
      resetControlEditor();
    } else if (
      controlEditingIndex.value !== null &&
      controlEditingIndex.value > index
    ) {
      controlEditingIndex.value--;
    }
    commitControl();
  }

  function formatControlEntry(entry: any) {
    return controlEntryText(entry, t);
  }

  return {
    controlCondition,
    controlConditionOptions,
    controlEntries,
    controlError,
    controlFields,
    controlMethod,
    controlMethodOptions,
    controlNeedsValue,
    controlOpen,
    controlSourceKey,
    controlSourceOptions,
    controlTarget,
    controlTargetOptions,
    controlValue,
    controlValueType,
    controlValueTypeOptions,
    controlEntryText: formatControlEntry,
    editControl,
    onControlConditionChange,
    openControl,
    applyControl,
    removeControl,
    resetControlEditor,
  };
}
