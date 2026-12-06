import { describe, expect, it } from 'vitest';

import { toSavePayload } from '../definition-payload';

describe('流程定义写模型组装', () => {
  it('新增只输出可写字段，不含 id 与修订号', () => {
    const payload = toSavePayload({
      category: '100',
      flowCode: 'leave',
      flowName: '员工请假流程',
    });

    expect(payload.category).toBe('100');
    expect(payload.flowCode).toBe('leave');
    expect(payload.flowName).toBe('员工请假流程');
    expect(payload).not.toHaveProperty('id');
    expect(payload).not.toHaveProperty('expectedRevision');
  });

  it('编辑输出 id，且不回传任何只读投影', () => {
    const payload = toSavePayload({
      category: '100',
      flowCode: 'leave',
      flowName: '员工请假流程',
      id: '9001',
    });

    expect(payload).toEqual({
      category: '100',
      flowCode: 'leave',
      flowName: '员工请假流程',
      id: '9001',
    });
    expect(payload).not.toHaveProperty('formBinding');
    expect(payload).not.toHaveProperty('formPath');
    expect(payload).not.toHaveProperty('version');
    expect(payload).not.toHaveProperty('isPublish');
  });

  it('编码与名称前后空格被裁剪', () => {
    const payload = toSavePayload({
      flowCode: '  leave  ',
      flowName: ' 员工请假流程 ',
    });

    expect(payload.flowCode).toBe('leave');
    expect(payload.flowName).toBe('员工请假流程');
    expect(payload.category).toBeUndefined();
  });

  it('id 为 undefined 时不输出 id 键', () => {
    expect(toSavePayload({ flowCode: 'leave' })).not.toHaveProperty('id');
  });
});
