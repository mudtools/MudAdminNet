import type { FlowTaskInfo, WorkflowPageResult } from '../../../core/index.js';
import type { WorkflowViewContext as Context } from '../../api.js';

import { effectScope, ref } from 'vue';

import { describe, expect, it, vi } from 'vitest';

import { useWorkflowTaskList } from '../use-workflow-task-list.js';

function task(id: string): FlowTaskInfo {
  return {
    applyNode: false,
    ccUnread: false,
    claimable: false,
    definitionId: 'definition-1',
    flowStatus: 'waiting',
    id,
    instanceId: `instance-${id}`,
    nodeType: 1,
  };
}

function deferred<T>() {
  let resolve!: (value: T) => void;
  const promise = new Promise<T>((done) => {
    resolve = done;
  });
  return { promise, resolve };
}

function page(rows: FlowTaskInfo[]): WorkflowPageResult<FlowTaskInfo> {
  return { rows, total: rows.length };
}

function flushPromises(): Promise<void> {
  return new Promise((resolve) => {
    setTimeout(resolve, 0);
  });
}

function runList(
  scope: ReturnType<typeof effectScope>,
  factory: () => ReturnType<typeof useWorkflowTaskList>,
) {
  const list = scope.run(factory);
  if (!list) throw new Error('任务列表组合式函数未初始化');
  return list;
}

describe('共享任务列表组合式函数', () => {
  it('筛选变化后旧响应不能覆盖新列表', async () => {
    const first = deferred<WorkflowPageResult<FlowTaskInfo>>();
    const second = deferred<WorkflowPageResult<FlowTaskInfo>>();
    const pageWaiting = vi
      .fn()
      .mockReturnValueOnce(first.promise)
      .mockReturnValueOnce(second.promise);
    const context = {
      api: { directory: { listUsers: vi.fn() }, task: { pageWaiting } },
      hasAccess: vi.fn(() => true),
    } as unknown as Context;
    const filters = ref<Record<string, unknown>>({});
    const scope = effectScope();
    const list = runList(scope, () =>
      useWorkflowTaskList({ context, filters, pageSize: 10, panel: 'waiting' }),
    );

    filters.value = { flowName: '请假' };
    second.resolve(page([task('new')]));
    await flushPromises();
    expect(list.items.value.map((item) => item.id)).toEqual(['new']);
    first.resolve(page([task('old')]));
    await flushPromises();
    expect(list.items.value.map((item) => item.id)).toEqual(['new']);
    expect(pageWaiting.mock.calls[1]?.[0]).toEqual({
      flowName: '请假',
      pageNum: 1,
      pageSize: 10,
    });
    scope.stop();
  });

  it('加载更多按 id 去重，并保留分页游标', async () => {
    const pageWaiting = vi
      .fn()
      .mockResolvedValueOnce({ rows: [task('1')], total: 2 })
      .mockResolvedValueOnce({ rows: [task('1'), task('2')], total: 2 });
    const context = {
      api: { directory: { listUsers: vi.fn() }, task: { pageWaiting } },
      hasAccess: vi.fn(() => true),
    } as unknown as Context;
    const scope = effectScope();
    const list = runList(scope, () =>
      useWorkflowTaskList({ context, panel: 'waiting' }),
    );
    await flushPromises();
    expect(list.hasMore.value).toBe(true);
    await list.loadMore();
    expect(list.items.value.map((item) => item.id)).toEqual(['1', '2']);
    expect(list.hasMore.value).toBe(false);
    expect(pageWaiting.mock.calls[1]?.[0]).toMatchObject({ pageNum: 2 });
    scope.stop();
  });

  it('打开未读抄送后标记已读，不阻塞选择', async () => {
    const markCcRead = vi.fn().mockResolvedValue(undefined);
    const row = { ...task('1'), ccUnread: true };
    const context = {
      api: {
        directory: { listUsers: vi.fn() },
        task: {
          markCcRead,
          pageCopies: vi.fn().mockResolvedValue(page([row])),
        },
      },
      hasAccess: vi.fn(() => true),
    } as unknown as Context;
    const scope = effectScope();
    const list = runList(scope, () =>
      useWorkflowTaskList({
        context,
        markReadOnOpen: true,
        panel: 'copies',
      }),
    );
    await flushPromises();
    await list.selectItem('1');
    expect(markCcRead).toHaveBeenCalledWith('1');
    expect(list.items.value[0]).toMatchObject({ ccUnread: false });
    expect(list.selectedItem.value?.id).toBe('1');
    scope.stop();
  });

  it('重复点击同一条未读抄送只发送一次已读请求', async () => {
    const pending = deferred<undefined>();
    const markCcRead = vi.fn(() => pending.promise);
    const row = { ...task('1'), ccUnread: true };
    const context = {
      api: {
        directory: { listUsers: vi.fn() },
        task: {
          markCcRead,
          pageCopies: vi.fn().mockResolvedValue(page([row])),
        },
      },
      hasAccess: vi.fn(() => true),
    } as unknown as Context;
    const enabled = ref(false);
    const scope = effectScope();
    const list = runList(scope, () =>
      useWorkflowTaskList({
        context,
        markReadOnOpen: () => enabled.value,
        panel: 'copies',
      }),
    );
    await flushPromises();
    enabled.value = true;

    const first = list.selectItem('1');
    const second = list.selectItem('1');
    pending.resolve(undefined);
    await Promise.all([first, second]);

    expect(markCcRead).toHaveBeenCalledTimes(1);
    expect(list.items.value[0]).toMatchObject({ ccUnread: false });
    scope.stop();
  });

  it('关闭已读标记时不发送已读请求', async () => {
    const markCcRead = vi.fn().mockResolvedValue(undefined);
    const row = { ...task('1'), ccUnread: true };
    const context = {
      api: {
        directory: { listUsers: vi.fn() },
        task: {
          markCcRead,
          pageCopies: vi.fn().mockResolvedValue(page([row])),
        },
      },
      hasAccess: vi.fn(() => true),
    } as unknown as Context;
    const scope = effectScope();
    const list = runList(scope, () =>
      useWorkflowTaskList({
        context,
        markReadOnOpen: false,
        panel: 'copies',
      }),
    );
    await flushPromises();
    await list.selectItem('1');

    expect(markCcRead).not.toHaveBeenCalled();
    expect(list.items.value[0]).toMatchObject({ ccUnread: true });
    scope.stop();
  });

  it('请求失败时保留错误信息且不吞掉列表快照', async () => {
    const pageWaiting = vi
      .fn()
      .mockResolvedValueOnce(page([task('1')]))
      .mockRejectedValueOnce(new Error('网络超时'));
    const context = {
      api: { directory: { listUsers: vi.fn() }, task: { pageWaiting } },
      hasAccess: vi.fn(() => true),
    } as unknown as Context;
    const scope = effectScope();
    const list = runList(scope, () =>
      useWorkflowTaskList({ context, panel: 'waiting' }),
    );
    await flushPromises();
    await list.reload();

    expect(list.error.value).toBe('网络超时');
    expect(list.items.value.map((item) => item.id)).toEqual(['1']);
    expect(list.loading.value).toBe(false);
    scope.stop();
  });
});
