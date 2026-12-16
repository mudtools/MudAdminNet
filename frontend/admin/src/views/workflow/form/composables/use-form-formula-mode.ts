import type { FormRuleSchema } from '@mud/workflow/views/start';

import { computed, ref } from 'vue';

import { useI18n } from '@mud/ui/locales';
import {
  extractFormulaReferences,
  validateFormulaExpression,
} from '@mud/workflow/core';
import { validateFormRule } from '@mud/workflow/views/start';
import { message } from 'antdv-next';

export interface FormFormulaModeDeps {
  applySchema: (value: FormRuleSchema) => void;
  disabled: () => boolean;
  getSchema: () => FormRuleSchema;
}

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
    if (!node || typeof node !== 'object') continue;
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
    if (!node || typeof node !== 'object') continue;
    if (Array.isArray(node.children)) {
      collectRootFieldNames(node.children, target);
    }
    if (typeof node.field === 'string') target.add(node.field);
  }
  return target;
}

function findFormulaNode(nodes: any[], field: string): any | undefined {
  for (const node of Array.isArray(nodes) ? nodes : []) {
    if (!node || typeof node !== 'object') continue;
    if (node.field === field) return node;
    const child = Array.isArray(node.children)
      ? findFormulaNode(node.children, field)
      : undefined;
    if (child) return child;
  }
  return undefined;
}

/** 字段公式：为根层字段配置 calculate.expr 表达式并校验引用 */
export function useFormFormulaMode(deps: FormFormulaModeDeps) {
  const { t } = useI18n() as unknown as {
    t: (key: string, args?: Record<string, unknown>) => string;
  };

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

  function loadFormula(
    current = deps.getSchema(),
    field = formulaTarget.value,
  ) {
    const node = findFormulaNode(current.rule ?? [], field);
    formulaExpr.value =
      typeof node?.calculate?.expr === 'string' ? node.calculate.expr : '';
    formulaStrict.value = node?.calculate?.strict === true;
  }

  function openFormula() {
    if (deps.disabled()) return;
    const current = deps.getSchema();
    formulaFields.value = collectFormulaFields(current.rule ?? []);
    if (formulaFields.value.length === 0) {
      message.warning(t('pages.workflow.form.formula.noFields'));
      return;
    }
    formulaTarget.value =
      formulaFields.value.find((item) => item.field === formulaTarget.value)
        ?.field ??
      formulaFields.value[0]?.field ??
      '';
    formulaError.value = '';
    loadFormula(current);
    formulaOpen.value = true;
  }

  function onFormulaTargetChange() {
    formulaError.value = '';
    loadFormula();
  }

  function applyFormula() {
    if (deps.disabled()) return;
    const field = formulaTarget.value;
    const expression = formulaExpr.value.trim();
    const next = deps.getSchema();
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
          formulaError.value = t(
            'pages.workflow.form.formula.unknownReference',
            {
              field: reference,
            },
          );
          return;
        }
      }
      node.calculate = formulaStrict.value
        ? { expr: expression, strict: true }
        : { expr: expression };
    }

    const errors = validateFormRule(next);
    if (errors.length > 0) {
      formulaError.value = errors[0] ?? '';
      return;
    }
    deps.applySchema(next);
    formulaOpen.value = false;
    message.success(t('pages.workflow.form.formula.applied'));
  }

  return {
    applyFormula,
    formulaError,
    formulaExpr,
    formulaFields,
    formulaOpen,
    formulaOptions,
    formulaStrict,
    formulaTarget,
    onFormulaTargetChange,
    openFormula,
  };
}
