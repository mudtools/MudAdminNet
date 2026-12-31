import type {
  FlowTaskInfo,
  NextNodeInfo,
  WorkflowTaskAction,
} from '../../../core/index.js';
import type { WorkflowViewContext } from '../../api.js';

import { effectScope, nextTick, ref } from 'vue';

import { describe, expect, it, vi } from 'vitest';

import { useActionDialog } from '../use-action-dialog.js';

function task(
  id: string,
  overrides: Record<string, unknown> = {},
): FlowTaskInfo {
  return {
    buttonList: ['pop'],
    flowStatus: 'waiting',
    id,
    ...overrides,
  } as unknown as FlowTaskInfo;
}

function deferred<T>() {
  let resolve!: (value: T) => void;
  const promise = new Promise<T>((done) => {
    resolve = done;
  });
  return { promise, resolve };
}

function flushPromises(): Promise<void> {
  return new Promise((resolve) => {
    setTimeout(resolve, 0);
  });
}

function createContext() {
  const getBackNodes = vi.fn(async (): Promise<NextNodeInfo[]> => []);
  const getNextNodes = vi.fn(async (): Promise<NextNodeInfo[]> => []);
  const context = {
    api: {
      directory: {},
      task: { getBackNodes, getNextNodes },
    },
    hasAccess: () => true,
  } as unknown as WorkflowViewContext;
  return { context, getBackNodes, getNextNodes };
}

function mountDialog(
  context: WorkflowViewContext,
  state: {
    mode?: WorkflowTaskAction;
    open?: boolean;
    task?: FlowTaskInfo;
  } = {},
) {
  const open = ref(state.open ?? true);
  const mode = ref<WorkflowTaskAction>(state.mode ?? 'approve');
  const currentTask = ref<FlowTaskInfo>(state.task ?? task('task-1'));
  const scope = effectScope();
  const dialog = scope.run(() =>
    useActionDialog({
      context,
      formData: () => ({ amount: 1 }),
      mode: () => mode.value,
      open: () => open.value,
      task: () => currentTask.value,
      variables: () => ({ v: 1 }),
    }),
  );
  if (!dialog) throw new Error('弹窗状态机未初始化');
  return { currentTask, dialog, mode, open, scope };
}

describe('办理弹窗状态机', () => {
  it('打开时重置草稿并加载下一节点办理人', async () => {
    const { context, getNextNodes } = createContext();
    getNextNodes.mockResolvedValue([
      {
        nodeCode: 'n1',
        nodeName: '审批',
        nodeType: 1,
        permissionFlag: 'u1,u2',
      },
    ]);
    const { dialog, scope } = mountDialog(context);
    await flushPromises();

    expect(dialog.draft.formData).toEqual({ amount: 1 });
    expect(dialog.assigneeNodes.value.map((node) => node.nodeCode)).toEqual([
      'n1',
    ]);
    expect(getNextNodes).toHaveBeenCalledOnce();
    scope.stop();
  });

  it('切换任务时重置草稿并忽略旧任务的节点响应', async () => {
    const { context, getNextNodes } = createContext();
    const first = deferred<NextNodeInfo[]>();
    const second = deferred<NextNodeInfo[]>();
    getNextNodes
      .mockReturnValueOnce(first.promise)
      .mockReturnValueOnce(second.promise);
    const { currentTask, dialog, scope } = mountDialog(context);

    dialog.draft.message = '旧意见';
    currentTask.value = task('task-2');
    await nextTick();
    expect(dialog.draft.message).toBeUndefined();

    second.resolve([{ nodeCode: 'n2', nodeType: 1, permissionFlag: 'u1' }]);
    await flushPromises();
    expect(dialog.assigneeNodes.value.map((node) => node.nodeCode)).toEqual([
      'n2',
    ]);

    first.resolve([{ nodeCode: 'n1', nodeType: 1, permissionFlag: 'u1' }]);
    await flushPromises();
    expect(dialog.assigneeNodes.value.map((node) => node.nodeCode)).toEqual([
      'n2',
    ]);
    expect(dialog.nodeLoading.value).toBe(false);
    scope.stop();
  });

  it('关闭弹窗时作废在途请求并复位加载态', async () => {
    const { context, getNextNodes } = createContext();
    const pending = deferred<NextNodeInfo[]>();
    getNextNodes.mockReturnValueOnce(pending.promise);
    const { dialog, open, scope } = mountDialog(context);
    expect(dialog.nodeLoading.value).toBe(true);

    open.value = false;
    await nextTick();
    expect(dialog.nodeLoading.value).toBe(false);

    pending.resolve([{ nodeCode: 'n1', nodeType: 1, permissionFlag: 'u1' }]);
    await flushPromises();
    expect(dialog.assigneeNodes.value).toEqual([]);
    scope.stop();
  });

  it('驳回模式加载驳回节点，转办模式不请求节点', async () => {
    const { context, getBackNodes, getNextNodes } = createContext();
    const reject = mountDialog(context, { mode: 'reject' });
    await flushPromises();
    expect(getBackNodes).toHaveBeenCalledOnce();
    expect(getNextNodes).not.toHaveBeenCalled();
    reject.scope.stop();

    const transfer = mountDialog(context, { mode: 'transfer' });
    await flushPromises();
    expect(getNextNodes).toHaveBeenCalledTimes(0);
    expect(getBackNodes).toHaveBeenCalledTimes(1);
    transfer.scope.stop();
  });

  it('人员选择器确认后写入节点办理人、转办人与抄送人', async () => {
    const { context } = createContext();
    const { dialog, scope } = mountDialog(context);
    await flushPromises();
    const user = { userId: 'u1', userName: 'alice' };

    dialog.openAssigneePicker({
      nodeCode: 'n1',
      nodeType: 1,
      permissionFlag: 'u1,u2',
    } as NextNodeInfo);
    dialog.confirmPicker([user]);
    expect(dialog.assigneeUsers.value.n1).toEqual([user]);

    dialog.openTransferPicker();
    dialog.confirmPicker([user]);
    expect(dialog.transferUser.value).toEqual(user);

    dialog.picker.value = {
      multiple: true,
      open: true,
      selected: [],
    };
    dialog.confirmPicker([user]);
    expect(dialog.copyUsers.value).toEqual([user]);
    scope.stop();
  });

  it('认领模式不请求下一节点也不产生办理人校验项', async () => {
    const { context, getNextNodes } = createContext();
    const { dialog, scope } = mountDialog(context, {
      mode: 'claim',
      task: task('task-1', { buttonList: ['pop'] }),
    });
    await flushPromises();

    expect(getNextNodes).not.toHaveBeenCalled();
    expect(dialog.assigneeNodes.value).toEqual([]);
    expect(dialog.nodeLoading.value).toBe(false);
    scope.stop();
  });

  it('办理人权限标识去空白，关闭弹窗时清理人员选择器', async () => {
    const { context } = createContext();
    const { dialog, open, scope } = mountDialog(context);
    await flushPromises();

    dialog.openAssigneePicker({
      nodeCode: 'n1',
      nodeType: 1,
      permissionFlag: ' u1 , u2 ',
    } as NextNodeInfo);
    expect(dialog.picker.value?.allowUserIds).toEqual(['u1', 'u2']);

    open.value = false;
    await nextTick();
    expect(dialog.picker.value).toBeUndefined();
    scope.stop();
  });
});
