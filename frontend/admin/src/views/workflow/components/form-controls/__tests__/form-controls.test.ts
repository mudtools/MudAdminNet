import type { SelectorGroup, SelectorSource } from '@mud/selectors';

import type { Component } from 'vue';

import { flushPromises, shallowMount } from '@vue/test-utils';

import { clearSelectorCache } from '@mud/selectors';
import {
  DictSelect,
  HandlerSelect,
  RemoteSelect,
  workflowFormRuntimeKey,
} from '@mud/workflow/views/start';
import { beforeEach, describe, expect, it, vi } from 'vitest';

vi.mock('@mud/ui/business/selector', () => ({
  SelectorField: {
    name: 'SelectorField',
    props: ['disabled', 'mode', 'modelValue', 'placeholder', 'source', 'title'],
    emits: ['update:modelValue'],
    setup: () => () => null,
  },
}));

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
  handlerResult: vi.fn(async () => ({
    groups: [
      { key: '1', label: '总部', children: [{ key: '2', label: '研发' }] },
    ],
    rows: [{ storageId: '2', handlerCode: 'zhangsan', handlerName: '张三' }],
    total: 1,
  })),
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

/** antdv-next 在浅渲染下以桩存在，仍可读取 props/触发事件 */
const select = { name: 'ASelect' };

/** 办理人数据源固定提供 groups/available，测试里收敛成必选便于直接调用。 */
type HandlerSource = SelectorSource & {
  available(): boolean;
  groups(): Promise<SelectorGroup[]>;
};

beforeEach(() => {
  clearSelectorCache();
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
  handlerResult.mockResolvedValue({
    groups: [
      { key: '1', label: '总部', children: [{ key: '2', label: '研发' }] },
    ],
    rows: [{ storageId: '2', handlerCode: 'zhangsan', handlerName: '张三' }],
    total: 1,
  });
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
  it('透传触发器属性并暴露办理人数据源', async () => {
    const wrapper = mountControlWithApi(HandlerSelect, {
      props: { handlerType: '用户', modelValue: '2', title: '办理人' },
    });
    await flushPromises();

    const field = wrapper.findComponent({ name: 'SelectorField' });
    expect(field.exists()).toBe(true);
    expect(field.props('mode')).toBe('single');
    expect(field.props('modelValue')).toBe('2');
    expect(field.props('title')).toBe('办理人');

    const source = field.props('source') as SelectorSource;
    expect(source.id).toBe('workflow-handler:用户');
    expect(source.available?.()).toBe(true);
    expect(source.capabilities).toEqual({ group: true, resolve: true });
  });

  it('按关键字检索时透传类型与分页参数', async () => {
    const wrapper = mountControlWithApi(HandlerSelect, {
      props: { handlerType: '部门', modelValue: undefined },
    });
    await flushPromises();
    handlerResult.mockClear();

    const source = wrapper
      .findComponent({ name: 'SelectorField' })
      .props('source') as HandlerSource;
    const page = await source.search({
      keyword: '研发',
      pageNum: 2,
      pageSize: 10,
    });

    expect(handlerResult).toHaveBeenCalledWith({
      groupId: undefined,
      handlerName: '研发',
      handlerType: '部门',
      pageNum: 2,
      pageSize: 10,
    });
    expect(page.total).toBe(1);
    expect(page.rows[0]).toMatchObject({ key: '2', label: '张三' });
  });

  it('分组树只拉取一次并缓存', async () => {
    const wrapper = mountControlWithApi(HandlerSelect, {
      props: { handlerType: '用户' },
    });
    await flushPromises();
    handlerResult.mockClear();

    const source = wrapper
      .findComponent({ name: 'SelectorField' })
      .props('source') as HandlerSource;
    const groups = await source.groups();
    expect(groups).toEqual([
      { key: '1', label: '总部', children: [{ key: '2', label: '研发' }] },
    ]);
    await source.groups();
    expect(handlerResult).toHaveBeenCalledTimes(1);
    expect(handlerResult).toHaveBeenCalledWith({
      handlerType: '用户',
      pageNum: 1,
      pageSize: 1,
    });
  });

  it('已选值不在结果页时按 key 水合名称', async () => {
    const wrapper = mountControlWithApi(HandlerSelect, {
      props: { handlerType: '部门', modelValue: 'dept:9' },
    });
    await flushPromises();
    handlerFeedback.mockClear();

    const source = wrapper
      .findComponent({ name: 'SelectorField' })
      .props('source') as HandlerSource;
    const items = await source.resolve(['dept:9']);
    expect(handlerFeedback).toHaveBeenCalledWith(['dept:9']);
    expect(items[0]).toMatchObject({ key: 'dept:9', label: '回显dept:9' });
  });

  it('选择后向表单回传值', async () => {
    const wrapper = mountControlWithApi(HandlerSelect, {
      props: { multiple: true, modelValue: [] },
    });
    await flushPromises();

    const field = wrapper.findComponent({ name: 'SelectorField' });
    expect(field.props('mode')).toBe('multiple');
    await field.vm.$emit('update:modelValue', ['1', '2']);
    expect(wrapper.emitted('update:modelValue')?.[0]).toEqual([['1', '2']]);
  });

  it('无可用接口时声明数据源不可用（退化为 ID 输入）', async () => {
    const wrapper = shallowMount(HandlerSelect, {
      props: { handlerType: '用户' },
    });
    await flushPromises();

    const source = wrapper
      .findComponent({ name: 'SelectorField' })
      .props('source') as HandlerSource;
    expect(source.available?.()).toBe(false);
    const page = await source.search({
      keyword: '张',
      pageNum: 1,
      pageSize: 20,
    });
    expect(page).toEqual({ rows: [], total: 0 });
    expect(handlerResult).not.toHaveBeenCalled();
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
