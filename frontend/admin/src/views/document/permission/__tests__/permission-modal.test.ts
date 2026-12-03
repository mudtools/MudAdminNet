import { flushPromises, mount } from '@vue/test-utils';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import PermissionModal from '../permission-modal.vue';

const mocks = vi.hoisted(() => ({
  documentPermissions: vi.fn(),
  documentSetPermissions: vi.fn(),
  getDeptTree: vi.fn(),
  modalApi: {
    close: vi.fn(),
    getData: vi.fn(),
    lock: vi.fn(),
    modalLoading: vi.fn(),
    open: vi.fn(),
    setData: vi.fn(),
  },
  modalOptions: null as any,
  roleOptionSelect: vi.fn(),
  userList: vi.fn(),
}));

vi.mock('@/api/document', () => ({
  documentPermissions: mocks.documentPermissions,
  documentSetPermissions: mocks.documentSetPermissions,
}));
vi.mock('@/api/system/role', () => ({
  roleOptionSelect: mocks.roleOptionSelect,
}));
vi.mock('@/api/system/user', () => ({
  getDeptTree: mocks.getDeptTree,
  userList: mocks.userList,
}));
vi.mock('@/components', () => ({
  useVbenModal: (options: any) => {
    mocks.modalOptions = options;
    return [
      {
        name: 'BasicModal',
        props: ['confirmDisabled', 'title', 'width'],
        setup(_: unknown, { slots }: any) {
          return () => slots.default?.();
        },
      },
      mocks.modalApi,
    ];
  },
}));
vi.mock('@/components/access', () => ({
  useAccess: () => ({ hasAccessByCodes: () => true }),
}));
vi.mock('@/views/document/shared', () => ({
  errorMessage: (error: unknown, fallback: string) =>
    error instanceof Error ? error.message : fallback,
}));
vi.mock('antdv-next', async () => {
  const { h } = await import('vue');
  return {
    Alert: {
      props: ['message'],
      setup: (props: any) => () => h('div', props.message),
    },
    Button: {
      props: ['danger', 'dashed', 'type'],
      emits: ['click'],
      setup(_: unknown, { emit, slots }: any) {
        return () =>
          h('button', { onClick: () => emit('click') }, slots.default?.());
      },
    },
    Checkbox: {
      props: ['checked'],
      emits: ['update:checked'],
      setup(_: unknown, { slots }: any) {
        return () => h('label', slots.default?.());
      },
    },
    Empty: {
      setup:
        (_: unknown, { slots }: any) =>
        () =>
          h('div', slots.default?.()),
    },
    message: { error: vi.fn(), success: vi.fn() },
    Select: {
      props: ['options', 'value'],
      emits: ['search', 'update:value'],
      setup: () => () => h('div'),
    },
    Spin: {
      setup:
        (_: unknown, { slots }: any) =>
        () =>
          h('div', slots.default?.()),
    },
  };
});

const document = {
  id: '9007199254740993',
  name: '测试文档',
  version: 7,
} as any;

beforeEach(() => {
  vi.clearAllMocks();
  mocks.modalOptions = null;
  mocks.modalApi.getData.mockReturnValue({ document });
  mocks.documentPermissions.mockResolvedValue([
    {
      canDelete: false,
      canDownload: true,
      canEdit: false,
      canShare: true,
      canView: true,
      subjectId: 'user-1',
      subjectType: 'User',
    },
  ]);
  mocks.documentSetPermissions.mockResolvedValue(undefined);
  mocks.getDeptTree.mockResolvedValue([]);
  mocks.roleOptionSelect.mockResolvedValue([]);
  mocks.userList.mockResolvedValue({ rows: [], total: 0 });
});

describe('文档权限弹窗', () => {
  it('保存时提交完整 ACL 与文档版本号', async () => {
    const wrapper = mount(PermissionModal);
    await mocks.modalOptions.onOpenChange(true);
    await flushPromises();

    await mocks.modalOptions.onConfirm();
    await flushPromises();

    expect(mocks.documentSetPermissions).toHaveBeenCalledWith(
      '9007199254740993',
      {
        permissions: [
          {
            canDelete: false,
            canDownload: true,
            canEdit: false,
            canShare: true,
            canView: true,
            subjectId: 'user-1',
            subjectType: 'User',
          },
        ],
        version: 7,
      },
    );
    expect(wrapper.emitted('reload')).toHaveLength(1);
    expect(mocks.modalApi.close).toHaveBeenCalledTimes(1);
  });
});
