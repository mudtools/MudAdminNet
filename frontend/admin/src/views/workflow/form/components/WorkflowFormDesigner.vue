<!-- 受控在线表单设计器：FcDesigner 拖拽 + JSON + 公式/联动/AI，父层持有 Schema 真源 -->
<script setup lang="ts">
import type { FormRuleSchema } from '@mud/workflow/views/start';

import {
  computed,
  defineAsyncComponent,
  getCurrentInstance,
  ref,
  toRef,
} from 'vue';
import { useRoute } from 'vue-router';

import { flowFormAiSchema } from '@/api/workflow/form';
import { useI18n } from '@mud/ui/locales';
import {
  extractFormulaReferences,
  validateFormulaExpression,
} from '@mud/workflow/core';
import {
  CONTROL_CONDITIONS,
  CONTROL_METHODS,
  HIDDEN_DESIGNER_ITEMS,
  loadFormRuntime,
  normalizeFormRule,
  stringifyFormRule,
  validateFormRule,
} from '@mud/workflow/views/start';
import {
  Alert,
  Button,
  Input,
  message,
  Modal,
  Select,
  Space,
  Switch,
  TextArea,
} from 'antdv-next';
import JsonEditorVue from 'json-editor-vue';

import { useFormSchemaEditor } from '../composables/use-form-schema-editor';
import { installDesignerControls } from './designer-controls';

// 设计器自带样式写死浅色字面量，暗色模式由 fc-designer-dark.css 按宿主 --ant-* token 覆盖
import 'form-create-antd-designer-next/src/style/index.css';
import './fc-designer-dark.css';

const props = withDefaults(
  defineProps<{
    disabled?: boolean;
    modelValue: FormRuleSchema;
    readonly?: boolean;
  }>(),
  { disabled: false, readonly: false },
);

const emit = defineEmits<{
  'update:modelValue': [FormRuleSchema];
  validation: [string[]];
}>();

const { t } = useI18n() as unknown as {
  t: (key: string, args?: Record<string, unknown>) => string;
};

const jsonEditorMode: any = 'text';
const currentApp = getCurrentInstance()?.appContext.app;

/**
 * 设计器模板与画布都通过 resolveComponent('a-layout' / 'aInput' ...) 解析 antdv 组件，
 * 解析走宿主应用上下文；loadFormRuntime 会把 antdv-next 幂等注册到当前应用。
 * 设计器模块加载后追加自定义控件（人员/部门/字典/金额）的面板项与画布预览组件。
 */
const FcDesigner = defineAsyncComponent(async () => {
  await loadFormRuntime(currentApp);
  const designer = await import('form-create-antd-designer-next');
  installDesignerControls(designer.default);
  return designer.default;
});

/** 面板裁剪按共享控件清单派生：闭合项隐藏（子表单『表格表单』等仍在闭合清单内）。 */
const designerConfig = {
  hiddenItem: HIDDEN_DESIGNER_ITEMS,
};
const designerRef = ref();
const interactionDisabled = computed(() => props.readonly || props.disabled);

const { applySchema, getSchema, handleChange, validate } = useFormSchemaEditor({
  designer: designerRef,
  disabled: interactionDisabled,
  modelValue: toRef(props, 'modelValue'),
  onUpdate: (value) => emit('update:modelValue', value),
  onValidation: (errors) => emit('validation', errors),
});

defineExpose({ applySchema, getSchema, validate });

/* ---------------- JSON 高级模式 ---------------- */
const jsonOpen = ref(false);
const jsonText = ref('');

function openJson() {
  if (interactionDisabled.value) return;
  jsonText.value = JSON.stringify(getSchema(), null, 2);
  jsonOpen.value = true;
}

function applyJson() {
  if (interactionDisabled.value) return;
  let parsed: FormRuleSchema;
  try {
    parsed = JSON.parse(jsonText.value);
  } catch {
    message.error(t('pages.workflow.form.json.invalid'));
    return;
  }
  // JSON 模式同样按存储契约归一化（允许粘贴 $required 等引擎键）
  const normalized = normalizeFormRule(parsed);
  const errors = validateFormRule(normalized);
  if (errors.length > 0) {
    message.error(errors[0]);
    return;
  }
  applySchema(normalized);
  jsonOpen.value = false;
  message.success(t('pages.workflow.form.json.applied'));
}

/* ---------------- 字段公式 ---------------- */
const formulaOpen = ref(false);
const formulaTarget = ref('');
const formulaExpr = ref('');
const formulaStrict = ref(false);
const formulaError = ref('');
const formulaFields = ref<Array<{ field: string; title: string }>>([]);
const formulaOptions = computed(() =>
  formulaFields.value.map((item) => ({
    label: `${item.title}（${item.field}）`,
    value: item.field,
  })),
);

/** 可配置公式的根层字段（布局容器同层展开；子表单行内字段不支持） */
const FORMULA_EXCLUDED_TYPES = new Set([
  'aAlert',
  'aDivider',
  'checkbox',
  'col',
  'div',
  'fcRow',
  'fcTitle',
  'group',
  'slider',
  'subForm',
  'upload',
]);

function collectFormulaFields(
  nodes: any[],
  insideSubForm = false,
  target: Array<{ field: string; title: string }> = [],
) {
  for (const node of Array.isArray(nodes) ? nodes : []) {
    if (!node || typeof node !== 'object') {
      continue;
    }
    if (Array.isArray(node.children)) {
      collectFormulaFields(node.children, insideSubForm, target);
    }
    if (
      !insideSubForm &&
      typeof node.field === 'string' &&
      !FORMULA_EXCLUDED_TYPES.has(node.type)
    ) {
      target.push({
        field: node.field,
        title: typeof node.title === 'string' ? node.title : node.field,
      });
    }
    const subRules = node.props?.rule;
    if (Array.isArray(subRules)) {
      collectFormulaFields(subRules, true, target);
    }
  }
  return target;
}

/** 根层全部字段名（公式引用可指向任意根层字段） */
function collectRootFieldNames(nodes: any[], target = new Set<string>()) {
  for (const node of Array.isArray(nodes) ? nodes : []) {
    if (!node || typeof node !== 'object') {
      continue;
    }
    if (Array.isArray(node.children)) {
      collectRootFieldNames(node.children, target);
    }
    if (typeof node.field === 'string') {
      target.add(node.field);
    }
  }
  return target;
}

function findFormulaNode(nodes: any[], field: string): any | undefined {
  for (const node of Array.isArray(nodes) ? nodes : []) {
    if (!node || typeof node !== 'object') {
      continue;
    }
    if (node.field === field) {
      return node;
    }
    const child = Array.isArray(node.children)
      ? findFormulaNode(node.children, field)
      : undefined;
    if (child) {
      return child;
    }
  }
  return undefined;
}

function loadFormula(current = getSchema(), field = formulaTarget.value) {
  const node = findFormulaNode(current.rule ?? [], field);
  formulaExpr.value =
    typeof node?.calculate?.expr === 'string' ? node.calculate.expr : '';
  formulaStrict.value = node?.calculate?.strict === true;
}

function openFormula() {
  if (interactionDisabled.value) return;
  const current = getSchema();
  formulaFields.value = collectFormulaFields(current.rule ?? []);
  if (formulaFields.value.length === 0) {
    message.warning(t('pages.workflow.form.formula.noFields'));
    return;
  }
  formulaTarget.value =
    formulaFields.value.find((item) => item.field === formulaTarget.value)
      ?.field ?? formulaFields.value[0]!.field;
  formulaError.value = '';
  loadFormula(current);
  formulaOpen.value = true;
}

function onFormulaTargetChange() {
  formulaError.value = '';
  loadFormula();
}

function applyFormula() {
  if (interactionDisabled.value) return;
  const field = formulaTarget.value;
  const expression = formulaExpr.value.trim();
  const next = getSchema();
  const node = findFormulaNode(next.rule ?? [], field);
  if (!node) {
    formulaError.value = t('pages.workflow.form.formula.targetMissing');
    return;
  }
  if (!expression) {
    delete node.calculate;
  } else {
    const syntax = validateFormulaExpression(expression);
    if (syntax) {
      formulaError.value = syntax;
      return;
    }
    const available = collectRootFieldNames(next.rule ?? []);
    for (const reference of extractFormulaReferences(expression)) {
      if (reference === field) {
        formulaError.value = t('pages.workflow.form.formula.selfReference');
        return;
      }
      if (!available.has(reference)) {
        formulaError.value = t('pages.workflow.form.formula.unknownReference', {
          field: reference,
        });
        return;
      }
    }
    node.calculate = formulaStrict.value
      ? { expr: expression, strict: true }
      : { expr: expression };
  }

  const errors = validateFormRule(next);
  if (errors.length > 0) {
    formulaError.value = errors[0]!;
    return;
  }
  applySchema(next);
  formulaOpen.value = false;
  message.success(t('pages.workflow.form.formula.applied'));
}

/* ---------------- 声明式字段联动 ---------------- */
interface ControlFieldItem {
  field: string;
  key: string;
  node: any;
  path: string;
  scopeId: string;
  title: string;
}

type ControlValueType = 'boolean' | 'json' | 'number' | 'string';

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

const CONTROL_EXCLUDED_TYPES = new Set([
  'aAlert',
  'aDivider',
  'col',
  'div',
  'fcRow',
  'fcTitle',
  'group',
  'subForm',
]);
const controlMethodLabels: Record<string, string> = {
  disabled: 'pages.workflow.form.control.methodDisabled',
  display: 'pages.workflow.form.control.methodDisplay',
  required: 'pages.workflow.form.control.methodRequired',
};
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
  { label: t('pages.workflow.form.control.valueTypeString'), value: 'string' },
  { label: t('pages.workflow.form.control.valueTypeNumber'), value: 'number' },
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

/** 布局 children 属于同层；每个子表 props.rule 使用独立字段作用域 */
function collectControlFields(
  nodes: any[],
  scopeId = '',
  scopeLabel = t('pages.workflow.form.control.rootScope'),
  pathPrefix = '',
  target: ControlFieldItem[] = [],
) {
  for (const node of Array.isArray(nodes) ? nodes : []) {
    if (!node || typeof node !== 'object' || Array.isArray(node)) {
      continue;
    }
    if (node.type === 'subForm' || node.type === 'group') {
      const field = typeof node.field === 'string' ? node.field : 'subForm';
      const subPath = `${pathPrefix}${field}[]`;
      collectControlFields(
        Array.isArray(node.props?.rule) ? node.props.rule : [],
        `${scopeId}${field}.`,
        t('pages.workflow.form.control.subFormScope', {
          name: node.title || field,
        }),
        `${subPath}.`,
        target,
      );
      continue;
    }
    if (Array.isArray(node.children)) {
      collectControlFields(
        node.children,
        scopeId,
        scopeLabel,
        pathPrefix,
        target,
      );
    }
    if (
      typeof node.field === 'string' &&
      !CONTROL_EXCLUDED_TYPES.has(node.type)
    ) {
      const path = `${pathPrefix}${node.field}`;
      target.push({
        field: node.field,
        key: `${scopeId}${node.field}`,
        node,
        path: `${scopeLabel} / ${path}`,
        scopeId,
        title: typeof node.title === 'string' ? node.title : node.field,
      });
    }
  }
  return target;
}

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
  if (interactionDisabled.value) return;
  controlSchema.value = getSchema();
  controlFields.value = collectControlFields(controlSchema.value.rule ?? []);
  if (controlFields.value.length === 0) {
    message.warning(t('pages.workflow.form.control.noFields'));
    return;
  }
  controlSourceKey.value =
    controlFields.value.find((item) => item.key === controlSourceKey.value)
      ?.key ?? controlFields.value[0]!.key;
  resetControlEditor();
  controlOpen.value = true;
}

function inferControlValueType(value: unknown): ControlValueType {
  if (Array.isArray(value) || (value && typeof value === 'object')) {
    return 'json';
  }
  if (typeof value === 'number') {
    return 'number';
  }
  if (typeof value === 'boolean') {
    return 'boolean';
  }
  return 'string';
}

function editControl(index: number) {
  const entry = controlEntries.value[index];
  if (!entry || typeof entry !== 'object') {
    return;
  }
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

function parseControlValue(): { ok: boolean; value?: unknown } {
  if (!controlNeedsValue.value) {
    return { ok: true };
  }
  const text = controlValue.value;
  if (controlValueType.value === 'string') {
    return { ok: true, value: text };
  }
  if (controlValueType.value === 'number') {
    const value = Number(text);
    return text.trim() && Number.isFinite(value)
      ? { ok: true, value }
      : { ok: false };
  }
  if (controlValueType.value === 'boolean') {
    return text === 'true' || text === 'false'
      ? { ok: true, value: text === 'true' }
      : { ok: false };
  }
  try {
    const value = JSON.parse(text);
    if (
      ['in', 'notIn'].includes(controlCondition.value) &&
      !Array.isArray(value)
    ) {
      return { ok: false };
    }
    return { ok: true, value };
  } catch {
    return { ok: false };
  }
}

function commitControl() {
  if (interactionDisabled.value) return;
  const source = controlSource.value;
  if (!source || !controlSchema.value) {
    controlError.value = t('pages.workflow.form.control.sourceMissing');
    return;
  }
  if (controlEntries.value.length === 0) {
    delete source.node.control;
  }
  const errors = validateFormRule(controlSchema.value);
  if (errors.length > 0) {
    controlError.value = errors[0]!;
    return;
  }
  applySchema(controlSchema.value);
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
  if (controlNeedsValue.value) {
    entry.value = parsed.value;
  }
  const nextControl = Array.isArray(source.node.control)
    ? [...source.node.control]
    : [];
  if (controlEditingIndex.value === null) {
    nextControl.push(entry);
  } else {
    nextControl[controlEditingIndex.value] = entry;
  }
  source.node.control = nextControl;
  commitControl();
}

function removeControl(index: number) {
  const source = controlSource.value;
  if (!source || !Array.isArray(source.node.control)) {
    return;
  }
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

function controlEntryText(entry: any) {
  if (!entry || typeof entry !== 'object') {
    return t('pages.workflow.form.control.invalidEntry');
  }
  const targets = Array.isArray(entry.rule)
    ? entry.rule.join(t('pages.workflow.form.control.separator'))
    : t('pages.workflow.form.control.noTarget');
  const condition = entry.condition ?? '==';
  const value =
    condition === 'empty' || condition === 'notEmpty'
      ? condition
      : `${condition} ${JSON.stringify(entry.value)}`;
  const method = entry.method ?? 'disabled';
  return `${targets} · ${t(controlMethodLabels[method] ?? method)} · ${value}`;
}

/* ---------------- AI 生成 ---------------- */
const aiOpen = ref(false);
const aiPrompt = ref('');
const aiLoading = ref(false);
// AI 接口的表单 id 可选；表单库沿用路由 id，复用工作台时仍可基于当前画布增量生成。
const route = useRoute();
const routeFormId = route?.query.id;

function openAi() {
  if (interactionDisabled.value) return;
  aiPrompt.value = '';
  aiOpen.value = true;
}

async function generateByAi() {
  if (interactionDisabled.value) return;
  const prompt = aiPrompt.value.trim();
  if (prompt.length < 5) {
    message.warning(t('pages.workflow.form.ai.promptMin'));
    return;
  }
  if (prompt.length > 2000) {
    message.warning(t('pages.workflow.form.ai.promptMax'));
    return;
  }
  aiLoading.value = true;
  try {
    const current = getSchema();
    const result = await flowFormAiSchema(
      routeFormId === undefined ? undefined : String(routeFormId),
      {
        prompt,
        // 当前画布内容作为增量基线，避免覆盖尚未保存的调整
        existingSchema: current.rule?.length
          ? stringifyFormRule(current)
          : undefined,
      },
    );
    if (!result.success || !result.schema) {
      message.error(result.message || t('pages.workflow.form.ai.noSchema'));
      return;
    }
    let parsed: FormRuleSchema;
    try {
      parsed = JSON.parse(result.schema);
    } catch {
      message.error(t('pages.workflow.form.ai.invalidJson'));
      return;
    }
    aiOpen.value = false;
    jsonText.value = JSON.stringify(parsed, null, 2);
    jsonOpen.value = true;
    message.success(
      result.modelKey
        ? t('pages.workflow.form.ai.generatedWithModel', {
            model: result.modelKey,
          })
        : t('pages.workflow.form.ai.generated'),
    );
  } catch (error) {
    message.error(
      error instanceof Error
        ? error.message
        : t('pages.workflow.form.ai.failed'),
    );
  } finally {
    aiLoading.value = false;
  }
}
</script>

<template>
  <div class="workflow-form-designer">
    <div class="designer-toolbar">
      <Space>
        <Button v-if="!interactionDisabled" @click="openJson">
          {{ $t('pages.workflow.form.json.mode') }}
        </Button>
        <Button v-if="!interactionDisabled" @click="openFormula">
          {{ $t('pages.workflow.form.formula.tab') }}
        </Button>
        <Button v-if="!interactionDisabled" @click="openControl">
          {{ $t('pages.workflow.form.control.tab') }}
        </Button>
        <Button v-if="!interactionDisabled" @click="openAi">
          {{ $t('pages.workflow.form.ai.button') }}
        </Button>
      </Space>
    </div>

    <div class="designer-body">
      <FcDesigner
        ref="designerRef"
        height="100%"
        :disabled="interactionDisabled"
        :config="designerConfig"
        @change="handleChange"
      />
    </div>

    <Modal
      v-model:open="jsonOpen"
      :title="$t('pages.workflow.form.json.modalTitle')"
      width="820px"
      :ok-text="$t('pages.workflow.form.json.apply')"
      @ok="applyJson"
    >
      <div class="h-[520px] w-full">
        <JsonEditorVue
          v-model="jsonText"
          class="h-full"
          :mode="jsonEditorMode"
          :main-menu-bar="false"
          :status-bar="false"
        />
      </div>
    </Modal>

    <Modal
      v-model:open="formulaOpen"
      :title="$t('pages.workflow.form.formula.tab')"
      width="620px"
      :ok-text="$t('pages.workflow.form.formula.apply')"
      @ok="applyFormula"
    >
      <div class="flex flex-col gap-3">
        <div>
          <div class="text-muted-foreground mb-1 text-xs">
            {{ $t('pages.workflow.form.formula.target') }}
          </div>
          <Select
            v-model:value="formulaTarget"
            class="w-full"
            show-search
            option-filter-prop="label"
            :options="formulaOptions"
            @change="onFormulaTargetChange"
          />
        </div>
        <div>
          <div class="text-muted-foreground mb-1 text-xs">
            {{ $t('pages.workflow.form.formula.exprHint') }}
          </div>
          <TextArea
            v-model:value="formulaExpr"
            :rows="4"
            :maxlength="512"
            :placeholder="$t('pages.workflow.form.formula.exprPlaceholder')"
          />
        </div>
        <div class="flex items-center gap-2">
          <Switch v-model:checked="formulaStrict" size="small" />
          <span>{{ $t('pages.workflow.form.formula.strict') }}</span>
        </div>
        <Alert
          v-if="formulaError"
          type="error"
          show-icon
          :message="formulaError"
        />
        <div class="text-muted-foreground text-xs">
          {{ $t('pages.workflow.form.formula.hint') }}
        </div>
      </div>
    </Modal>

    <Modal
      v-model:open="controlOpen"
      :title="$t('pages.workflow.form.control.tab')"
      width="760px"
      :ok-text="$t('pages.workflow.form.control.apply')"
      @ok="applyControl"
    >
      <div class="flex flex-col gap-3">
        <div class="text-muted-foreground text-xs">
          {{ $t('pages.workflow.form.control.hint') }}
        </div>
        <div>
          <div class="mb-1 text-sm font-medium">
            {{ $t('pages.workflow.form.control.sourceField') }}
          </div>
          <Select
            v-model:value="controlSourceKey"
            class="w-full"
            show-search
            option-filter-prop="label"
            :options="controlSourceOptions"
            @change="resetControlEditor"
          />
        </div>
        <div>
          <div class="mb-1 flex items-center justify-between">
            <span class="text-sm font-medium">
              {{ $t('pages.workflow.form.control.existing') }}
            </span>
            <Button size="small" @click="resetControlEditor">
              {{ $t('pages.workflow.form.control.add') }}
            </Button>
          </div>
          <div
            v-if="controlEntries.length === 0"
            class="text-muted-foreground rounded border border-dashed p-3 text-sm"
          >
            {{ $t('pages.workflow.form.control.empty') }}
          </div>
          <div
            v-for="(entry, index) in controlEntries"
            :key="index"
            class="flex items-center justify-between gap-2 rounded border p-2"
          >
            <span class="min-w-0 flex-1 truncate text-sm">
              {{ controlEntryText(entry) }}
            </span>
            <Space>
              <Button size="small" @click="editControl(index)">
                {{ $t('pages.common.edit') }}
              </Button>
              <Button size="small" danger @click="removeControl(index)">
                {{ $t('pages.common.delete') }}
              </Button>
            </Space>
          </div>
        </div>
        <div class="grid grid-cols-2 gap-3">
          <div>
            <div class="mb-1 text-sm font-medium">
              {{ $t('pages.workflow.form.control.targetField') }}
            </div>
            <Select
              v-model:value="controlTarget"
              class="w-full"
              show-search
              option-filter-prop="label"
              :options="controlTargetOptions"
              :placeholder="$t('pages.workflow.form.control.targetPlaceholder')"
            />
          </div>
          <div>
            <div class="mb-1 text-sm font-medium">
              {{ $t('pages.workflow.form.control.method') }}
            </div>
            <Select
              v-model:value="controlMethod"
              class="w-full"
              :options="controlMethodOptions"
            />
          </div>
          <div>
            <div class="mb-1 text-sm font-medium">
              {{ $t('pages.workflow.form.control.condition') }}
            </div>
            <Select
              v-model:value="controlCondition"
              class="w-full"
              :options="controlConditionOptions"
              @change="onControlConditionChange"
            />
          </div>
          <div v-if="controlNeedsValue">
            <div class="mb-1 text-sm font-medium">
              {{ $t('pages.workflow.form.control.valueType') }}
            </div>
            <Select
              v-model:value="controlValueType"
              class="w-full"
              :disabled="['in', 'notIn'].includes(controlCondition)"
              :options="controlValueTypeOptions"
            />
          </div>
        </div>
        <div v-if="controlNeedsValue">
          <div class="mb-1 text-sm font-medium">
            {{ $t('pages.workflow.form.control.value') }}
          </div>
          <Input
            v-if="controlValueType !== 'json'"
            v-model:value="controlValue"
            :placeholder="
              controlValueType === 'boolean'
                ? $t('pages.workflow.form.control.booleanPlaceholder')
                : $t('pages.workflow.form.control.valuePlaceholder')
            "
          />
          <TextArea
            v-else
            v-model:value="controlValue"
            :rows="3"
            :placeholder="$t('pages.workflow.form.control.jsonPlaceholder')"
          />
        </div>
        <Alert
          v-if="controlError"
          type="error"
          show-icon
          :message="controlError"
        />
      </div>
    </Modal>

    <Modal
      v-model:open="aiOpen"
      :title="$t('pages.workflow.form.ai.modalTitle')"
      width="640px"
      :ok-text="$t('pages.common.generate')"
      :confirm-loading="aiLoading"
      @ok="generateByAi"
    >
      <div class="text-muted-foreground mb-2 text-xs">
        {{ $t('pages.workflow.form.ai.hint') }}
      </div>
      <TextArea
        v-model:value="aiPrompt"
        :rows="8"
        :maxlength="2000"
        show-count
        :placeholder="$t('pages.workflow.form.ai.promptPlaceholder')"
      />
    </Modal>
  </div>
</template>

<style scoped>
.workflow-form-designer {
  display: flex;
  flex-direction: column;
  height: 100%;
  min-height: 0;
}

.designer-toolbar {
  display: flex;
  justify-content: flex-end;
  padding-bottom: 12px;
}

.designer-body {
  flex: 1;
  min-height: 0;
  overflow: hidden;
  border: 1px solid var(--ant-color-border);
  border-radius: 8px;
}
</style>
