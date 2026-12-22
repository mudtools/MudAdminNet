import { beforeEach, describe, expect, it, vi } from 'vitest';

import {
  executeHandle,
  executeHisLoad,
  executeInstance,
  executeLoad,
  handlerFeedback,
  handlerResult,
  handlerType,
  listenerList,
  nodeExt,
  queryDefById,
  queryFlowChart,
  saveDesignerJson,
  validateDesignerDefinition,
} from '../index';

const { get, post, postWithMsg } = vi.hoisted(() => ({
  get: vi.fn(),
  post: vi.fn(),
  postWithMsg: vi.fn(),
}));

vi.mock('@/runtime', () => ({
  runtime: { http: { get, post, postWithMsg } },
}));

describe('设计器 api 参数序列化', () => {
  beforeEach(() => {
    get.mockReset();
    post.mockReset();
    postWithMsg.mockReset();
  });

  it('save-json 原子保存定义与表单组合载荷', () => {
    const body = {
      definition: { flowCode: 'demo_leave', nodeList: [] },
      expectedRevision: '0',
      form: { mode: 'none' },
    } as any;
    saveDesignerJson(body);
    expect(postWithMsg).toHaveBeenCalledWith(
      '/workflow/designer/save-json',
      body,
    );
  });

  it('validate 使用 POST 且不显示成功消息', () => {
    const body = {
      definition: { nodeList: [] },
      form: { mode: 'none' },
    } as any;
    validateDesignerDefinition(body);
    expect(post).toHaveBeenCalledWith('/workflow/designer/validate', body);
    expect(postWithMsg).not.toHaveBeenCalled();
  });

  it.each([
    ['handlerType', handlerType, '/workflow/designer/handler-type'],
    ['nodeExt', nodeExt, '/workflow/designer/node-ext'],
    ['listenerList', listenerList, '/workflow/designer/listener-list'],
  ] as const)('%s 使用设计器统一路由', (_name, request, url) => {
    request();
    expect(get).toHaveBeenCalledWith(url);
  });

  it('query-def/{id} 与 query-flow-chart/{id} 路径插值', () => {
    queryDefById(123);
    expect(get).toHaveBeenCalledWith('/workflow/designer/query-def/123');
    queryFlowChart('456');
    expect(get).toHaveBeenCalledWith('/workflow/designer/query-flow-chart/456');
  });

  it('handler-result 透传办理人查询参数', () => {
    const params = {
      handlerType: 'user',
      handlerName: '张三',
      pageNum: 1,
      pageSize: 20,
    };
    handlerResult(params);
    expect(get).toHaveBeenCalledWith('/workflow/designer/handler-result', {
      params,
    });
  });

  it('handler-feedback 以 repeat query 传 storageIds 数组', () => {
    handlerFeedback(['1', 'role:2', 'dept:3']);
    expect(get).toHaveBeenCalledWith('/workflow/designer/handler-feedback', {
      params: { storageIds: ['1', 'role:2', 'dept:3'] },
    });
  });

  it.each([
    ['executeLoad', executeLoad, '9', '/workflow/designer/execute/load/9'],
    [
      'executeHisLoad',
      executeHisLoad,
      '8',
      '/workflow/designer/execute/hisLoad/8',
    ],
    [
      'executeInstance',
      executeInstance,
      '7',
      '/workflow/designer/execute/instance/7',
    ],
  ] as const)('%s 使用运行期设计器路由', (_name, request, id, url) => {
    request(id as any);
    expect(get).toHaveBeenCalledWith(url);
  });

  it('execute/handle query 传任务参数、body 传表单数据与办理扩展', () => {
    const body = { formData: { day: 3 }, fileId: 'f1' };
    executeHandle({ taskId: '9', skipType: 'PASS', message: '同意' }, body);
    expect(postWithMsg).toHaveBeenCalledWith(
      '/workflow/designer/execute/handle',
      body,
      { params: { taskId: '9', skipType: 'PASS', message: '同意' } },
    );
  });

  it('execute/handle 无表单数据时 body 为空对象', () => {
    executeHandle({ taskId: '9' });
    expect(postWithMsg).toHaveBeenCalledWith(
      '/workflow/designer/execute/handle',
      {},
      { params: { taskId: '9' } },
    );
  });

  it('execute/handle 透传幂等键与期望版本', () => {
    executeHandle(
      { taskId: '9', skipType: 'PASS' },
      { formData: { day: 3 } },
      { expectedVersion: 4, idempotencyKey: 'mud-workflow:approve:9:a' },
    );
    expect(postWithMsg).toHaveBeenCalledWith(
      '/workflow/designer/execute/handle',
      { formData: { day: 3 } },
      {
        expectedVersion: 4,
        idempotencyKey: 'mud-workflow:approve:9:a',
        params: { taskId: '9', skipType: 'PASS' },
      },
    );
  });
});
