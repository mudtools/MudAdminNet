import { mount } from '@vue/test-utils';

import { describe, expect, it, vi } from 'vitest';

import AgentSkillPicker from '../agent-skill-picker.vue';

vi.mock('antdv-next', () => {
  const passthrough = (name: string, props: string[] = []) => ({
    name,
    props,
    setup(_: unknown, { slots }: any) {
      return () => slots.default?.();
    },
  });
  return {
    Checkbox: passthrough('AntCheckbox', ['disabled', 'value']),
    CheckboxGroup: passthrough('AntCheckboxGroup', ['class', 'value']),
    Input: passthrough('AntInput', [
      'allowClear',
      'class',
      'placeholder',
      'value',
    ]),
    Tag: passthrough('AntTag', ['class', 'color']),
    Tooltip: {
      name: 'AntTooltip',
      setup(_: unknown, { slots }: any) {
        return () => [slots.default?.(), slots.title?.()];
      },
    },
  };
});

const cards = [
  {
    value: 'a',
    title: '工具 A',
    subtitle: 'tool_a',
    description: '说明 A',
    notGranted: false,
  },
  { value: 'b', title: '工具 B' },
  { value: 'bad', title: '工具 bad（不可用）', unavailable: true },
];

function mountPicker(props: Record<string, unknown> = {}) {
  return mount(AgentSkillPicker, {
    global: {
      stubs: { 'a-button': { template: '<button><slot /></button>' } },
    },
    props: { cards, max: 10, modelValue: [], ...props },
  });
}

describe('技能选择器', () => {
  it('全选只勾选可用卡片并遵守数量上限', async () => {
    const wrapper = mountPicker({ max: 2, modelValue: ['a'] });

    await wrapper.findAll('button')[0]?.trigger('click');

    expect(wrapper.emitted('update:modelValue')?.[0]).toEqual([['a', 'b']]);
  });

  it('清空会提交空数组', async () => {
    const wrapper = mountPicker({ modelValue: ['a', 'bad'] });

    await wrapper.findAll('button')[1]?.trigger('click');

    expect(wrapper.emitted('update:modelValue')?.[0]).toEqual([[]]);
  });

  it('卡片展示中文名、副标题、未授权标签与说明', () => {
    const wrapper = mountPicker({
      cards: [
        ...cards,
        {
          value: 'denied',
          title: '未授权工具',
          description: '需要授权',
          notGranted: true,
        },
      ],
    });
    const text = wrapper.text();

    expect(text).toContain('工具 A');
    expect(text).toContain('tool_a');
    expect(text).toContain('说明 A');
    expect(text).toContain('未授权');
    expect(text).toContain('未授权：普通用户运行期不可见');
  });
});
