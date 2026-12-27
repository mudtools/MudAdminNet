import { mount } from '@vue/test-utils';

import { CLIENT_PLATFORM_OPTIONS } from '@/utils/client-platform';
import { DictEnum } from '@mud/foundation';
import { beforeEach, describe, expect, it, vi } from 'vitest';

import OperlogSearchForm from '../operlog-search.vue';

const state = vi.hoisted(() => ({
  props: null as any,
}));

vi.mock('@/components/table', async () => {
  const { defineComponent, h } = await import('vue');
  return {
    SearchForm: defineComponent({
      name: 'SearchFormStub',
      props: ['fields', 'keyword'],
      emits: ['reset', 'submit'],
      setup(props, { emit, expose, slots }) {
        state.props = props;
        expose({
          getValues: () => ({ status: 1 }),
          resetFields: () => undefined,
        });
        return () =>
          h('div', { class: 'search-form' }, [
            slots.toolbar?.(),
            h('button', {
              class: 'stub-submit',
              onClick: () => emit('submit', { status: 1 }),
              type: 'button',
            }),
            h('button', {
              class: 'stub-reset',
              onClick: () => emit('reset'),
              type: 'button',
            }),
          ]);
      },
    }),
  };
});

beforeEach(() => {
  state.props = null;
});

function fieldByName(name: string) {
  return (state.props?.fields ?? []).find((field: any) => field.name === name);
}

describe('操作日志搜索表单', () => {
  it('声明 7 个高级筛选字段且不重复设置操作人/IP 独立筛选', () => {
    mount(OperlogSearchForm);
    const names = state.props.fields.map((field: any) => field.name);
    expect(names).toEqual([
      'action',
      'traceId',
      'businessType',
      'status',
      'clientKey',
      'deviceType',
      'operTime',
    ]);
    expect(names).not.toContain('operName');
    expect(names).not.toContain('operIp');
  });

  it('字段绑定字典与平台选项，时间区间统一为 operTime 并转换 half-open dayRange', () => {
    mount(OperlogSearchForm);

    expect(fieldByName('action').placeholder).toBe(
      'pages.monitor.operlog.actionPlaceholder',
    );
    expect(fieldByName('traceId').label).toBe('pages.monitor.operlog.traceId');
    expect(fieldByName('businessType')).toMatchObject({
      dict: DictEnum.SYS_OPER_TYPE,
      type: 'select',
    });
    expect(fieldByName('status')).toMatchObject({
      dict: DictEnum.SYS_COMMON_STATUS,
      type: 'select',
    });
    expect(fieldByName('clientKey')).toMatchObject({
      options: CLIENT_PLATFORM_OPTIONS,
      type: 'select',
    });
    expect(fieldByName('deviceType')).toMatchObject({
      dict: DictEnum.SYS_DEVICE_TYPE,
      type: 'select',
    });
    expect(fieldByName('operTime')).toMatchObject({
      transform: 'dayRange',
      type: 'dateRange',
    });
  });

  it('关键词占位明确覆盖范围与最少字符要求', () => {
    mount(OperlogSearchForm);
    expect(state.props.keyword).toEqual({
      placeholder: 'pages.monitor.operlog.keywordPlaceholder',
    });
  });

  it('向上转发 submit/reset 并暴露取值与重置方法', async () => {
    const wrapper = mount(OperlogSearchForm);

    await wrapper.find('.stub-submit').trigger('click');
    expect(wrapper.emitted('submit')).toEqual([[{ status: 1 }]]);

    await wrapper.find('.stub-reset').trigger('click');
    expect(wrapper.emitted('reset')).toHaveLength(1);

    expect((wrapper.vm as any).getValues()).toEqual({ status: 1 });
    expect(() => (wrapper.vm as any).resetFields()).not.toThrow();
  });
});
