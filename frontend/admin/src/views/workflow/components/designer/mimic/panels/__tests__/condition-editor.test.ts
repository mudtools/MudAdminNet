import { mount } from '@vue/test-utils';
import { defineComponent, h } from 'vue';

import {
  deriveFieldDescriptor,
  serializeConditionAst,
} from '@mud/workflow/core';
import { describe, expect, it, vi } from 'vitest';

import ConditionEditor from '../ConditionEditor.vue';

vi.mock('@mud/workflow/views/start', () => ({
  DictSelect: defineComponent({
    name: 'DictSelectStub',
    setup: () => () => h('div'),
  }),
  HandlerSelect: defineComponent({
    name: 'HandlerSelectStub',
    setup: () => () => h('div'),
  }),
  RemoteSelect: defineComponent({
    name: 'RemoteSelectStub',
    setup: () => () => h('div'),
  }),
}));

vi.mock('antdv-next', () => {
  const props = {
    disabled: Boolean,
    options: { type: Array, default: () => [] },
    value: { default: undefined },
  };
  const plain = (name: string, tag: string) =>
    defineComponent({
      name,
      props,
      emits: ['change', 'update:value', 'update:modelValue'],
      setup(_, { slots }) {
        return () => h(tag, {}, slots.default?.());
      },
    });
  // 文本类控件需要把 DOM 输入映射回组件事件，否则测试无法驱动双向绑定。
  const textual = (name: string, tag: string) =>
    defineComponent({
      name,
      props,
      emits: ['change', 'update:value', 'update:modelValue'],
      setup(props, { emit }) {
        return () =>
          h(tag, {
            value: props.value as any,
            onInput: (event: Event) =>
              emit('update:value', (event.target as HTMLInputElement).value),
          });
      },
    });
  return {
    Button: plain('AntButtonStub', 'span'),
    DatePicker: plain('AntDatePickerStub', 'div'),
    DateRangePicker: plain('AntDateRangePickerStub', 'div'),
    Input: textual('AntInputStub', 'input'),
    InputNumber: textual('AntInputNumberStub', 'input'),
    Select: plain('AntSelectStub', 'div'),
    Switch: plain('AntSwitchStub', 'div'),
    TextArea: textual('AntTextAreaStub', 'textarea'),
  };
});

const amount = deriveFieldDescriptor({
  field: 'amount',
  path: 'amount',
  title: '金额',
  type: 'inputNumber',
});
const days = deriveFieldDescriptor({
  field: 'days',
  path: 'days',
  title: '请假天数',
  type: 'inputNumber',
});

const SERIALIZED = serializeConditionAst({
  field: 'formData.amount',
  op: 'compare',
  operator: 'gt',
  value: 1,
});

function mountEditor(modelValue: string) {
  return mount(ConditionEditor, {
    props: { fieldDescriptors: [], modelValue },
  });
}

function selects(view: ReturnType<typeof mountEditor>) {
  return view.findAllComponents({ name: 'AntSelectStub' });
}

function selectAt(view: ReturnType<typeof mountEditor>, index: number) {
  const select = selects(view)[index];
  if (!select) throw new Error(`缺少第 ${index} 个下拉框`);
  return select;
}

function buttonByText(view: ReturnType<typeof mountEditor>, text: string) {
  const button = view
    .findAllComponents({ name: 'AntButtonStub' })
    .find((item) => item.text().includes(text));
  if (!button) throw new Error(`找不到「${text}」按钮`);
  return button;
}

function inputAt(view: ReturnType<typeof mountEditor>, index: number) {
  const input = view.findAll('input')[index];
  if (!input) throw new Error(`缺少第 ${index} 个输入框`);
  return input;
}

function parseEnvelope(raw: string) {
  if (!raw) throw new Error('未产生条件序列化输出');
  const body = raw.slice('condition-v1@@'.length);
  return JSON.parse(body) as {
    children?: unknown[];
    op: string;
  };
}

describe('ConditionEditor', () => {
  it('条件类型收敛为普通/高级两项', () => {
    const view = mountEditor('');
    expect(selectAt(view, 0).props('options')).toHaveLength(2);
  });

  it('空条件展示兜底提示，不再以下拉项表达', () => {
    const view = mountEditor('');
    expect(view.text()).toContain('不设置条件即作为「其他情况」兜底');
  });

  it('清空字段提交空串，保留「其他情况」语义', async () => {
    const view = mountEditor(SERIALIZED);
    // 单行时第二个下拉框为字段选择
    await selectAt(view, 1).vm.$emit('change', '');
    expect(view.emitted('update:modelValue')?.at(-1)).toEqual(['']);
  });

  it('可切换到高级表达式编辑', async () => {
    const view = mountEditor('');
    await selectAt(view, 0).vm.$emit('change', 'advanced');
    expect(view.find('textarea').exists()).toBe(true);
  });

  it('支持添加多个条件并按「且」序列化组合 AST', async () => {
    const view = mount(ConditionEditor, {
      props: { fieldDescriptors: [amount, days], modelValue: '' },
    });
    await buttonByText(view, '添加条件').trigger('click');

    // 顺序：模式、条件关系、第 1 行字段/运算符、第 2 行字段/运算符
    await selectAt(view, 2).vm.$emit('change', 'formData.amount');
    await selectAt(view, 4).vm.$emit('change', 'formData.days');

    await inputAt(view, 0).setValue('1');
    await inputAt(view, 1).setValue('2');

    const raw = view.emitted('update:modelValue')?.at(-1)?.[0] as string;
    const ast = parseEnvelope(raw);
    expect(ast.op).toBe('all');
    expect(ast.children).toHaveLength(2);
  });

  it('可切换为「或」关系并反映到序列化结果', async () => {
    const view = mount(ConditionEditor, {
      props: { fieldDescriptors: [amount, days], modelValue: '' },
    });
    await buttonByText(view, '添加条件').trigger('click');
    const join = selectAt(view, 1);
    await join.vm.$emit('update:value', 'any');
    await join.vm.$emit('change', 'any');

    await selectAt(view, 2).vm.$emit('change', 'formData.amount');
    await selectAt(view, 4).vm.$emit('change', 'formData.days');
    await inputAt(view, 0).setValue('1');
    await inputAt(view, 1).setValue('2');

    const raw = view.emitted('update:modelValue')?.at(-1)?.[0] as string;
    expect(parseEnvelope(raw).op).toBe('any');
  });

  it('加载既有组合条件时进入可视化并按「或」还原', () => {
    const raw = serializeConditionAst({
      children: [
        {
          field: 'formData.amount',
          op: 'compare',
          operator: 'gt',
          value: 1,
        },
        {
          field: 'formData.days',
          op: 'compare',
          operator: 'lt',
          value: 3,
        },
      ],
      op: 'any',
    });
    const view = mount(ConditionEditor, {
      props: { fieldDescriptors: [amount, days], modelValue: raw },
    });
    // 模式 + 条件关系 + 两行（字段/运算符各一）= 6 个下拉框
    expect(selects(view)).toHaveLength(6);
    expect(view.find('textarea').exists()).toBe(false);
  });
});
