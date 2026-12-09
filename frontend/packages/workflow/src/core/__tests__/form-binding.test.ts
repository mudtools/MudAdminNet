import type {
  WorkflowBusinessFormDescriptor,
  WorkflowFormBinding,
} from '@mud/contracts/workflow';

import type { WorkflowFormBinding as CoreWorkflowFormBinding } from '../form-binding.js';

import { describe, expect, it } from 'vitest';

import {
  clearStaleBusinessDescriptor,
  formBindingSummary,
  normalizeFormBinding,
  parseStoredBusinessDescriptor,
  toBusinessFormDescriptorInput,
  validateBusinessFormDescriptor,
  validateBusinessFormDescriptorInput,
  validateFormBinding,
} from '../form-binding.js';

const storedDescriptor = {
  schemaVersion: 1,
  engine: 'business-descriptor',
  route: '/workflow/leave',
  fields: [
    {
      field: 'amount',
      path: 'amount',
      title: '金额',
      controlType: 'inputNumber',
      valueType: 'number',
      valueShape: 'scalar',
      allowedOperators: ['eq', 'ne'],
      conditionable: true,
      permissionable: true,
      serverOwned: false,
    },
  ],
};

describe('业务表单描述符输入态与存储态', () => {
  it('编辑态输入（无 route）合法通过', () => {
    const input = { ...storedDescriptor } as Record<string, unknown>;
    delete input.route;
    expect(validateBusinessFormDescriptorInput(input)).toBeNull();
  });

  it('编辑态输入拒绝携带 route（route 唯一真源是绑定）', () => {
    expect(validateBusinessFormDescriptorInput(storedDescriptor)).toContain(
      '不支持的属性',
    );
  });

  it('存储态缺 route 或与绑定不一致时拒绝', () => {
    const input = { ...storedDescriptor } as Record<string, unknown>;
    delete input.route;
    expect(validateBusinessFormDescriptor(input)).toContain('route');
    expect(
      validateBusinessFormDescriptor(storedDescriptor, '/other'),
    ).toContain('不一致');
    expect(
      validateBusinessFormDescriptor(storedDescriptor, '/workflow/leave'),
    ).toBeNull();
  });

  it('字段名或路径重复拒绝', () => {
    const duplicated = {
      ...storedDescriptor,
      fields: [...storedDescriptor.fields, { ...storedDescriptor.fields[0] }],
    };
    expect(validateBusinessFormDescriptor(duplicated)).toContain('重复');
  });

  it('parseStored 把 JSON 非法与校验失败收敛为 error', () => {
    expect(parseStoredBusinessDescriptor('{')).toEqual({
      descriptor: null,
      error: '业务表单描述符不是合法 JSON',
    });
    expect(parseStoredBusinessDescriptor(undefined).descriptor).toBeNull();
    const parsed = parseStoredBusinessDescriptor(
      JSON.stringify(storedDescriptor),
      '/workflow/leave',
    );
    expect(parsed.error).toBeNull();
    expect(parsed.descriptor?.route).toBe('/workflow/leave');
    expect(
      parseStoredBusinessDescriptor(storedDescriptor, '/other').error,
    ).toContain('不一致');
  });

  it('toInput 剥离 route 并深拷贝字段', () => {
    const input = toBusinessFormDescriptorInput(
      storedDescriptor as WorkflowBusinessFormDescriptor,
    );
    expect('route' in input).toBe(false);
    expect(input.fields[0]).not.toBe(storedDescriptor.fields[0]);
    expect(validateBusinessFormDescriptorInput(input)).toBeNull();
  });
});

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

describe('clearStaleBusinessDescriptor（I2 残留清理）', () => {
  const descriptor = { schemaVersion: 1, engine: 'business-descriptor' };

  it('非 BUSINESS 且存在描述符快照时移除并报告变更', () => {
    const host = {
      formBinding: {
        kind: 'ONLINE',
        formId: '7001',
        formVersionId: '7101',
      } as const,
      startExt: { BusinessFormDescriptor: descriptor, NodeExt: 'x' },
    };

    expect(clearStaleBusinessDescriptor(host)).toBe(true);
    expect(host.startExt).toEqual({
      BusinessFormDescriptor: undefined,
      NodeExt: 'x',
    });
  });

  it('BUSINESS 绑定下保留描述符', () => {
    const host = {
      formBinding: { kind: 'BUSINESS', route: '/workflow/leave' } as const,
      startExt: { BusinessFormDescriptor: descriptor },
    };

    expect(clearStaleBusinessDescriptor(host)).toBe(false);
    expect(host.startExt?.BusinessFormDescriptor).toBe(descriptor);
  });

  it('无表单绑定（null）同样清理；无描述符时幂等不变更', () => {
    const host = {
      formBinding: null,
      startExt: { BusinessFormDescriptor: descriptor },
    };
    expect(clearStaleBusinessDescriptor(host)).toBe(true);
    expect(clearStaleBusinessDescriptor(host)).toBe(false);

    expect(
      clearStaleBusinessDescriptor({ formBinding: null, startExt: {} }),
    ).toBe(false);
  });
});
