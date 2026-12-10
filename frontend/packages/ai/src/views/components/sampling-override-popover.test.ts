import { mount } from '@vue/test-utils';
import { h } from 'vue';

import { describe, expect, it } from 'vitest';

import SamplingOverridePopover from './sampling-override-popover.vue';

function mountPopover(
  props: Record<string, unknown> = {},
  onApply?: (value: unknown) => void,
) {
  return mount(SamplingOverridePopover, {
    props: {
      ...props,
      onApply: (value: unknown) => onApply?.(value),
    },
    global: {
      stubs: {
        // 浮层内容默认不渲染：测试里强制展开，直接对齐面板交互
        // （组件内部 name 为 APopover，stub 按定义名匹配）
        APopover: {
          setup(_: unknown, { slots }) {
            return () =>
              h('div', { class: 'popover-stub' }, [
                slots.default?.(),
                slots.content?.(),
              ]);
          },
        },
        // 数字输入用原生 input 还原 v-model，避免依赖组件库内部事件时序
        InputNumber: {
          emits: ['update:modelValue'],
          props: ['modelValue'],
          setup(props: { modelValue?: number }, { emit }) {
            return () =>
              h('input', {
                type: 'number',
                value: props.modelValue,
                onInput: (event: Event) =>
                  emit(
                    'update:modelValue',
                    Number((event.target as HTMLInputElement).value),
                  ),
              });
          },
        },
      },
    },
  });
}

describe('SamplingOverridePopover 本轮参数调试', () => {
  it('应用非空草稿并下发覆盖对象', async () => {
    const applied: unknown[] = [];
    const wrapper = mountPopover({}, (value) => applied.push(value));

    const temperature = wrapper.findAll('input')[0];
    await temperature?.setValue('0.7');
    await temperature?.trigger('change');
    const applyButton = wrapper
      .findAll('button')
      .find((node) => node.text().replace(/\s+/g, '').includes('应用'));
    await applyButton?.trigger('click');

    expect(applied).toHaveLength(1);
    expect(applied[0]).toMatchObject({ temperature: 0.7 });
  });

  it('清除下发 null 并重置草稿', async () => {
    const applied: unknown[] = [];
    const wrapper = mountPopover({}, (value) => applied.push(value));

    const clearButton = wrapper
      .findAll('button')
      .find((node) => node.text().replace(/\s+/g, '') === '清除');
    await clearButton?.trigger('click');

    expect(applied).toEqual([null]);
  });

  it('空表单应用视为清除', async () => {
    const applied: unknown[] = [];
    const wrapper = mountPopover({}, (value) => applied.push(value));

    const applyButton = wrapper
      .findAll('button')
      .find((node) => node.text().replace(/\s+/g, '').includes('应用'));
    await applyButton?.trigger('click');

    expect(applied).toEqual([null]);
  });

  it('回显服务端下发的本轮生效参数', () => {
    const wrapper = mountPopover({
      effectiveParameters: { temperature: 0.7, maxOutputTokens: 1024 },
    });

    expect(wrapper.text()).toContain(
      '本轮生效：temperature=0.7 · maxOutputTokens=1024',
    );
  });

  it('生成中禁用入口', () => {
    const wrapper = mountPopover({ disabled: true });

    expect(wrapper.get('button').attributes('disabled')).toBeDefined();
  });
});
