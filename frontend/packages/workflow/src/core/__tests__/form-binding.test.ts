import type { WorkflowFormBinding } from '@mud/contracts/workflow';

import type { WorkflowFormBinding as CoreWorkflowFormBinding } from '../form-binding.js';

import { describe, expect, it } from 'vitest';

import {
  formBindingSummary,
  normalizeFormBinding,
  validateFormBinding,
} from '../form-binding.js';

describe('结构化表单绑定', () => {
  it('核心层复用契约中的唯一绑定类型', () => {
    const binding: CoreWorkflowFormBinding = {
      formId: '88',
      formVersionId: 'v1',
      kind: 'ONLINE',
    };
    const contractBinding: WorkflowFormBinding = binding;
    expect(contractBinding).toBe(binding);
  });

  it('NONE、null 与缺失属性都归一为无表单', () => {
    expect(normalizeFormBinding({ kind: 'NONE' })).toEqual({
      binding: null,
      error: null,
    });
    expect(normalizeFormBinding(null)).toEqual({ binding: null, error: null });
    expect(normalizeFormBinding(undefined)).toEqual({
      binding: null,
      error: null,
    });
    expect(
      normalizeFormBinding({
        formId: ' 88 ',
        formVersionId: ' v1 ',
        kind: 'ONLINE',
      }).binding,
    ).toEqual({ formId: '88', formVersionId: 'v1', kind: 'ONLINE' });
    expect(
      normalizeFormBinding({ kind: 'BUSINESS', route: ' /leave ' }).binding,
    ).toEqual({ kind: 'BUSINESS', route: '/leave' });
  });

  it('拒绝混用、缺失字段、非字符串与未知属性', () => {
    expect(validateFormBinding({ formId: '88', kind: 'ONLINE' })).toContain(
      'formVersionId',
    );
    expect(
      validateFormBinding({ kind: 'BUSINESS', formId: '88', route: '/leave' }),
    ).toContain('不能包含');
    expect(
      validateFormBinding({ kind: 'ONLINE', formId: 88, formVersionId: 'v1' }),
    ).toContain('字符串');
    expect(validateFormBinding({ kind: 'NONE', extra: true })).toContain(
      '属性',
    );
    expect(validateFormBinding({ kind: 'OTHER' })).toContain('kind');
  });

  it('摘要覆盖三种绑定', () => {
    expect(formBindingSummary(null)).toBe('无表单');
    expect(formBindingSummary({ kind: 'BUSINESS', route: '/leave' })).toBe(
      '业务表单：/leave',
    );
    expect(
      formBindingSummary({ formId: '88', formVersionId: 'v1', kind: 'ONLINE' }),
    ).toBe('在线表单：88 / v1');
  });
});
