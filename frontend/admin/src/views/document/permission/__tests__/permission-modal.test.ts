import { flushPromises, mount } from '@vue/test-utils';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import PermissionModal from '../permission-modal.vue';

const state = vi.hoisted(() => ({
  caught: null as null | { message?: string },
  modalOptions: null as any,
  modalApi: {
    close: vi.fn(),
    getData: vi.fn(),
    lock: vi.fn(),
  },
  messageError: vi.fn(),
  messageSuccess: vi.fn(),
}));

const api = vi.hoisted(() => ({
  documentGrants: vi.fn(),
  documentSaveGrants: vi.fn(),
}));

vi.mock('@/api/document', () => ({
  documentGrants: api.documentGrants,
  documentSaveGrants: api.documentSaveGrants,
}));
vi.mock('@/components/access', () => ({
  useAccess: () => ({ hasAccessByCodes: () => true }),
}));
vi.mock('@/views/document/shared', () => ({
  errorMessage: (caught: any, fallback: string) => caught?.message ?? fallback,
}));
vi.mock('@/components', async () => {
  const { h } = await import('vue');
  const BasicModal = {
    name: 'BasicModal',
    props: ['title'],
    setup(_: unknown, { slots }: any) {
      return () => h('div', slots.default?.());
    },
  };
  return {
    useVbenModal: (options: any) => {
      state.modalOptions = options;
      return [BasicModal, state.modalApi];
    },
  };
});
vi.mock('@/components/resource-grant', async () => {
  const { defineComponent, h } = await import('vue');
  const ResourceGrantEditor = defineComponent({
    name: 'ResourceGrantEditor',
    props: ['descriptor', 'config', 'error', 'loading', 'readonly'],
    setup(_: unknown, { expose }: any) {
      expose({
        getItems: () => [{ actions: '5', subjectId: '300', subjectType: 4 }],
        validate: () => null,
      });
      return () => h('div', { class: 'grant-editor' });
    },
  });
  return { ResourceGrantEditor };
});
vi.mock('@/hooks/use-resource-grant-schema', () => ({
  useResourceGrantSchema: vi.fn(() => ({
    error: { value: '' },
    load: vi.fn(),
    loading: { value: false },
    schema: { value: null },
  })),
}));
vi.mock('antdv-next', async () => {
  const { h } = await import('vue');
  return {
    message: { error: state.messageError, success: state.messageSuccess },
    // 组件内还引用了这些 UI 原子，统一透传
    Alert: { name: 'Alert', setup: () => () => h('div') },
    Button: { name: 'Button', setup: () => () => h('div') },
    Checkbox: { name: 'Checkbox', setup: () => () => h('div') },
    Empty: { name: 'Empty', setup: () => () => h('div') },
    Select: { name: 'Select', setup: () => () => h('div') },
    Spin: { name: 'Spin', setup: () => () => h('div') },
    Tag: { name: 'Tag', setup: () => () => h('div') },
  };
});
vi.mock('@/api/system/role', () => ({
  roleOptionSelect: vi.fn().mockResolvedValue([]),
}));
vi.mock('@/api/system/user', () => ({
  getDeptTree: vi.fn().mockResolvedValue([]),
  userList: vi.fn().mockResolvedValue({ rows: [], total: 0 }),
}));

beforeEach(() => {
  vi.clearAllMocks();
  state.modalApi.getData.mockReturnValue({
    document: { id: '9007199254740993', name: '方案.docx' },
  });
  api.documentGrants.mockResolvedValue({
    inherited: [],
    items: [],
    resourceId: '9007199254740993',
    resourceType: 'document',
    version: 7,
  });
  api.documentSaveGrants.mockResolvedValue('9007199254740993');
});

describe('文档授权弹窗', () => {
  it('按文档版本保存统一授权项', async () => {
    mount(PermissionModal);
    await state.modalOptions.onOpenChange(true);
    await flushPromises();

    expect(api.documentGrants).toHaveBeenCalledWith('9007199254740993');

    await state.modalOptions.onConfirm();
    await flushPromises();

    expect(api.documentSaveGrants).toHaveBeenCalledWith('9007199254740993', {
      items: [{ actions: '5', subjectId: '300', subjectType: 4 }],
      version: 7,
    });
    expect(state.modalApi.close).toHaveBeenCalledOnce();
  });
});
