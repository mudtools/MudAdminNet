import type { WorkflowHttpClient } from '../api-resolver';

import { describe, expect, it, vi } from 'vitest';

import { createWorkflowApiResolver } from '../api-resolver';

/** 记录调用并按方法返回预设结果的客户端替身，用于验证共享实现只依赖注入的端口。 */
function createClient() {
  const http = {
    delete: vi.fn(),
    get: vi.fn(),
    post: vi.fn(),
    put: vi.fn(),
  };
  return { client: http as unknown as WorkflowHttpClient, http };
}

describe('工作流 API 解析器', () => {
  it('注入字典缓存时同一字典只请求一次，未注入时每次请求', async () => {
    const dictRows = [{ dictLabel: '年假', dictValue: '1' }];
    const { client, http } = createClient();
    http.get.mockResolvedValue(dictRows);

    const cached = createWorkflowApiResolver({
      client,
      dictCache: new Map(),
    });
    await expect(cached.form.listDictOptions('leave_type')).resolves.toEqual([
      { label: '年假', value: '1' },
    ]);
    await cached.form.listDictOptions('leave_type');
    expect(http.get).toHaveBeenCalledTimes(1);
    expect(http.get).toHaveBeenCalledWith('/system/dict/data/type/leave_type');

    http.get.mockClear();
    const uncached = createWorkflowApiResolver({ client });
    await uncached.form.listDictOptions('leave_type');
    await uncached.form.listDictOptions('leave_type');
    expect(http.get).toHaveBeenCalledTimes(2);
  });

  it('字典请求失败后不缓存失败结果', async () => {
    const { client, http } = createClient();
    http.get
      .mockRejectedValueOnce(new Error('网络异常'))
      .mockResolvedValueOnce([{ dictLabel: '事假', dictValue: '2' }]);

    const resolver = createWorkflowApiResolver({
      client,
      dictCache: new Map(),
    });

    await expect(resolver.form.listDictOptions('leave_type')).rejects.toThrow(
      '网络异常',
    );
    await expect(resolver.form.listDictOptions('leave_type')).resolves.toEqual([
      { label: '事假', value: '2' },
    ]);
    expect(http.get).toHaveBeenCalledTimes(2);
  });

  it('请假示例能力只在注入时暴露，端点与请求体保持一致', async () => {
    const { client, http } = createClient();
    http.post.mockResolvedValue({ id: '12' });

    const disabled = createWorkflowApiResolver({ client });
    expect(disabled.leave).toBeUndefined();

    const enabled = createWorkflowApiResolver({ client, leave: true });
    const values = {
      endDate: '2026-11-27',
      leaveDays: 2,
      leaveType: '年假',
      startDate: '2026-11-26',
    };
    await expect(enabled.leave?.add(values)).resolves.toEqual({ id: '12' });
    expect(http.post).toHaveBeenCalledWith('/workflow/leave', values);
  });

  it('任务写入经注入客户端发出并透传幂等键与期望版本', async () => {
    const { client, http } = createClient();
    http.post.mockResolvedValue(true);

    const resolver = createWorkflowApiResolver({ client });
    const meta = { expectedVersion: 7, idempotencyKey: 'mud-workflow:approve' };

    // 数字任务 ID 一律收敛为字符串，避免雪花 ID 精度丢失。
    await resolver.task.completeTask({ taskId: 42 }, meta);

    expect(http.post).toHaveBeenCalledWith(
      '/workflow/task/completeTask',
      { taskId: '42' },
      meta,
    );
  });

  it('发起写入透传幂等键到请求配置', async () => {
    const { client, http } = createClient();
    const resolver = createWorkflowApiResolver({ client });
    const meta = { idempotencyKey: 'mud-workflow:start:7:a1' };

    http.post.mockResolvedValueOnce({
      processInstanceId: '1001',
      taskId: '2002',
    });
    await resolver.start.startOnline(
      { definitionId: '7', expectedRevision: '0', formData: { days: 2 } },
      meta,
    );
    expect(http.post).toHaveBeenCalledWith(
      '/workflow/form/start',
      expect.objectContaining({ definitionId: '7' }),
      meta,
    );

    http.post.mockClear();
    http.post.mockResolvedValueOnce({
      processInstanceId: '1002',
      taskId: '2003',
    });
    await resolver.task.startWorkflow(
      { businessId: 'b-1', expectedRevision: '0', variables: { days: 2 } },
      meta,
    );
    expect(http.post).toHaveBeenCalledWith(
      '/workflow/task/startWorkFlow',
      expect.objectContaining({ businessId: 'b-1' }),
      meta,
    );
  });
});
