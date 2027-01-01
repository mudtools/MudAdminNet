import { flushPromises, mount } from '@vue/test-utils';
import { defineComponent, h } from 'vue';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import ToolBatchGrantModal from '../tool-batch-grant-modal.vue';
import {
  installWindowStubs,
  messageSpies,
  windowModalConfirm,
} from './tool-test-kit';

const api = vi.hoisted(() => ({
  applyAiToolGrantDeltas: vi.fn(),
  getAiToolList: vi.fn(),
  getAiToolRoleOptions: vi.fn(),
  saveAiToolGrant: vi.fn(),
}));

vi.mock('@/api/ai/tool', () => api);

vi.mock('antdv-next', async () => {
  const { createAntdvStubs } = await import('./tool-test-kit');
  return createAntdvStubs();
});

const roleStubState = vi.hoisted(() => ({ reload: vi.fn() }));

vi.mock('../role-multi-select.vue', () => ({
  default: defineComponent({
    name: 'ToolRoleMultiSelect',
    props: ['disabled', 'modelValue', 'placeholder'],
    emits: ['update:modelValue'],
    setup(_: unknown, { expose }: any) {
      expose({ reload: roleStubState.reload });
      return () => h('div', { class: 'role-multi-select-stub' });
    },
  }),
}));

function mountModal(
  props: Partial<{
    action: 'add' | 'remove';
    open: boolean;
    toolKeys: string[];
  }> = {},
) {
  return mount(ToolBatchGrantModal, {
    props: {
      action: 'add',
      open: true,
      toolKeys: ['business:a', 'business:b'],
      ...props,
    },
  });
}

beforeEach(() => {
  vi.clearAllMocks();
  installWindowStubs();
  api.applyAiToolGrantDeltas.mockResolvedValue({
    addedCount: 4,
    changedToolCount: 2,
    removedCount: 0,
  });
});

describe('批量授权弹窗', () => {
  it('未选择角色时不允许提交并提示选择角色', async () => {
    const wrapper = mountModal();
    await flushPromises();

    expect(wrapper.text()).toContain('批量添加到角色');
    expect(wrapper.text()).toContain('2 个工具');

    await wrapper.find('[data-modal-action="ok"]').trigger('click');
    await flushPromises();
    expect(messageSpies.warning).toHaveBeenCalledWith('请至少选择一个角色');
    expect(windowModalConfirm).not.toHaveBeenCalled();
    expect(api.applyAiToolGrantDeltas).not.toHaveBeenCalled();
  });

  it('添加到角色提交差集增量为各工具追加目标角色', async () => {
    const wrapper = mountModal();
    await flushPromises();

    wrapper
      .findComponent({ name: 'ToolRoleMultiSelect' })
      .vm.$emit('update:modelValue', ['5', '6']);
    await flushPromises();
    await wrapper.find('[data-modal-action="ok"]').trigger('click');
    await flushPromises();

    expect(windowModalConfirm).toHaveBeenCalledTimes(1);
    const confirmOptions = windowModalConfirm.mock.calls[0]?.[0];
    expect(confirmOptions.content).toBe(
      '将为 2 个工具新增 2 个角色的授权，确认提交？',
    );
    confirmOptions.onOk();
    await flushPromises();

    expect(api.applyAiToolGrantDeltas).toHaveBeenCalledWith([
      { addRoleIds: ['5', '6'], toolKey: 'business:a' },
      { addRoleIds: ['5', '6'], toolKey: 'business:b' },
    ]);
    expect(messageSpies.success).toHaveBeenCalledWith(
      '批量授权已保存：新增 4 项授权，移除 0 项授权',
    );
    expect(wrapper.emitted('submitted')?.[0]).toEqual([
      { addedCount: 4, changedToolCount: 2, removedCount: 0 },
    ]);
    expect(wrapper.emitted('update:open')).toEqual([[false]]);
  });

  it('从角色移除提交差集移除项，重新打开时清空已选角色', async () => {
    api.applyAiToolGrantDeltas.mockResolvedValueOnce({
      addedCount: 0,
      changedToolCount: 2,
      removedCount: 2,
    });
    const wrapper = mountModal({
      action: 'remove',
      toolKeys: ['business:a', 'business:b'],
    });
    await flushPromises();

    expect(wrapper.text()).toContain('批量从角色移除');
    const roleSelect = wrapper.findComponent({ name: 'ToolRoleMultiSelect' });
    roleSelect.vm.$emit('update:modelValue', ['5']);
    await flushPromises();
    await wrapper.find('[data-modal-action="ok"]').trigger('click');
    await flushPromises();

    const confirmOptions = windowModalConfirm.mock.calls[0]?.[0];
    expect(confirmOptions.content).toBe(
      '将从 2 个工具移除 1 个角色的授权，确认提交？',
    );
    confirmOptions.onOk();
    await flushPromises();
    expect(api.applyAiToolGrantDeltas).toHaveBeenCalledWith([
      { removeRoleIds: ['5'], toolKey: 'business:a' },
      { removeRoleIds: ['5'], toolKey: 'business:b' },
    ]);
    expect(wrapper.emitted('submitted')?.[0]).toEqual([
      { addedCount: 0, changedToolCount: 2, removedCount: 2 },
    ]);

    await wrapper.setProps({ open: false });
    await flushPromises();
    await wrapper.setProps({ open: true });
    await flushPromises();
    expect(
      wrapper
        .findComponent({ name: 'ToolRoleMultiSelect' })
        .props('modelValue'),
    ).toEqual([]);
    expect(roleStubState.reload).toHaveBeenCalledTimes(1);
  });

  it('提交失败时保留弹窗并提示错误', async () => {
    api.applyAiToolGrantDeltas.mockRejectedValueOnce(new Error('批量写入失败'));
    const wrapper = mountModal();
    await flushPromises();

    wrapper
      .findComponent({ name: 'ToolRoleMultiSelect' })
      .vm.$emit('update:modelValue', ['5']);
    await flushPromises();
    await wrapper.find('[data-modal-action="ok"]').trigger('click');
    await flushPromises();
    windowModalConfirm.mock.calls[0]?.[0].onOk();
    await flushPromises();

    expect(messageSpies.error).toHaveBeenCalledWith('批量写入失败');
    expect(wrapper.emitted('submitted')).toBeUndefined();
    expect(wrapper.emitted('update:open')).toBeUndefined();
  });
});
