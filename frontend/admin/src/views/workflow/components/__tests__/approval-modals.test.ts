import { mount } from '@vue/test-utils';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import ApplyModal from '../apply-modal.vue';
import ApprovalModal from '../approval-modal.vue';
import ApprovalRejectionModal from '../approval-rejection-modal.vue';
import { resetApprovalWriteKeys } from '../approval-write';

const state = vi.hoisted(() => ({
  formValidate: vi.fn(),
  message: {
    error: vi.fn(),
    info: vi.fn(),
    success: vi.fn(),
    warning: vi.fn(),
  },
  modalApi: {
    close: vi.fn(),
    getData: vi.fn(),
    modalLoading: vi.fn(),
  },
  modalOptions: null as any,
}));

const api = vi.hoisted(() => ({
  backProcess: vi.fn(),
  completeTask: vi.fn(),
  executeHandle: vi.fn(),
  getBackTaskNode: vi.fn(),
  getNextNodeList: vi.fn(),
  getTaskByTaskId: vi.fn(),
}));

vi.mock('@/api/workflow/designer', () => ({
  executeHandle: api.executeHandle,
}));
vi.mock('@/api/workflow/task', () => ({
  backProcess: api.backProcess,
  completeTask: api.completeTask,
  getBackTaskNode: api.getBackTaskNode,
  getNextNodeList: api.getNextNodeList,
  getTaskByTaskId: api.getTaskByTaskId,
}));
vi.mock('@/components', async () => {
  const { h: build } = await import('vue');
  return {
    useVbenModal: (options: any) => {
      state.modalOptions = options;
      const BasicModal = {
        name: 'BasicModal',
        setup(_: unknown, { slots }: any) {
          return () => build('div', slots.default?.());
        },
      };
      return [BasicModal, state.modalApi];
    },
  };
});
vi.mock('@/components/global/form', async () => {
  const { h: build } = await import('vue');
  return {
    FormSelect: {
      name: 'FormSelect',
      props: ['options', 'value'],
      setup: () => () => build('div', { class: 'form-select-stub' }),
    },
    FormTextArea: {
      name: 'FormTextArea',
      props: ['value'],
      setup: () => () => build('textarea', { class: 'form-textarea-stub' }),
    },
  };
});
vi.mock('@/components/upload', async () => {
  const { h: build } = await import('vue');
  return {
    FileUpload: {
      name: 'FileUpload',
      setup: () => () => build('div', { class: 'upload-stub' }),
    },
  };
});
vi.mock('@/utils', () => ({
  cloneDeep: <T>(value: T) => JSON.parse(JSON.stringify(value)) as T,
  getPopupContainer: () => document.body,
}));
vi.mock('lodash-es', () => ({
  cloneDeep: <T>(value: T) => JSON.parse(JSON.stringify(value)) as T,
}));
vi.mock('../copy-component.vue', async () => {
  const { h: build } = await import('vue');
  return {
    default: {
      name: 'CopyComponent',
      props: ['userList', 'allowUserIds'],
      setup: () => () => build('div', { class: 'copy-stub' }),
    },
  };
});
vi.mock('antdv-next', async () => {
  const { defineComponent, h: build } = await import('vue');
  const Form = defineComponent({
    name: 'AntForm',
    setup(_: unknown, { expose, slots }: any) {
      expose({
        resetFields: vi.fn(),
        validate: () => state.formValidate(),
      });
      return () => build('form', slots.default?.());
    },
  });
  return {
    Alert: {
      name: 'Alert',
      props: ['message'],
      setup: () => () => build('div', { class: 'alert-stub' }),
    },
    Form,
    FormItem: {
      name: 'FormItem',
      setup:
        (_: unknown, { slots }: any) =>
        () =>
          build('div', slots.default?.()),
    },
  };
});

function onlineFormRenderer(overrides: Record<string, unknown> = {}) {
  return {
    getData: vi.fn(() => ({ reason: '事假' })),
    validate: vi.fn(async () => true),
    waitForUploads: vi.fn(async () => undefined),
    ...overrides,
  };
}

beforeEach(() => {
  vi.clearAllMocks();
  resetApprovalWriteKeys();
  (window as any).message = state.message;
  state.formValidate.mockReset();
  state.formValidate.mockResolvedValue(undefined);
  api.backProcess.mockResolvedValue(undefined);
  api.completeTask.mockResolvedValue(undefined);
  api.executeHandle.mockResolvedValue(undefined);
  api.getBackTaskNode.mockResolvedValue([
    { nodeCode: 'apply', nodeName: '申请人' },
  ]);
  api.getNextNodeList.mockResolvedValue([]);
  api.getTaskByTaskId.mockResolvedValue({
    buttonList: [],
    varList: { base: 1 },
  });
});

describe('审批同意弹窗写入元数据', () => {
  it('在线表单节点走 executeHandle 并携带幂等键与期望版本', async () => {
    const renderer = onlineFormRenderer();
    state.modalApi.getData.mockReturnValue({
      assignPermission: false,
      copyPermission: false,
      onlineForm: renderer,
      taskId: 't1',
      taskVersion: 5,
    });
    const wrapper = mount(ApprovalModal);

    await state.modalOptions.onOpenChange(true);
    await state.modalOptions.onConfirm();

    expect(renderer.waitForUploads).toHaveBeenCalled();
    expect(renderer.validate).toHaveBeenCalled();
    expect(api.completeTask).not.toHaveBeenCalled();
    expect(api.executeHandle).toHaveBeenCalledWith(
      expect.objectContaining({ skipType: 'PASS', taskId: 't1' }),
      expect.objectContaining({ formData: { reason: '事假' } }),
      expect.objectContaining({
        expectedVersion: 5,
        idempotencyKey: expect.stringMatching(/^mud-workflow:approve:t1:/),
      }),
    );
    expect(state.modalApi.close).toHaveBeenCalledOnce();
    expect(wrapper.emitted('complete')).toBeTruthy();
  });

  it('普通业务表单单据走 completeTask 并携带元数据', async () => {
    state.modalApi.getData.mockReturnValue({
      assignPermission: false,
      copyPermission: false,
      taskId: 't1',
      taskVersion: 3,
    });
    mount(ApprovalModal);

    await state.modalOptions.onOpenChange(true);
    await state.modalOptions.onConfirm();

    expect(api.executeHandle).not.toHaveBeenCalled();
    expect(api.completeTask).toHaveBeenCalledWith(
      expect.objectContaining({ skipType: 'PASS', taskId: 't1' }),
      expect.objectContaining({
        expectedVersion: 3,
        idempotencyKey: expect.stringMatching(/^mud-workflow:approve:t1:/),
      }),
    );
  });

  it('在线表单校验失败时不提交也不关闭弹窗', async () => {
    const renderer = onlineFormRenderer({
      validate: vi.fn(async () => false),
    });
    state.modalApi.getData.mockReturnValue({
      assignPermission: false,
      copyPermission: false,
      onlineForm: renderer,
      taskId: 't1',
      taskVersion: 1,
    });
    mount(ApprovalModal);

    await state.modalOptions.onOpenChange(true);
    await state.modalOptions.onConfirm();

    expect(api.executeHandle).not.toHaveBeenCalled();
    expect(api.completeTask).not.toHaveBeenCalled();
    expect(state.modalApi.close).not.toHaveBeenCalled();
    expect(state.message.warning).toHaveBeenCalled();
  });

  it('表单校验失败时不提交也不弹出提交失败提示', async () => {
    state.formValidate.mockRejectedValueOnce({
      errorFields: [{ name: ['message'], errors: ['必填'] }],
    });
    state.modalApi.getData.mockReturnValue({
      assignPermission: false,
      copyPermission: false,
      taskId: 't1',
      taskVersion: 2,
    });
    mount(ApprovalModal);

    await state.modalOptions.onOpenChange(true);
    await state.modalOptions.onConfirm();

    expect(api.executeHandle).not.toHaveBeenCalled();
    expect(api.completeTask).not.toHaveBeenCalled();
    expect(state.message.error).not.toHaveBeenCalled();
    expect(state.modalApi.close).not.toHaveBeenCalled();
  });

  it('提交未完成时重复确认只发起一次请求', async () => {
    let resolve!: () => void;
    api.executeHandle.mockReturnValue(
      new Promise<void>((done) => {
        resolve = done;
      }),
    );
    const renderer = onlineFormRenderer();
    state.modalApi.getData.mockReturnValue({
      assignPermission: false,
      copyPermission: false,
      onlineForm: renderer,
      taskId: 't1',
      taskVersion: 2,
    });
    mount(ApprovalModal);

    await state.modalOptions.onOpenChange(true);
    const first = state.modalOptions.onConfirm();
    const second = state.modalOptions.onConfirm();
    resolve();
    await Promise.all([first, second]);

    expect(api.executeHandle).toHaveBeenCalledOnce();
    expect(renderer.validate).toHaveBeenCalledOnce();
  });
});

describe('审批驳回弹窗写入元数据', () => {
  it('在线表单节点走 executeHandle(REJECT) 并提交表单数据', async () => {
    const renderer = onlineFormRenderer();
    state.modalApi.getData.mockReturnValue({
      nodeCode: 'apply',
      onlineForm: renderer,
      taskId: 't1',
      taskVersion: 4,
    });
    const wrapper = mount(ApprovalRejectionModal);

    await state.modalOptions.onOpenChange(true);
    await state.modalOptions.onConfirm();

    expect(api.backProcess).not.toHaveBeenCalled();
    expect(api.executeHandle).toHaveBeenCalledWith(
      expect.objectContaining({
        nodeCode: 'apply',
        skipType: 'REJECT',
        taskId: 't1',
      }),
      expect.objectContaining({ formData: { reason: '事假' } }),
      expect.objectContaining({
        expectedVersion: 4,
        idempotencyKey: expect.stringMatching(/^mud-workflow:reject:t1:/),
      }),
    );
    expect(wrapper.emitted('complete')).toBeTruthy();
  });

  it('业务表单节点走 backProcess 并携带元数据', async () => {
    state.modalApi.getData.mockReturnValue({
      nodeCode: 'apply',
      taskId: 't1',
      taskVersion: 4,
    });
    mount(ApprovalRejectionModal);

    await state.modalOptions.onOpenChange(true);
    await state.modalOptions.onConfirm();

    expect(api.executeHandle).not.toHaveBeenCalled();
    expect(api.backProcess).toHaveBeenCalledWith(
      expect.objectContaining({ nodeCode: 'apply', taskId: 't1' }),
      expect.objectContaining({
        expectedVersion: 4,
        idempotencyKey: expect.stringMatching(/^mud-workflow:reject:t1:/),
      }),
    );
  });
});

describe('发起申请弹窗写入元数据', () => {
  it('从任务详情读取期望版本并随 completeTask 提交', async () => {
    api.getTaskByTaskId.mockResolvedValue({
      buttonList: [],
      taskVersion: 9,
      varList: { base: 1 },
    });
    state.modalApi.getData.mockReturnValue({
      taskId: 't2',
      variables: { extra: 2 },
    });
    const wrapper = mount(ApplyModal);

    await state.modalOptions.onOpenChange(true);
    await state.modalOptions.onConfirm();

    expect(api.completeTask).toHaveBeenCalledWith(
      expect.objectContaining({
        skipType: 'PASS',
        taskId: 't2',
        variables: { base: 1, extra: 2 },
      }),
      expect.objectContaining({
        expectedVersion: 9,
        idempotencyKey: expect.stringMatching(/^mud-workflow:approve:t2:/),
      }),
    );
    expect(state.modalApi.close).toHaveBeenCalledOnce();
    expect(wrapper.emitted('complete')).toBeTruthy();
  });

  it('任务详情缺版本时只携带幂等键', async () => {
    state.modalApi.getData.mockReturnValue({ taskId: 't2' });
    mount(ApplyModal);

    await state.modalOptions.onOpenChange(true);
    await state.modalOptions.onConfirm();

    const meta = api.completeTask.mock.calls[0]?.[1];
    expect(meta).not.toHaveProperty('expectedVersion');
    expect(meta.idempotencyKey).toMatch(/^mud-workflow:approve:t2:/);
  });
});
