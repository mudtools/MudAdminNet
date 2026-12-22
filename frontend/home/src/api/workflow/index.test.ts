import { beforeEach, describe, expect, it, vi } from 'vitest';

import { workflowApiResolver } from './index';

const http = vi.hoisted(() => ({
  delete: vi.fn(),
  get: vi.fn(),
  post: vi.fn(),
  put: vi.fn(),
}));

vi.mock('@/runtime', () => ({
  runtime: { http },
}));

const taskId = '1761400000000011501';
const instanceId = '1761400000000011601';
const businessId = '1761400000000011701';

describe('业务端工作流 API resolver', () => {
  beforeEach(() => {
    vi.resetAllMocks();
  });

  it('待办分页使用现有端点并保留 rows/total', async () => {
    const page = { rows: [{ id: taskId }], total: 1 };
    const params = { flowCode: 'demo_leave', pageNum: 2, pageSize: 20 };
    http.get.mockResolvedValue(page);

    await expect(workflowApiResolver.task.pageWaiting(params)).resolves.toBe(
      page,
    );
    expect(http.get).toHaveBeenCalledWith('/workflow/task/pageByTaskWait', {
      params,
    });
  });

  it('发起上下文按流程编码读取最新定义修订号', async () => {
    const context = {
      definitionId: '1761400000000011500',
      designRevision: '7',
      flowCode: 'demo leave',
    };
    http.get.mockResolvedValue(context);

    await expect(
      workflowApiResolver.task.startContext('demo leave'),
    ).resolves.toBe(context);
    expect(http.get).toHaveBeenCalledWith(
      '/workflow/task/startContext/demo%20leave',
    );
  });

  it('发起流程保持字符串 ID 并透传精确定义与修订号', async () => {
    http.post.mockResolvedValue({
      processInstanceId: instanceId,
      taskId,
    });
    const data = {
      businessId,
      businessTitle: '请假申请',
      definitionId: '1761400000000011500',
      expectedRevision: '7',
      flowCode: 'demo_leave',
      variables: { leaveDays: 2 },
    };

    await expect(workflowApiResolver.task.startWorkflow(data)).resolves.toEqual(
      {
        instanceId,
        taskId,
      },
    );
    expect(http.post).toHaveBeenCalledWith(
      '/workflow/task/startWorkFlow',
      data,
      {},
    );
    expect(typeof businessId).toBe('string');
  });

  it('所有带元数据的任务写入均传递幂等键和期望版本', async () => {
    const meta = {
      expectedVersion: 7,
      idempotencyKey: 'mud-workflow:approve:task:attempt',
    };
    http.post.mockResolvedValue(true);

    await workflowApiResolver.task.completeTask({ taskId }, meta);
    await workflowApiResolver.task.rejectTask(
      { message: '退回', nodeCode: 'apply', taskId },
      meta,
    );
    await workflowApiResolver.task.transferTask(
      { taskId, userId: '1761400000000011801' },
      meta,
    );
    await workflowApiResolver.task.executeHandle(
      { skipType: 'PASS', taskId },
      { formData: { leaveDays: 2 } },
      meta,
    );
    await workflowApiResolver.task.claimTask(taskId, meta);

    expect(http.post.mock.calls).toEqual([
      ['/workflow/task/completeTask', { taskId }, meta],
      [
        '/workflow/task/backProcess',
        { message: '退回', nodeCode: 'apply', taskId },
        meta,
      ],
      [
        '/workflow/task/taskOperation/transferTask',
        { taskId, userId: '1761400000000011801' },
        meta,
      ],
      [
        '/workflow/designer/execute/handle',
        { formData: { leaveDays: 2 } },
        { params: { skipType: 'PASS', taskId }, ...meta },
      ],
      [`/workflow/task/claimTask/${taskId}`, undefined, meta],
    ]);
  });

  it('附件逐个上传并按原文件顺序返回 OSS ID', async () => {
    const first = new File(['first'], 'first.txt', { type: 'text/plain' });
    const second = new File(['second'], 'second.txt', { type: 'text/plain' });
    http.post
      .mockResolvedValueOnce({ ossId: 101 })
      .mockResolvedValueOnce({ ossId: '102' });

    await expect(
      workflowApiResolver.directory.uploadFiles?.([first, second]),
    ).resolves.toEqual(['101', '102']);

    expect(http.post).toHaveBeenCalledTimes(2);
    const [firstUrl, firstBody, firstConfig] = http.post.mock.calls[0] ?? [];
    const [secondUrl, secondBody] = http.post.mock.calls[1] ?? [];
    expect(firstUrl).toBe('/workflow/form/upload');
    expect(secondUrl).toBe('/workflow/form/upload');
    expect(firstBody).toBeInstanceOf(FormData);
    expect(firstBody.get('file')).toBe(first);
    expect(secondBody.get('file')).toBe(second);
    expect(firstConfig).toMatchObject({
      headers: { 'Content-Type': 'multipart/form-data;charset=UTF-8' },
      timeout: 60_000,
    });
  });

  it('附件上传响应缺少 OSS ID 时拒绝静默成功', async () => {
    const file = new File(['first'], 'first.txt', { type: 'text/plain' });
    http.post.mockResolvedValue({ ossId: null });

    await expect(
      workflowApiResolver.directory.uploadFiles?.([file]),
    ).rejects.toThrow('附件「first.txt」上传响应缺少文件 ID。');
  });

  it('工作流用户目录使用最小投影且雪花 ID 保持字符串', async () => {
    const secondUserId = '1761400000000011901';
    http.get.mockResolvedValue({
      rows: [
        {
          deptId: '1001',
          nickName: '张三',
          userId: taskId,
          userName: 'zhangsan',
        },
        {
          deptId: 1002,
          nickName: '李四',
          userId: secondUserId,
          userName: 'lisi',
        },
      ],
      total: 2,
    });
    const params = { keyword: '张', pageNum: 1, pageSize: 10 };

    const result = await workflowApiResolver.directory.listUsers(params);

    expect(http.get).toHaveBeenCalledWith('/workflow/designer/user-options', {
      params,
    });
    expect(result.total).toBe(2);
    expect(result.rows).toEqual([
      {
        deptId: '1001',
        nickName: '张三',
        userId: taskId,
        userName: 'zhangsan',
      },
      {
        deptId: '1002',
        nickName: '李四',
        userId: secondUserId,
        userName: 'lisi',
      },
    ]);
    expect(result.rows.every((user) => typeof user.userId === 'string')).toBe(
      true,
    );
  });

  it('任务面板读取使用当前用户待办、已办、抄送和申请端点', async () => {
    const taskPage = { rows: [], total: 0 };
    const instancePage = { rows: [], total: 0 };
    const params = { pageNum: 1, pageSize: 10 };
    http.get
      .mockResolvedValueOnce(taskPage)
      .mockResolvedValueOnce(taskPage)
      .mockResolvedValueOnce(instancePage);

    await workflowApiResolver.task.pageCopies(params);
    await workflowApiResolver.task.pageFinished(params);
    await workflowApiResolver.task.pageInstances(params);

    expect(http.get.mock.calls).toEqual([
      ['/workflow/task/pageByTaskCopy', { params }],
      ['/workflow/task/pageByTaskFinish', { params }],
      ['/workflow/instance/pageByCurrent', { params }],
    ]);
  });

  it('按任务、历史和实例来源加载在线表单', async () => {
    const form = { data: { leaveDays: 2 }, form: null };
    http.get.mockResolvedValue(form);

    await expect(
      workflowApiResolver.task.loadForm('task', taskId),
    ).resolves.toBe(form);
    await expect(
      workflowApiResolver.task.loadForm('history', taskId),
    ).resolves.toBe(form);
    await expect(
      workflowApiResolver.task.loadForm('instance', instanceId),
    ).resolves.toBe(form);

    expect(http.get.mock.calls).toEqual([
      [`/workflow/designer/execute/load/${taskId}`],
      [`/workflow/designer/execute/hisLoad/${taskId}`],
      [`/workflow/designer/execute/instance/${instanceId}`],
    ]);
  });

  it('节点查询使用现有任务端点', async () => {
    const nodes = [{ nodeCode: 'review', nodeName: '审批', nodeType: 1 }];
    http.get.mockResolvedValueOnce(nodes);
    http.post.mockResolvedValueOnce(nodes);

    await expect(
      workflowApiResolver.task.getBackNodes(taskId, 'apply'),
    ).resolves.toBe(nodes);
    await expect(
      workflowApiResolver.task.getNextNodes({ nodeCode: 'apply', taskId }),
    ).resolves.toBe(nodes);

    expect(http.get).toHaveBeenCalledWith(
      `/workflow/task/getBackTaskNode/${taskId}/apply`,
    );
    expect(http.post).toHaveBeenCalledWith('/workflow/task/getNextNodeList', {
      taskId,
    });
  });

  it('请假 CRUD 使用现有端点并保持实体响应形状', async () => {
    const leave = {
      applyCode: 'BJ20261126001',
      endDate: '2026-11-27',
      id: businessId,
      leaveDays: 2,
      leaveType: '年假',
      startDate: '2026-11-26',
    };
    const values = {
      endDate: leave.endDate,
      leaveDays: leave.leaveDays,
      leaveType: leave.leaveType,
      startDate: leave.startDate,
    };
    const page = { rows: [leave], total: 1 };
    http.post.mockResolvedValue(leave);
    http.get.mockResolvedValueOnce(leave).mockResolvedValueOnce(page);
    http.put.mockResolvedValue(leave);
    http.delete.mockResolvedValue(undefined);

    await expect(workflowApiResolver.leave?.add(values)).resolves.toBe(leave);
    await expect(workflowApiResolver.leave?.get(businessId)).resolves.toBe(
      leave,
    );
    await expect(
      workflowApiResolver.leave?.list({ pageNum: 1, pageSize: 10 }),
    ).resolves.toBe(page);
    await expect(
      workflowApiResolver.leave?.update({ ...values, id: businessId }),
    ).resolves.toBe(leave);
    await expect(
      workflowApiResolver.leave?.remove(businessId),
    ).resolves.toBeUndefined();

    expect(http.post).toHaveBeenCalledWith('/workflow/leave', values);
    expect(http.get.mock.calls).toEqual([
      [`/workflow/leave/${businessId}`],
      ['/workflow/leave/list', { params: { pageNum: 1, pageSize: 10 } }],
    ]);
    expect(http.put).toHaveBeenCalledWith('/workflow/leave', {
      ...values,
      id: businessId,
    });
    expect(http.delete).toHaveBeenCalledWith(`/workflow/leave/${businessId}`);
  });
});
