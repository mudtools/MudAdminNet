import {
  applyFormulaValues,
  evaluateFormula,
  extractFormulaReferences,
  validateFormulaExpression,
} from '@mud/workflow/core';
import { validateFormRule } from '@mud/workflow/views/start';
import { describe, expect, it } from 'vitest';

const schema = (rule: any[]) => ({
  engine: 'form-create',
  engineVersion: '3.3.6',
  option: {},
  rule,
  schemaVersion: 1,
});

describe('公式求值', () => {
  it('算术与白名单函数', () => {
    expect(
      evaluateFormula('round(price * quantity, 2)', { price: 2.5, quantity: 4 })
        .value,
    ).toBe(10);
    expect(evaluateFormula('round(123.456, 2)', {}).value).toBe(123.46);
    expect(evaluateFormula('abs(0 - 5)', {}).value).toBe(5);
    expect(evaluateFormula('min(3, 5, 2)', {}).value).toBe(2);
    expect(evaluateFormula('max(3, 5, 2)', {}).value).toBe(5);
    expect(evaluateFormula('sum(1, 2, 3)', {}).value).toBe(6);
    expect(
      evaluateFormula("concat(remark, '-x')", { remark: '事假' }).value,
    ).toBe('事假-x');
    expect(
      evaluateFormula("dateDiff('2026-01-01', '2026-01-11')", {}).value,
    ).toBe(10);
  });

  it('非法表达式返回原因', () => {
    expect(evaluateFormula('price / 0', { price: 1 }).reason).toContain(
      '除以零',
    );
    expect(evaluateFormula('round(1, 2, 3)', {}).reason).toContain('参数个数');
    expect(evaluateFormula('now()', {}).reason).toContain('不支持的函数');
    expect(evaluateFormula('abs(remark)', { remark: 'x' }).reason).toContain(
      '必须为数字',
    );
  });

  it('提取引用时排除函数名与 Bean 调用', () => {
    expect(
      extractFormulaReferences(
        'round(price * quantity, 2) + #discount + #{fee} + max(cap, 1)',
      ),
    ).toEqual(['price', 'quantity', 'discount', 'fee', 'cap']);
  });

  it('保存期语法校验', () => {
    expect(validateFormulaExpression('round(price * 2, 2)')).toBeNull();
    expect(validateFormulaExpression('')).toContain('不能为空');
    expect(validateFormulaExpression('price *')).toContain('无法解析');
    expect(validateFormulaExpression('@bean.eval()')).toContain('Bean');
    expect(validateFormulaExpression("concat(title, '@')")).toBeNull();
    expect(
      validateFormulaExpression('@accessPolicy.canAccess(#days)', {
        allowBeanCalls: true,
      }),
    ).toBeNull();
    expect(
      validateFormulaExpression('@accessPolicy(#days)', {
        allowBeanCalls: true,
      }),
    ).toContain('Bean 调用格式非法');
    expect(validateFormulaExpression('now()')).toContain('不支持的函数');
  });

  it('字符串按后端子集原样处理并拒绝未闭合字符串', () => {
    // 后端 ExpressionParser 不解析反斜杠转义；前端不提供更宽的伪转义语义。
    expect(evaluateFormula("'a\\nb'", {}).value).toBe('a\\nb');
    expect(evaluateFormula("'it\\'s'", {}).reason).toContain('缺少结束引号');
    expect(validateFormulaExpression("'unclosed")).toContain('结束引号');
    expect(validateFormulaExpression('#{price *}')).toContain('无法解析');
  });

  it('模板右括号定位忽略字符串中的花括号并识别嵌套表达式', () => {
    expect(evaluateFormula("concat('}', #{trim(' a ')})", {}).value).toBe('}a');
    expect(validateFormulaExpression("#{concat('}', price)}")).toBeNull();
    expect(validateFormulaExpression("#{concat('}', price}")).toContain(
      '括号不匹配',
    );
  });
});

describe('公式重算', () => {
  const rule = [
    { field: 'price', type: 'inputNumber' },
    { field: 'quantity', type: 'inputNumber' },
    {
      calculate: { expr: 'price * quantity' },
      field: 'subtotal',
      type: 'inputNumber',
    },
    {
      calculate: { expr: 'round(subtotal * 1.1, 2)' },
      field: 'total',
      type: 'inputNumber',
    },
  ];

  it('按依赖顺序计算并覆盖提交值', () => {
    const result = applyFormulaValues(rule, {
      price: 2.5,
      quantity: 4,
      subtotal: 999,
      total: 999,
    });
    expect(result.changed).toBe(true);
    expect(result.values).toEqual({ subtotal: 10, total: 11 });
  });

  it('引用缺失时清空目标值', () => {
    const result = applyFormulaValues(rule, {
      price: 2,
      subtotal: 10,
      total: 11,
    });
    expect(result.values).toEqual({ subtotal: null, total: null });
  });

  it('隐藏字段不参与重算', () => {
    const hiddenRule = [
      { field: 'price', type: 'inputNumber' },
      {
        calculate: { expr: 'price * 2' },
        display: false,
        field: 'total',
        type: 'inputNumber',
      },
    ];
    const result = applyFormulaValues(hiddenRule, { price: 3 });
    expect(result.changed).toBe(false);
  });
});

describe('公式保存校验', () => {
  it('合法公式通过', () => {
    expect(
      validateFormRule(
        schema([
          { field: 'price', type: 'inputNumber' },
          { field: 'quantity', type: 'inputNumber' },
          {
            calculate: { expr: 'round(price * quantity, 2)', strict: true },
            field: 'total',
            type: 'inputNumber',
          },
        ]),
      ),
    ).toEqual([]);
  });

  it('未知字段、自引用与循环引用被拒绝', () => {
    expect(
      validateFormRule(
        schema([
          { field: 'price', type: 'inputNumber' },
          {
            calculate: { expr: 'missing + 1' },
            field: 'total',
            type: 'inputNumber',
          },
        ]),
      ).join(),
    ).toContain('不存在的字段 missing');

    expect(
      validateFormRule(
        schema([
          {
            calculate: { expr: 'total + 1' },
            field: 'total',
            type: 'inputNumber',
          },
        ]),
      ).join(),
    ).toContain('不能引用自身');

    expect(
      validateFormRule(
        schema([
          { calculate: { expr: 'b + 1' }, field: 'a', type: 'inputNumber' },
          { calculate: { expr: 'a + 1' }, field: 'b', type: 'inputNumber' },
        ]),
      ).join(),
    ).toContain('循环引用');
  });

  it('非法形状与子表单公式被拒绝', () => {
    expect(
      validateFormRule(
        schema([
          {
            calculate: { expr: 'price', onChange: 'x' },
            field: 'total',
            type: 'inputNumber',
          },
        ]),
      ).join(),
    ).toContain('未允许的键 onChange');

    expect(
      validateFormRule(
        schema([
          {
            field: 'items',
            props: {
              rule: [
                {
                  calculate: { expr: '1 + 1' },
                  field: 'amount',
                  type: 'inputNumber',
                },
              ],
            },
            type: 'group',
          },
        ]),
      ).join(),
    ).toContain('子表单不支持公式计算');

    expect(
      validateFormRule(
        schema([
          { calculate: { expr: '1 + 1' }, field: 'files', type: 'upload' },
        ]),
      ).join(),
    ).toContain('不支持公式计算');
  });
});
