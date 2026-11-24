import { mount } from '@vue/test-utils';

import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

import NodePalette from '../NodePalette.vue';

function createStorage() {
  const map = new Map<string, string>();
  return {
    getItem: (key: string) => map.get(key) ?? null,
    removeItem: (key: string) => map.delete(key),
    setItem: (key: string, value: string) => map.set(key, value),
  };
}

describe('NodePalette', () => {
  beforeEach(() => {
    vi.stubGlobal('localStorage', createStorage());
  });

  afterEach(() => {
    vi.unstubAllGlobals();
  });

  it('按人工/分支/自动化分组并启用 P2 节点', () => {
    const wrapper = mount(NodePalette);
    expect(wrapper.text()).toContain('人工节点');
    expect(wrapper.text()).toContain('分支节点');
    expect(wrapper.text()).toContain('自动化');
    const cc = wrapper
      .findAll('button')
      .find((button) => button.text().includes('抄送人'));
    expect(cc?.attributes('disabled')).toBeUndefined();
  });

  it('点击抄送人触发 cc 选择', async () => {
    const wrapper = mount(NodePalette);
    const cc = wrapper
      .findAll('button')
      .find((button) => button.text().includes('抄送人'));
    if (!cc) throw new Error('未找到抄送人节点');
    await cc.trigger('click');
    expect(wrapper.emitted('select')).toEqual([['cc']]);
  });

  it('点击可用节点触发 select 并关闭', async () => {
    const wrapper = mount(NodePalette);
    const approval = wrapper
      .findAll('button')
      .find((button) => button.text().includes('审批人'));
    if (!approval) throw new Error('未找到审批人节点');
    await approval.trigger('click');
    expect(wrapper.emitted('select')).toEqual([['approval']]);
    expect(wrapper.emitted('close')).toHaveLength(1);
  });

  it('规则集节点可插入并带提示', async () => {
    const wrapper = mount(NodePalette);
    const item = wrapper
      .findAll('button')
      .find((button) => button.text().includes('规则集'));
    if (!item) throw new Error('未找到规则集节点');
    expect(item.text()).toContain('无命中走 else');
    await item.trigger('click');
    expect(wrapper.emitted('select')).toEqual([['decision']]);
  });

  it('搜索只保留匹配项', async () => {
    const wrapper = mount(NodePalette);
    await wrapper.get('input').setValue('并行');
    const labels = wrapper.text();
    expect(labels).toContain('并行分支');
    expect(labels).not.toContain('审批人');
  });

  it('键盘回车选择第一个可用节点', async () => {
    const wrapper = mount(NodePalette);
    await wrapper.trigger('keydown', { key: 'Enter' });
    expect(wrapper.emitted('select')).toEqual([['approval']]);
  });
});
