import type { Component } from 'vue';

import { flushPromises, shallowMount } from '@vue/test-utils';

import {
  DictSelect,
  HandlerSelect,
  RemoteSelect,
  workflowFormRuntimeKey,
} from '@mud/workflow/views/start';
import { beforeEach, describe, expect, it, vi } from 'vitest';

const {
  handlerFeedback,
  handlerResult,
  listDictOptions,
  listOptions,
  listOptionSources,
} = vi.hoisted(() => ({
  handlerFeedback: vi.fn(async (storageIds: string[]) =>
    storageIds.map((storageId) => ({
      storageId,
      handlerCode: storageId,
      handlerName: `回显${storageId}`,
    })),
  ),
  handlerResult: vi.fn(async () => [
    { storageId: '2', handlerCode: 'zhangsan', handlerName: '张三' },
  ]),
  listDictOptions: vi.fn(async (dictType: string) =>
    dictType === 'sys_normal_disable'
      ? [
          { label: '正常', value: '0' },
          { label: '停用', value: '1' },
        ]
      : [],
  ),
  listOptions: vi.fn(async () => [
    { label: '杭州', value: '330100' },
    { label: '宁波', value: '330200' },
  ]),
  listOptionSources: vi.fn(async () => [
    { sourceKey: 'city-list' },
    { sourceKey: 'department-list' },
  ]),
}));

let formApi: Record<string, unknown>;

function mountControlWithApi(
  component: Component,
  options: { props?: Record<string, unknown> } = {},
) {
  return shallowMount(component, {
    ...options,
    global: {
      provide: { [workflowFormRuntimeKey]: formApi },
    },
  });
}

/** 选择器子组件（antdv-next 在浅渲染下以桩存在，仍可读取 props/触发事件） */
const select = { name: 'ASelect' };

beforeEach(() => {
  formApi = {
    listDictOptions,
    listOptions,
    listOptionSources,
    resolveHandlers: handlerFeedback,
    searchHandlers: handlerResult,
  };
  handlerResult.mockReset();
  handlerFeedback.mockReset();
  listDictOptions.mockClear();
  listOptions.mockReset();
  listOptionSources.mockReset();
  handlerResult.mockResolvedValue([
    { storageId: '2', handlerCode: 'zhangsan', handlerName: '张三' },
  ]);
  handlerFeedback.mockImplementation(async (storageIds: string[]) =>
    storageIds.map((storageId) => ({
      storageId,
      handlerCode: storageId,
      handlerName: `回显${storageId}`,
    })),
  );
  listOptions.mockResolvedValue([
    { label: '杭州', value: '330100' },
    { label: '宁波', value: '330200' },
  ]);
  listOptionSources.mockResolvedValue([
    { sourceKey: 'city-list' },
    { sourceKey: 'department-list' },
  ]);
});

describe('人员/部门选择控件', () => {
  it('按办理人类型加载首屏选项并回显已选名称', async () => {
    const wrapper = mountControlWithApi(HandlerSelect, {
      props: { handlerType: '用户', modelValue: '2' },
    });
    await flushPromises();

    expect(handlerResult).toHaveBeenCalledWith(
      expect.objectContaining({ handlerType: '用户', pageNum: 1 }),
    );
    // 首屏结果已包含已选值时不额外回显
    expect(handlerFeedback).not.toHaveBeenCalled();
    expect(wrapper.findComponent(select).props('options')).toEqual([
      { label: '张三', value: '2' },
    ]);
  });

  it('已选值不在当前结果页时走办理人回显接口合并选项', async () => {
    const wrapper = mountControlWithApi(HandlerSelect, {
      props: { handlerType: '部门', modelValue: 'dept:9' },
    });
    await flushPromises();

    expect(handlerFeedback).toHaveBeenCalledWith(['dept:9']);
    expect(wrapper.findComponent(select).props('options')).toContainEqual({
      label: '回显dept:9',
      value: 'dept:9',
    });
  });

  it('搜索输入防抖后再发起远程检索', async () => {
    vi.useFakeTimers();
    try {
      const wrapper = mountControlWithApi(HandlerSelect, {
        props: { modelValue: undefined },
      });
      await flushPromises();
      handlerResult.mockClear();

      wrapper.findComponent(select).vm.$emit('search', '张');
      expect(handlerResult).not.toHaveBeenCalled();

      vi.advanceTimersByTime(300);
      await flushPromises();
      expect(handlerResult).toHaveBeenCalledWith(
        expect.objectContaining({ handlerName: '张' }),
      );
    } finally {
      vi.useRealTimers();
    }
  });

  it('选择后向表单回传值', async () => {
    const wrapper = mountControlWithApi(HandlerSelect, {
      props: { multiple: true, modelValue: [] },
    });
    await flushPromises();

    wrapper.findComponent(select).vm.$emit('update:value', ['1', '2']);
    expect(wrapper.emitted('update:modelValue')?.[0]).toEqual([['1', '2']]);
  });
});

describe('字典选择控件', () => {
  it('按字典类型映射选项并回传字典值', async () => {
    const wrapper = mountControlWithApi(DictSelect, {
      props: { dictType: 'sys_normal_disable', modelValue: '0' },
    });
    await flushPromises();

    expect(wrapper.findComponent(select).props('options')).toEqual([
      { label: '正常', value: '0' },
      { label: '停用', value: '1' },
    ]);

    wrapper.findComponent(select).vm.$emit('update:value', '1');
    expect(wrapper.emitted('update:modelValue')?.[0]).toEqual(['1']);
  });

  it('未配置字典类型时给出占位提示', async () => {
    const wrapper = mountControlWithApi(DictSelect, {
      props: { dictType: '' },
    });
    await flushPromises();

    expect(wrapper.findComponent(select).props('placeholder')).toBe(
      '未配置字典类型',
    );
  });
});

describe('远程选择控件', () => {
  it('按 sourceKey 拉取选项并回传字符串值', async () => {
    const wrapper = mountControlWithApi(RemoteSelect, {
      props: { sourceKey: 'city-list', modelValue: '330100' },
    });
    await flushPromises();

    expect(listOptions).toHaveBeenCalledWith('city-list');
    expect(wrapper.findComponent(select).props('options')).toEqual([
      { label: '杭州', value: '330100' },
      { label: '宁波', value: '330200' },
    ]);

    wrapper.findComponent(select).vm.$emit('update:value', '330200');
    expect(wrapper.emitted('update:modelValue')?.[0]).toEqual(['330200']);
  });

  it('非法或未登记的 sourceKey 不发起请求并给出占位提示', async () => {
    const wrapper = mountControlWithApi(RemoteSelect, {
      props: { sourceKey: 'https://evil.example/a' },
    });
    await flushPromises();

    expect(listOptions).not.toHaveBeenCalled();
    expect(wrapper.findComponent(select).props('placeholder')).toBe(
      '未配置数据源',
    );

    await wrapper.setProps({ sourceKey: 'unknown-source' });
    await flushPromises();
    expect(listOptions).not.toHaveBeenCalled();
    expect(wrapper.findComponent(select).props('loading')).toBe(false);
  });

  it('切换 sourceKey 时立即清空旧选项并忽略旧请求', async () => {
    let resolveOld!: (rows: { label: string; value: string }[]) => void;
    const oldRequest = new Promise<{ label: string; value: string }[]>(
      (resolve) => {
        resolveOld = resolve;
      },
    );
    let resolveNew!: (rows: { label: string; value: string }[]) => void;
    const newRequest = new Promise<{ label: string; value: string }[]>(
      (resolve) => {
        resolveNew = resolve;
      },
    );
    listOptions.mockReturnValueOnce(oldRequest).mockReturnValueOnce(newRequest);
    const wrapper = mountControlWithApi(RemoteSelect, {
      props: { sourceKey: 'city-list' },
    });
    await flushPromises();
    await wrapper.setProps({ sourceKey: 'department-list' });
    await flushPromises();

    expect(wrapper.findComponent(select).props('options')).toEqual([]);
    expect(listOptions).toHaveBeenLastCalledWith('department-list');

    resolveNew([{ label: '新数据', value: 'new' }]);
    await flushPromises();
    expect(wrapper.findComponent(select).props('options')).toEqual([
      { label: '新数据', value: 'new' },
    ]);

    resolveOld([{ label: '旧数据', value: 'old' }]);
    await flushPromises();
    expect(wrapper.findComponent(select).props('options')).toEqual([
      { label: '新数据', value: 'new' },
    ]);
    expect(wrapper.findComponent(select).props('loading')).toBe(false);
  });
});
