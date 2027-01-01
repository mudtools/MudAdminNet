import { flushPromises, mount } from '@vue/test-utils';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import ToolRoleMultiSelect from '../role-multi-select.vue';
import { installWindowStubs, messageSpies } from './tool-test-kit';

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

function mountSelect(props: Record<string, unknown> = {}) {
  return mount(ToolRoleMultiSelect, {
    props: { modelValue: [], ...props },
  });
}

beforeEach(() => {
  vi.clearAllMocks();
  installWindowStubs();
  api.getAiToolRoleOptions.mockResolvedValue({
    rows: [
      { code: 'admin', id: '5', name: '管理员' },
      { code: 'ops', id: '6', name: '运营' },
    ],
    total: 3,
  });
});

describe('工具授权角色多选下拉', () => {
  it('首次加载角色分页，滚动到底加载下一页直到无更多', async () => {
    api.getAiToolRoleOptions.mockResolvedValueOnce({
      rows: [
        { code: 'admin', id: '5', name: '管理员' },
        { code: 'ops', id: '6', name: '运营' },
      ],
      total: 3,
    });
    const wrapper = mountSelect({ modelValue: ['5'] });
    await flushPromises();
    await (wrapper.vm as any).reload();
    await flushPromises();

    expect(api.getAiToolRoleOptions).toHaveBeenCalledWith({
      keyword: undefined,
      pageNum: 1,
      pageSize: 20,
    });
    const select = wrapper.findComponent({ name: 'AntSelect' });
    expect(
      (select.props('options') as { label: string }[]).map(
        (item) => item.label,
      ),
    ).toEqual(['管理员', '运营']);

    api.getAiToolRoleOptions.mockResolvedValueOnce({
      rows: [{ code: 'audit', id: '7', name: '审计' }],
      total: 3,
    });
    await (wrapper.vm as any).loadMore();
    await flushPromises();

    expect(api.getAiToolRoleOptions).toHaveBeenLastCalledWith({
      keyword: undefined,
      pageNum: 2,
      pageSize: 20,
    });
    expect(
      (
        wrapper.findComponent({ name: 'AntSelect' }).props('options') as {
          label: string;
        }[]
      ).map((item) => item.label),
    ).toEqual(['管理员', '运营', '审计']);

    await (wrapper.vm as any).loadMore();
    expect(api.getAiToolRoleOptions).toHaveBeenCalledTimes(2);
  });

  it('搜索防抖后按关键字重查，已选角色在结果替换后仍保留名称', async () => {
    const wrapper = mountSelect({ modelValue: ['5'] });
    await flushPromises();
    await (wrapper.vm as any).reload();
    await flushPromises();

    api.getAiToolRoleOptions.mockResolvedValueOnce({
      rows: [{ code: 'ops', id: '6', name: '运营' }],
      total: 1,
    });
    wrapper.findComponent({ name: 'AntSelect' }).vm.$emit('search', '运营');
    expect(api.getAiToolRoleOptions).toHaveBeenCalledTimes(1);
    await new Promise((resolve) => setTimeout(resolve, 300));
    await flushPromises();

    expect(api.getAiToolRoleOptions).toHaveBeenLastCalledWith({
      keyword: '运营',
      pageNum: 1,
      pageSize: 20,
    });
    const options = wrapper
      .findComponent({ name: 'AntSelect' })
      .props('options') as { label: string; value: string }[];
    expect(options).toEqual([
      { label: '运营', value: '6' },
      { label: '管理员', value: '5' },
    ]);
  });

  it('重新打开 reload 重置上次搜索关键字并取消未触发的防抖搜索', async () => {
    const wrapper = mountSelect();
    await flushPromises();
    await (wrapper.vm as any).reload();
    await flushPromises();

    wrapper.findComponent({ name: 'AntSelect' }).vm.$emit('search', '运营');
    await (wrapper.vm as any).reload();
    await flushPromises();
    expect(api.getAiToolRoleOptions).toHaveBeenLastCalledWith({
      keyword: undefined,
      pageNum: 1,
      pageSize: 20,
    });

    await new Promise((resolve) => setTimeout(resolve, 300));
    await flushPromises();
    expect(api.getAiToolRoleOptions).toHaveBeenLastCalledWith({
      keyword: undefined,
      pageNum: 1,
      pageSize: 20,
    });
    expect(api.getAiToolRoleOptions).toHaveBeenCalledTimes(2);
  });

  it('支持写入工具授权明细里的既有角色名称并用于已选标签解析', async () => {
    const wrapper = mountSelect({ modelValue: ['9'] });
    await flushPromises();

    (wrapper.vm as any).rememberGrants([
      { roleId: '9', roleName: '历史角色', state: 'disabled' },
    ]);
    await flushPromises();

    const options = wrapper
      .findComponent({ name: 'AntSelect' })
      .props('options') as { label: string; value: string }[];
    expect(options).toContainEqual({ label: '历史角色', value: '9' });
    expect((wrapper.vm as any).nameOf('9')).toBe('历史角色');
    expect((wrapper.vm as any).nameOf('404')).toBe('#404');
  });

  it('选择变化回传 ID 数组，加载失败时提示错误', async () => {
    const wrapper = mountSelect();
    await flushPromises();

    wrapper
      .findComponent({ name: 'AntSelect' })
      .vm.$emit('update:value', ['5', '6']);
    expect(wrapper.emitted('update:modelValue')).toEqual([[['5', '6']]]);

    api.getAiToolRoleOptions.mockRejectedValueOnce(new Error('角色服务异常'));
    await (wrapper.vm as any).reload();
    await flushPromises();
    expect(messageSpies.error).toHaveBeenCalledWith('角色列表加载失败');
  });
});
