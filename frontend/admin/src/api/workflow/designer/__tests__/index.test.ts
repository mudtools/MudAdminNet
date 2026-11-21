import { beforeEach, describe, expect, it, vi } from 'vitest';

import {
  executeHandle,
  handlerFeedback,
  queryDefById,
  queryFlowChart,
  saveDesignerJson,
} from '../index';

const { get, postWithMsg } = vi.hoisted(() => ({
  get: vi.fn(),
  postWithMsg: vi.fn(),
}));

vi.mock('@/utils/http', () => ({
  alovaInstance: { get, postWithMsg },
}));

describe('设计器 api 参数序列化', () => {
  beforeEach(() => {
    get.mockReset();
    postWithMsg.mockReset();
  });

  it('save-json 默认携带 onlyNodeSkip=false 头', () => {
    const def = { flowCode: 'demo_leave', nodeList: [] };
    saveDesignerJson(def as any);
    expect(postWithMsg).toHaveBeenCalledWith('/warm-flow/save-json', def, {
      headers: { onlyNodeSkip: 'false' },
    });
  });

  it('save-json 仅保存跳转时 onlyNodeSkip=true', () => {
    saveDesignerJson({ nodeList: [] } as any, true);
    expect(postWithMsg).toHaveBeenCalledWith(
      '/warm-flow/save-json',
      { nodeList: [] },
      { headers: { onlyNodeSkip: 'true' } },
    );
  });

  it('query-def/{id} 与 query-flow-chart/{id} 路径插值', () => {
    queryDefById(123);
    expect(get).toHaveBeenCalledWith('/warm-flow/query-def/123');
    queryFlowChart('456');
    expect(get).toHaveBeenCalledWith('/warm-flow/query-flow-chart/456');
  });

  it('handler-feedback 以 repeat query 传 storageIds 数组', () => {
    handlerFeedback(['1', 'role:2', 'dept:3']);
    expect(get).toHaveBeenCalledWith('/warm-flow/handler-feedback', {
      params: { storageIds: ['1', 'role:2', 'dept:3'] },
    });
  });

  it('execute/handle query 传任务参数、body 传表单数据与办理扩展', () => {
    const body = { formData: { day: 3 }, fileId: 'f1' };
    executeHandle({ taskId: '9', skipType: 'PASS', message: '同意' }, body);
    expect(postWithMsg).toHaveBeenCalledWith(
      '/warm-flow/execute/handle',
      body,
      { params: { taskId: '9', skipType: 'PASS', message: '同意' } },
    );
  });

  it('execute/handle 无表单数据时 body 为空对象', () => {
    executeHandle({ taskId: '9' });
    expect(postWithMsg).toHaveBeenCalledWith(
      '/warm-flow/execute/handle',
      {},
      { params: { taskId: '9' } },
    );
  });
});
