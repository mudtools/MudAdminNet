import type { WorkflowBusinessFormDescriptor } from '@mud/contracts/workflow';

import { describe, expect, it } from 'vitest';

import { createBusinessFormDescriptorExample } from '../business-descriptor-examples.js';
import {
  BUSINESS_FORM_MANIFEST,
  diffBusinessDescriptor,
  findBusinessFormManifest,
} from '../business-form-manifest.js';

type FieldInput = {
  controlType: string;
  field: string;
  valueType?: 'date' | 'number' | 'string';
};

function descriptor(fields: FieldInput[]): WorkflowBusinessFormDescriptor {
  return {
    engine: 'business-descriptor',
    fields: fields.map((item) => ({
      allowedOperators: [],
      conditionable: true,
      path: item.field,
      permissionable: true,
      serverOwned: false,
      title: item.field,
      valueShape: 'scalar',
      valueType: item.valueType ?? 'string',
      ...item,
    })) as WorkflowBusinessFormDescriptor['fields'],
    route: '/workflow/leave',
    schemaVersion: 1,
  };
}

describe('业务表单路由共享清单', () => {
  it('规范化路由可命中清单条目', () => {
    const entry = findBusinessFormManifest('/workflow/leave');
    expect(entry?.route).toBe('/workflow/leave');
    expect(entry?.titleKey).toContain('leave');
  });

  it('裸相对路径归一后同样命中', () => {
    expect(findBusinessFormManifest('workflow/leave')?.route).toBe(
      '/workflow/leave',
    );
  });

  it('发起页路由是独立登记键', () => {
    expect(findBusinessFormManifest('/workflow/leave/start')?.route).toBe(
      '/workflow/leave/start',
    );
  });

  it('未登记与非法路径返回 undefined', () => {
    expect(findBusinessFormManifest('/workflow/unknown')).toBeUndefined();
    expect(
      findBusinessFormManifest('https://evil.example/leave'),
    ).toBeUndefined();
    expect(findBusinessFormManifest(undefined)).toBeUndefined();
  });

  it('清单内路由均已归一为绝对路径', () => {
    for (const entry of BUSINESS_FORM_MANIFEST) {
      expect(entry.route.startsWith('/')).toBe(true);
    }
  });
});

describe('diffBusinessDescriptor', () => {
  it('零漂移时返回空报告', () => {
    const result = diffBusinessDescriptor(
      '/workflow/leave',
      descriptor([
        { controlType: 'select', field: 'leaveType' },
        { controlType: 'datePicker', field: 'startDate', valueType: 'date' },
        { controlType: 'datePicker', field: 'endDate', valueType: 'date' },
        { controlType: 'inputNumber', field: 'leaveDays', valueType: 'number' },
        { controlType: 'textarea', field: 'remark' },
      ]),
    );
    expect(result).toEqual({
      comparable: true,
      drifts: [],
      routeFound: true,
    });
  });

  it('描述符多出字段与缺失页面字段分别报告', () => {
    const result = diffBusinessDescriptor(
      '/workflow/leave',
      descriptor([
        { controlType: 'select', field: 'leaveType' },
        { controlType: 'datePicker', field: 'startDate', valueType: 'date' },
        { controlType: 'datePicker', field: 'endDate', valueType: 'date' },
        { controlType: 'inputNumber', field: 'leaveDays', valueType: 'number' },
        { controlType: 'input', field: 'extra' },
      ]),
    );
    expect(result.drifts).toContainEqual({
      descriptorControlType: 'input',
      field: 'extra',
      kind: 'descriptor-only',
    });
    expect(result.drifts).toContainEqual({
      field: 'remark',
      kind: 'page-only',
      pageControlType: 'textarea',
    });
  });

  it('控件类型或值类型不一致报告 type-mismatch', () => {
    const result = diffBusinessDescriptor(
      '/workflow/leave',
      descriptor([
        { controlType: 'radio', field: 'leaveType' },
        { controlType: 'datePicker', field: 'startDate', valueType: 'date' },
        { controlType: 'datePicker', field: 'endDate', valueType: 'number' },
        { controlType: 'inputNumber', field: 'leaveDays', valueType: 'number' },
        { controlType: 'textarea', field: 'remark' },
      ]),
    );
    expect(result.drifts).toContainEqual({
      descriptorControlType: 'radio',
      field: 'leaveType',
      kind: 'type-mismatch',
      pageControlType: 'select',
    });
    expect(result.drifts).toContainEqual({
      descriptorControlType: 'datePicker',
      field: 'endDate',
      kind: 'type-mismatch',
      pageControlType: 'datePicker',
    });
  });

  it('示例描述符与清单零漂移（真实样本）', () => {
    const example =
      createBusinessFormDescriptorExample() as unknown as WorkflowBusinessFormDescriptor;
    expect(diffBusinessDescriptor('/workflow/leave', example)).toEqual({
      comparable: true,
      drifts: [],
      routeFound: true,
    });
  });

  it('未登记路由或无字段声明时不产出漂移项', () => {
    expect(diffBusinessDescriptor('/workflow/unknown')).toEqual({
      comparable: false,
      drifts: [],
      routeFound: false,
    });
    // 发起入口页仅登记路由，不做字段对账。
    expect(
      diffBusinessDescriptor('/workflow/leave/start', descriptor([])),
    ).toEqual({ comparable: false, drifts: [], routeFound: true });
  });
});
