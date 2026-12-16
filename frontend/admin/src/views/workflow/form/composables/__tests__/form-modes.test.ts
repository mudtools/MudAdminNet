import type { FormRuleSchema } from '@mud/workflow/views/start';

import { mount } from '@vue/test-utils';
import { defineComponent, h, ref } from 'vue';

import { normalizeFormRule, validateFormRule } from '@mud/workflow/views/start';
import { message } from 'antdv-next';
import { describe, expect, it, vi } from 'vitest';

import { useFormAiMode } from '../use-form-ai-mode';
import { useFormControlMode } from '../use-form-control-mode';
import { useFormFormulaMode } from '../use-form-formula-mode';
import { useFormJsonMode } from '../use-form-json-mode';

const mocks = vi.hoisted(() => ({
  flowFormAiSchema: vi.fn(),
}));

vi.mock('@/api/workflow/form', () => ({
  flowFormAiSchema: mocks.flowFormAiSchema,
}));

vi.mock('@mud/ui/locales', () => ({
  useI18n: () => ({
    t: (key: string, args?: Record<string, unknown>) =>
      args ? `${key}:${JSON.stringify(args)}` : key,
  }),
}));

vi.mock('antdv-next', () => ({
  message: { error: vi.fn(), success: vi.fn(), warning: vi.fn() },
}));

function schema(rule: any[], option: Record<string, any> = {}): FormRuleSchema {
  return {
    engine: 'form-create',
    engineVersion: '3.3.6',
    option,
    rule,
    schemaVersion: 1,
  };
}

function appliedAt(harness: Harness, index: number): FormRuleSchema {
  const value = harness.applied[index];
  if (!value) throw new Error(`缺少应用记录 ${index}`);
  return value;
}

function lastApplied(harness: Harness): FormRuleSchema {
  const value = harness.applied.at(-1);
  if (!value) throw new Error('缺少应用记录');
  return value;
}

interface Harness {
  ai: ReturnType<typeof useFormAiMode>;
  applied: FormRuleSchema[];
  control: ReturnType<typeof useFormControlMode>;
  disabled: { value: boolean };
  formula: ReturnType<typeof useFormFormulaMode>;
  generated: FormRuleSchema[];
  json: ReturnType<typeof useFormJsonMode>;
  unmount: () => void;
}

function mountModes(options?: {
  disabled?: boolean;
  formId?: string | undefined;
  initial?: FormRuleSchema;
}): Harness {
  const applied: FormRuleSchema[] = [];
  const generated: FormRuleSchema[] = [];
  const disabled = ref(options?.disabled ?? false);
  const state: { schema: FormRuleSchema } = {
    schema: options?.initial ?? schema([]),
  };
  const applySchema = (value: FormRuleSchema) => {
    applied.push(value);
    state.schema = value;
  };
  const getSchema = () => state.schema;

  let harness!: Omit<Harness, 'unmount'>;
  const Host = defineComponent({
    setup() {
      const json = useFormJsonMode({
        applySchema,
        disabled: () => disabled.value,
        getSchema,
      });
      const formula = useFormFormulaMode({
        applySchema,
        disabled: () => disabled.value,
        getSchema,
      });
      const control = useFormControlMode({
        applySchema,
        disabled: () => disabled.value,
        getSchema,
      });
      const ai = useFormAiMode({
        disabled: () => disabled.value,
        formId: options?.formId,
        getSchema,
        onGenerated: (value) => generated.push(value),
      });
      harness = {
        ai,
        applied,
        control,
        disabled,
        formula,
        generated,
        json,
      };
      return () => h('div');
    },
  });
  const wrapper = mount(Host);

  return {
    ...(harness as Omit<Harness, 'unmount'>),
    unmount: () => wrapper.unmount(),
  };
}

describe('表单设计器高级模式', () => {
  it('JSON 模式：回填当前画布、非法与校验失败不落库、归一化后应用', () => {
    const current = schema([{ field: 'name', title: '姓名', type: 'input' }]);
    const harness = mountModes({ initial: current });

    harness.json.openJson();
    expect(harness.json.jsonOpen.value).toBe(true);
    expect(JSON.parse(harness.json.jsonText.value)).toEqual(current);

    harness.json.jsonText.value = '{';
    harness.json.applyJson();
    expect(vi.mocked(message.error)).toHaveBeenCalled();
    expect(harness.applied).toHaveLength(0);
    expect(harness.json.jsonOpen.value).toBe(true);

    const raw = schema(
      [{ field: 'name', title: '姓名', type: 'input', $required: true }],
      { labelCol: { span: 4 } },
    );
    harness.json.jsonText.value = JSON.stringify(raw);
    harness.json.applyJson();
    expect(harness.applied).toHaveLength(1);
    expect(harness.applied[0]).toEqual(normalizeFormRule(raw));
    expect(harness.json.jsonOpen.value).toBe(false);

    harness.unmount();
  });

  it('JSON 模式：禁用态打开被拦截', () => {
    const harness = mountModes({ disabled: true });
    harness.json.openJson();
    harness.json.applyJson();
    expect(harness.json.jsonOpen.value).toBe(false);
    expect(harness.applied).toHaveLength(0);
    harness.unmount();
  });

  it('公式模式：无字段告警、自引用与未知引用报错、合法表达式写入 calculate', () => {
    const current = schema([
      { field: 'amount', title: '金额', type: 'inputNumber' },
      { field: 'price', title: '单价', type: 'inputNumber' },
    ]);
    const harness = mountModes({ initial: current });

    harness.formula.openFormula();
    expect(harness.formula.formulaOpen.value).toBe(true);
    expect(harness.formula.formulaTarget.value).toBe('amount');

    harness.formula.formulaExpr.value = 'amount * 2';
    harness.formula.applyFormula();
    expect(harness.formula.formulaError.value).toContain('selfReference');
    expect(harness.applied).toHaveLength(0);

    harness.formula.formulaExpr.value = 'price * ghost';
    harness.formula.applyFormula();
    expect(harness.formula.formulaError.value).toContain('unknownReference');

    harness.formula.formulaExpr.value = 'price * 2';
    harness.formula.formulaStrict.value = true;
    harness.formula.applyFormula();
    expect(harness.applied).toHaveLength(1);
    const node = appliedAt(harness, 0).rule.find(
      (item: any) => item.field === 'amount',
    ) as any;
    expect(node.calculate).toEqual({ expr: 'price * 2', strict: true });
    expect(harness.formula.formulaOpen.value).toBe(false);

    harness.unmount();
  });

  it('公式模式：无可配置字段时不打开并告警', () => {
    const harness = mountModes({
      initial: schema([{ field: 'group', type: 'group' }]),
    });
    harness.formula.openFormula();
    expect(harness.formula.formulaOpen.value).toBe(false);
    expect(vi.mocked(message.warning)).toHaveBeenCalled();
    harness.unmount();
  });

  it('联动模式：收集子表作用域，添加条件写入源节点 control', () => {
    const current = schema([
      { field: 'source', title: '来源', type: 'input' },
      { field: 'target', title: '目标', type: 'input' },
      {
        field: 'items',
        props: {
          rule: [{ field: 'amount', title: '金额', type: 'inputNumber' }],
        },
        title: '明细',
        type: 'subForm',
      },
    ]);
    const harness = mountModes({ initial: current });

    harness.control.openControl();
    expect(harness.control.controlFields.value.map((item) => item.key)).toEqual(
      ['source', 'target', 'items.amount'],
    );

    harness.control.applyControl();
    expect(harness.control.controlError.value).toContain('targetRequired');

    harness.control.controlTarget.value = 'source';
    harness.control.applyControl();
    expect(harness.control.controlError.value).toContain('selfTarget');

    harness.control.controlTarget.value = 'target';
    harness.control.controlValueType.value = 'number';
    harness.control.controlValue.value = 'abc';
    harness.control.applyControl();
    expect(harness.control.controlError.value).toContain('numberInvalid');

    harness.control.controlValue.value = '5';
    harness.control.applyControl();
    expect(harness.control.controlOpen.value).toBe(false);
    const sourceNode = appliedAt(harness, 0).rule.find(
      (item: any) => item.field === 'source',
    ) as any;
    expect(sourceNode.control).toEqual([
      { condition: '==', method: 'disabled', rule: ['target'], value: 5 },
    ]);

    harness.unmount();
  });

  it('联动模式：条件切换强制 JSON、编辑与删除回写同一 control 数组', () => {
    const current = schema([
      { field: 'source', title: '来源', type: 'input' },
      { field: 'target', title: '目标', type: 'input' },
    ]);
    const harness = mountModes({ initial: current });
    harness.control.openControl();
    harness.control.controlSourceKey.value = 'source';
    harness.control.controlTarget.value = 'target';
    harness.control.controlMethod.value = 'required';
    harness.control.applyControl();

    harness.control.controlCondition.value = 'in';
    harness.control.onControlConditionChange();
    expect(harness.control.controlValueType.value).toBe('json');

    harness.control.editControl(0);
    harness.control.controlMethod.value = 'display';
    harness.control.applyControl();
    const editedNode = lastApplied(harness).rule.find(
      (item: any) => item.field === 'source',
    ) as any;
    expect(editedNode.control).toHaveLength(1);
    expect(editedNode.control[0].method).toBe('display');

    harness.control.removeControl(0);
    const removedNode = lastApplied(harness).rule.find(
      (item: any) => item.field === 'source',
    ) as any;
    expect(removedNode.control).toBeUndefined();

    harness.unmount();
  });

  it('联动模式：禁用态不打开', () => {
    const harness = mountModes({
      disabled: true,
      initial: schema([{ field: 'source', type: 'input' }]),
    });
    harness.control.openControl();
    expect(harness.control.controlOpen.value).toBe(false);
    harness.unmount();
  });

  it('AI 模式：提示词长度校验、成功产物交给回调复核、失败与非法 JSON 提示', async () => {
    const harness = mountModes({ formId: 'form-1' });

    harness.ai.openAi();
    expect(harness.ai.aiOpen.value).toBe(true);

    harness.ai.aiPrompt.value = '短';
    await harness.ai.generateByAi();
    expect(vi.mocked(message.warning)).toHaveBeenCalledWith(
      'pages.workflow.form.ai.promptMin',
    );

    harness.ai.aiPrompt.value = 'a'.repeat(2001);
    await harness.ai.generateByAi();
    expect(vi.mocked(message.warning)).toHaveBeenCalledWith(
      'pages.workflow.form.ai.promptMax',
    );

    const generated = schema([
      { field: 'aiField', title: '智能字段', type: 'input' },
    ]);
    mocks.flowFormAiSchema.mockResolvedValue({
      message: 'ok',
      modelKey: 'gpt-test',
      schema: JSON.stringify(generated),
      success: true,
    });
    harness.ai.aiPrompt.value = '生成一个姓名输入框';
    await harness.ai.generateByAi();

    expect(mocks.flowFormAiSchema).toHaveBeenCalledWith('form-1', {
      existingSchema: undefined,
      prompt: '生成一个姓名输入框',
    });
    expect(harness.generated).toEqual([generated]);
    expect(harness.ai.aiOpen.value).toBe(false);
    expect(vi.mocked(message.success)).toHaveBeenCalled();

    mocks.flowFormAiSchema.mockResolvedValue({
      message: '模型不可用',
      schema: undefined,
      success: false,
    });
    harness.ai.openAi();
    harness.ai.aiPrompt.value = '再生成一个表单';
    await harness.ai.generateByAi();
    expect(vi.mocked(message.error)).toHaveBeenCalledWith('模型不可用');

    mocks.flowFormAiSchema.mockResolvedValue({
      message: '',
      schema: '{bad',
      success: true,
    });
    harness.ai.openAi();
    harness.ai.aiPrompt.value = '继续生成新表单';
    await harness.ai.generateByAi();
    expect(vi.mocked(message.error)).toHaveBeenCalledWith(
      'pages.workflow.form.ai.invalidJson',
    );

    harness.unmount();
  });

  it('AI 模式：异常抛出时按错误消息提示且恢复可重试', async () => {
    const harness = mountModes();
    harness.ai.openAi();
    harness.ai.aiPrompt.value = '生成一个表单';
    mocks.flowFormAiSchema.mockRejectedValue(new Error('网络异常'));
    await harness.ai.generateByAi();
    expect(vi.mocked(message.error)).toHaveBeenCalledWith('网络异常');
    expect(harness.ai.aiLoading.value).toBe(false);
    harness.unmount();
  });

  it('存储契约校验：非法规则不会被公式模式落库', () => {
    const current = schema([
      { field: 'amount', title: '金额', type: 'inputNumber' },
      { field: 'hook', hook: 'alert(1)', type: 'input' },
    ]);
    const harness = mountModes({ initial: current });
    expect(validateFormRule(current).length).toBeGreaterThan(0);

    harness.formula.openFormula();
    harness.formula.formulaTarget.value = 'amount';
    harness.formula.formulaExpr.value = 'hook';
    harness.formula.applyFormula();
    expect(harness.formula.formulaError.value).toBeTruthy();
    expect(harness.applied).toHaveLength(0);
    harness.unmount();
  });
});
