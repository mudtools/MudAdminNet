/**
 * 移动端「发起流程」在线表单纯逻辑层（`@/views/start/start-form-logic`）单测。
 *
 * 覆盖：在线/业务表单判定与中文提示、发起幂等键、提交载荷与修订号来源、
 * 提交前数据整备（隐藏字段剥离 + 公式重算）、不支持必填字段拦截、失败分类。
 */

import type { FlowFormVo } from '@mud/contracts/workflow';

import { $t } from '@/locales';
import { buildStartFormNodes, parseStartFormRule } from '@/services/start-form';
import {
  buildStartPayload,
  buildSubmitFormData,
  classifyStartFailure,
  collectUnsupportedRequiredFields,
  createStartAttemptId,
  createStartIdempotencyKey,
  describeBusinessForm,
  firstFormError,
  isBusinessFormRejection,
  isOnlineFormDefinition,
  resolveExpectedRevision,
  START_IDEMPOTENCY_PREFIX,
  startFailureMessage,
} from '@/views/start/start-form-logic';
import { BusinessException, UnauthorizedException } from '@mud/contracts/http';
import { describe, expect, it } from 'vitest';

function content(rule: unknown[]) {
  return JSON.stringify({
    schemaVersion: 1,
    engine: 'form-create',
    engineVersion: '1.0',
    rule,
    option: {},
  });
}

function build(rule: unknown[], permissions?: Record<string, string>) {
  return buildStartFormNodes(parseStartFormRule(content(rule)), permissions);
}

describe('parseStartFormRule 空内容策略', () => {
  it('空内容与空白内容抛中文提示，不回退空表单', () => {
    expect(() => parseStartFormRule(undefined)).toThrow(
      '该流程尚未配置可填写的表单内容。',
    );
    expect(() => parseStartFormRule('   ')).toThrow(
      '该流程尚未配置可填写的表单内容。',
    );
  });
});

describe('在线表单 / 业务表单判定', () => {
  it('formType=0 才是端内可填写的在线表单', () => {
    expect(isOnlineFormDefinition({ formType: 0 })).toBe(true);
    expect(isOnlineFormDefinition({ formType: 1 })).toBe(false);
    expect(isOnlineFormDefinition({ formType: '0' as never })).toBe(true);
    expect(isOnlineFormDefinition({ formType: undefined as never })).toBe(
      false,
    );
  });

  it('业务表单提示带上流程名，缺名时用通用文案', () => {
    expect(describeBusinessForm({ flowName: '采购申请' })).toBe(
      '「采购申请」使用业务表单，请在电脑端发起。',
    );
    expect(describeBusinessForm({ flowName: '  ' })).toBe(
      $t('pages.app.start.businessHint'),
    );
    expect(describeBusinessForm({})).toBe($t('pages.app.start.businessHint'));
  });

  it('后端多种业务表单拒绝文案都能被识别', () => {
    for (const message of [
      '该流程绑定业务表单',
      '流程绑定的是业务表单',
      '该流程绑定的是业务表单，请使用业务页面发起',
      '该流程未绑定在线表单，请使用业务页面发起',
      '业务表单不支持在线发起',
    ]) {
      expect(isBusinessFormRejection(new BusinessException(500, message))).toBe(
        true,
      );
    }
    expect(isBusinessFormRejection(new Error('网络异常'))).toBe(false);
    expect(isBusinessFormRejection(undefined)).toBe(false);
  });
});

describe('发起幂等键', () => {
  it('同一 definitionId + attemptId 产出稳定且带统一前缀的键', () => {
    const key = createStartIdempotencyKey('9007199254740993', 'attempt-1');
    expect(key).toBe(`${START_IDEMPOTENCY_PREFIX}:9007199254740993:attempt-1`);
    expect(createStartIdempotencyKey('9007199254740993', 'attempt-1')).toBe(
      key,
    );
    expect(createStartIdempotencyKey('9007199254740993', 'attempt-2')).not.toBe(
      key,
    );
  });

  it('definitionId 或 attemptId 为空时拒绝生成', () => {
    expect(() => createStartIdempotencyKey('', 'a')).toThrow(
      '流程定义与发起尝试标识均不能为空',
    );
    expect(() => createStartIdempotencyKey('1', '  ')).toThrow(
      '流程定义与发起尝试标识均不能为空',
    );
  });

  it('超过服务端 128 字符上限时拒绝生成', () => {
    expect(() => createStartIdempotencyKey('1', 'x'.repeat(200))).toThrow(
      '发起幂等键不能超过 128 个字符',
    );
  });

  it('attemptId 可注入确定性实现，便于断言重试复用同一键', () => {
    expect(createStartAttemptId(() => 'fixed')).toBe('fixed');
    expect(createStartAttemptId()).toBeTruthy();
  });
});

describe('修订号来源', () => {
  it('只认详情返回的 startContext.designRevision', () => {
    const form = {
      formType: 0,
      startContext: { designRevision: ' 12 ', formVersionId: '7' },
    } as unknown as FlowFormVo;
    expect(resolveExpectedRevision(form)).toBe('12');
  });

  it('缺失 startContext 或修订号时返回空串，由调用方拒绝提交', () => {
    expect(resolveExpectedRevision(undefined)).toBe('');
    expect(resolveExpectedRevision(null)).toBe('');
    expect(resolveExpectedRevision({} as FlowFormVo)).toBe('');
    expect(
      resolveExpectedRevision({
        startContext: { designRevision: '  ', formVersionId: '7' },
      } as unknown as FlowFormVo),
    ).toBe('');
  });
});

describe('提交载荷', () => {
  it('字段名与后端 OnlineFormStartBo 对齐，标题为空时不带该键', () => {
    expect(
      buildStartPayload({
        definitionId: '9007199254740993',
        expectedRevision: '12',
        formData: { a: 1 },
      }),
    ).toEqual({
      definitionId: '9007199254740993',
      expectedRevision: '12',
      formData: { a: 1 },
    });
  });

  it('标题去除首尾空格后保留', () => {
    expect(
      buildStartPayload({
        businessTitle: '  请假申请  ',
        definitionId: '1',
        expectedRevision: '2',
        formData: {},
      }).businessTitle,
    ).toBe('请假申请');
  });
});

describe('提交前数据整备', () => {
  it('剥离字段权限为 hidden 的字段，且不改动入参', () => {
    const data = { a: 1, secret: 'x' };
    const result = buildSubmitFormData({
      data,
      permissions: { secret: 'hidden' },
      rule: [],
    });
    expect(result).toEqual({ a: 1 });
    expect(data).toEqual({ a: 1, secret: 'x' });
    expect(result).not.toBe(data);
  });

  it('公式重算结果合并进提交数据', () => {
    const rule = [
      { type: 'inputNumber', field: 'price', title: '单价' },
      { type: 'inputNumber', field: 'qty', title: '数量' },
      {
        type: 'inputNumber',
        field: 'total',
        title: '合计',
        calculate: { expr: '#{price * qty}' },
      },
    ];
    const result = buildSubmitFormData({
      data: { price: 10, qty: 4, total: null },
      rule,
    });
    expect(result).toEqual({ price: 10, qty: 4, total: 40 });
  });

  it('先剥离隐藏字段再算公式：被隐藏的引用不参与提交', () => {
    const rule = [
      { type: 'inputNumber', field: 'price', title: '单价' },
      { type: 'inputNumber', field: 'qty', title: '数量' },
      {
        type: 'inputNumber',
        field: 'total',
        title: '合计',
        calculate: { expr: '#{price * qty}' },
      },
    ];
    const result = buildSubmitFormData({
      data: { price: 10, qty: 4, total: null },
      permissions: { qty: 'hidden' },
      rule,
    });
    expect(result).toEqual({ price: 10, total: null });
  });

  it('联动隐藏的根层字段与子表/明细行内字段不参与提交', () => {
    const rule = [
      {
        type: 'select',
        field: 'type',
        title: '类型',
        control: [
          {
            condition: '==',
            method: 'display',
            rule: ['detail'],
            value: 'a',
          },
        ],
      },
      { type: 'input', field: 'detail', title: '明细' },
      {
        type: 'subForm',
        field: 'sub',
        title: '子表',
        props: {
          rule: [
            {
              type: 'select',
              field: 'kind',
              title: '类别',
              control: [
                {
                  condition: '==',
                  method: 'display',
                  rule: ['extra'],
                  value: 'show',
                },
              ],
            },
            { type: 'input', field: 'extra', title: '补充' },
          ],
        },
      },
      {
        type: 'group',
        field: 'rows',
        title: '明细',
        props: {
          rule: [
            {
              type: 'select',
              field: 'kind',
              title: '类别',
              control: [
                {
                  condition: '==',
                  method: 'display',
                  rule: ['extra'],
                  value: 'show',
                },
              ],
            },
            { type: 'input', field: 'extra', title: '补充' },
          ],
        },
      },
    ];
    const result = buildSubmitFormData({
      data: {
        detail: '联动隐藏',
        rows: [
          { extra: '行一可见', kind: 'show' },
          { extra: '行二隐藏', kind: 'hide' },
        ],
        sub: { extra: '子表隐藏', kind: 'hide' },
        type: 'b',
      },
      rule,
    });
    expect(result).toEqual({
      rows: [{ extra: '行一可见', kind: 'show' }, { kind: 'hide' }],
      sub: { kind: 'hide' },
      type: 'b',
    });
  });
});

describe('不支持的必填字段拦截', () => {
  it('可见且必填的不支持字段被拦下，非必填不拦', () => {
    const nodes = build([
      {
        type: 'tree',
        field: 'tree',
        title: '分类树',
        validate: [{ required: true }],
      },
      { type: 'signaturePad', field: 'sign', title: '签名' },
      { type: 'input', field: 'name', title: '姓名' },
    ]);
    expect(collectUnsupportedRequiredFields(nodes, {})).toEqual([
      '分类树（树形控件）',
    ]);
  });

  it('字段权限隐藏或联动隐藏的不支持必填字段不拦', () => {
    const hiddenByPermission = build(
      [
        {
          type: 'tree',
          field: 'tree',
          title: '分类树',
          validate: [{ required: true }],
        },
      ],
      { tree: 'hidden' },
    );
    expect(collectUnsupportedRequiredFields(hiddenByPermission, {})).toEqual(
      [],
    );

    const hiddenByLinkage = build([
      {
        type: 'select',
        field: 'type',
        title: '类型',
        control: [
          { condition: '==', method: 'display', rule: ['tree'], value: 'a' },
        ],
      },
      {
        type: 'tree',
        field: 'tree',
        title: '分类树',
        validate: [{ required: true }],
      },
    ]);
    expect(
      collectUnsupportedRequiredFields(hiddenByLinkage, { type: 'b' }),
    ).toEqual([]);
    expect(
      collectUnsupportedRequiredFields(hiddenByLinkage, { type: 'a' }),
    ).toEqual(['分类树（树形控件）']);
  });

  it('联动 required 也能把不支持字段变成必填', () => {
    const nodes = build([
      {
        type: 'select',
        field: 'type',
        title: '类型',
        control: [
          { condition: 'notEmpty', method: 'required', rule: ['tree'] },
        ],
      },
      { type: 'tree', field: 'tree', title: '分类树' },
    ]);
    expect(collectUnsupportedRequiredFields(nodes, { type: 'a' })).toEqual([
      '分类树（树形控件）',
    ]);
    expect(collectUnsupportedRequiredFields(nodes, { type: '' })).toEqual([]);
  });

  it('子表单与明细行内的不支持必填字段同样被收集', () => {
    const nodes = build([
      {
        type: 'subForm',
        field: 'sub',
        title: '子表',
        props: {
          rule: [
            {
              type: 'tree',
              field: 'tree',
              title: '分类树',
              validate: [{ required: true }],
            },
          ],
        },
      },
      {
        type: 'group',
        field: 'rows',
        title: '明细',
        props: {
          rule: [
            {
              type: 'signaturePad',
              field: 'sign',
              title: '签名',
              validate: [{ required: true }],
            },
          ],
        },
      },
    ]);
    expect(
      collectUnsupportedRequiredFields(nodes, {
        sub: {},
        rows: [{}, {}],
      }),
    ).toEqual(['分类树（树形控件）', '签名（手写签名）', '签名（手写签名）']);
  });

  it('联动隐藏的容器内不支持必填字段不拦', () => {
    const nodes = build([
      {
        type: 'select',
        field: 'type',
        title: '类型',
        control: [
          {
            condition: '==',
            method: 'display',
            rule: ['sub'],
            value: 'a',
          },
        ],
      },
      {
        type: 'subForm',
        field: 'sub',
        title: '子表',
        props: {
          rule: [
            {
              type: 'tree',
              field: 'tree',
              title: '分类树',
              validate: [{ required: true }],
            },
          ],
        },
      },
    ]);
    expect(
      collectUnsupportedRequiredFields(nodes, {
        sub: {},
        type: 'b',
      }),
    ).toEqual([]);
    expect(
      collectUnsupportedRequiredFields(nodes, {
        sub: {},
        type: 'a',
      }),
    ).toEqual(['分类树（树形控件）']);
  });
});

describe('校验错误与失败分类', () => {
  it('firstFormError 取第一条错误文案', () => {
    expect(firstFormError({})).toBe('');
    expect(firstFormError({ a: '请填写甲', b: '请填写乙' })).toBe('请填写甲');
  });

  it('修订冲突 / 权限收回 / 其他 三类分开', () => {
    expect(
      classifyStartFailure(
        new BusinessException(500, '表单已变更', 'WORKFLOW_REVISION_CONFLICT'),
      ),
    ).toBe('revision');
    expect(classifyStartFailure(new UnauthorizedException('登录已失效'))).toBe(
      'access',
    );
    expect(classifyStartFailure(new BusinessException(403, '无权限'))).toBe(
      'access',
    );
    expect(
      classifyStartFailure(
        new BusinessException(500, '业务表单不支持在线发起'),
      ),
    ).toBe('other');
    expect(classifyStartFailure(new Error('boom'))).toBe('other');
  });

  it('失败文案：分类优先，业务异常透出服务端中文，其余不暴露英文异常', () => {
    expect(
      startFailureMessage(
        new BusinessException(500, '表单已变更', 'WORKFLOW_REVISION_CONFLICT'),
      ),
    ).toBe('流程已更新，请返回发起列表重新打开后再提交。');
    expect(startFailureMessage(new UnauthorizedException('登录已失效'))).toBe(
      '该流程的发起权限已变更，请刷新后重试。',
    );
    expect(
      startFailureMessage(new BusinessException(500, '业务表单不支持在线发起')),
    ).toBe('业务表单不支持在线发起');
    expect(
      startFailureMessage(new Error('Cannot read properties of undefined')),
    ).toBe('操作失败，请稍后重试。');
  });
});
