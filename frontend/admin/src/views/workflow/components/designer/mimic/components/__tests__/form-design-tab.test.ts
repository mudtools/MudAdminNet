/* eslint-disable vue/one-component-per-file -- 测试使用多个轻量桩组件 */
import type { FlowDocument } from '@mud/workflow/core';

import { flushPromises, mount } from '@vue/test-utils';
import { nextTick, ref } from 'vue';

import { flowFormCategoryTree, flowFormVersion } from '@/api/workflow/form';
import { createEmptyDocument } from '@mud/workflow/core';
import { beforeEach, describe, expect, it, vi } from 'vitest';

import FormDesignTab from '../FormDesignTab.vue';

const routerPush = vi.hoisted(() => vi.fn());

vi.mock('vue-router', () => ({
  useRouter: () => ({ push: routerPush }),
}));

/** 设计器桩：点击即模拟一次内联编辑提交（模块级 mock，保留真实监听链路） */
vi.mock(
  '@/views/workflow/form/components/WorkflowFormDesigner.vue',
  async () => {
    const { defineComponent, h } = await import('vue');
    return {
      default: defineComponent({
        name: 'WorkflowFormDesigner',
        emits: ['update:modelValue'],
        props: {
          modelValue: { default: null, type: Object },
          readonly: Boolean,
        },
        setup(props, { emit }) {
          return () =>
            h(
              'div',
              { class: 'fd-stub', 'data-readonly': String(props.readonly) },
              [
                h(
                  'button',
                  {
                    type: 'button',
                    class: 'fd-emit',
                    onClick: () =>
                      emit('update:modelValue', {
                        engine: 'form-create',
                        rule: [
                          { field: 'demo_field', title: '演示', type: 'input' },
                        ],
                        schemaVersion: 1,
                      }),
                  },
                  'emit',
                ),
              ],
            );
        },
      }),
    };
  },
);

vi.mock('@/api/workflow/form', () => ({
  flowFormCategoryTree: vi.fn(),
  flowFormVersion: vi.fn(),
}));
vi.mock('@/api/workflow/definition', () => ({
  workflowDefinitionList: vi.fn(),
}));
vi.mock('@/api/workflow/designer', () => ({
  queryDefById: vi.fn(),
}));

vi.mock('../../composables/use-flow-editor', () => ({
  useFlowEditor: () => editor,
}));

vi.mock('antdv-next', async () => {
  const { defineComponent, h } = await import('vue');
  const passthrough = (name: string) =>
    defineComponent({
      name,
      setup(_, { slots }) {
        return () => h('div', slots.default?.());
      },
    });
  const Button = defineComponent({
    name: 'AntButtonStub',
    inheritAttrs: false,
    emits: ['click'],
    setup(_, { attrs, emit, slots }) {
      return () =>
        h(
          'button',
          { ...attrs, onClick: () => emit('click') },
          slots.default?.(),
        );
    },
  });
  const Checkbox = defineComponent({
    name: 'AntCheckboxStub',
    props: {
      checked: { type: Boolean, default: false },
      disabled: { type: Boolean, default: false },
    },
    emits: ['update:checked'],
    setup(props, { emit }) {
      return () =>
        h(
          'button',
          {
            type: 'button',
            class: 'ant-checkbox-stub',
            disabled: props.disabled,
            onClick: () => emit('update:checked', !props.checked),
          },
          String(props.checked),
        );
    },
  });
  const Input = defineComponent({
    name: 'AntInputStub',
    props: { value: { default: '', type: String }, disabled: Boolean },
    emits: ['update:value'],
    setup(props, { emit }) {
      return () =>
        h('input', {
          value: props.value,
          disabled: props.disabled,
          onInput: (event: Event) =>
            emit('update:value', (event.target as HTMLInputElement).value),
        });
    },
  });
  const TextArea = defineComponent({
    name: 'AntTextAreaStub',
    props: { value: { default: '', type: String }, disabled: Boolean },
    emits: ['update:value'],
    setup(props, { emit }) {
      return () =>
        h('textarea', {
          value: props.value,
          disabled: props.disabled,
          onInput: (event: Event) =>
            emit('update:value', (event.target as HTMLTextAreaElement).value),
        });
    },
  });
  const Select = defineComponent({
    name: 'AntSelectStub',
    props: {
      value: { type: [String, Number, Array, Object], default: null },
      options: {
        type: Array,
        default: () => [] as { label: string; value: string }[],
      },
      disabled: Boolean,
    },
    emits: ['update:value'],
    setup(props, { emit }) {
      return () =>
        h(
          'div',
          ((props.options as { label: string; value: string }[]) ?? []).map(
            (option) =>
              h(
                'button',
                {
                  key: option.value,
                  type: 'button',
                  disabled: props.disabled,
                  onClick: () => emit('update:value', option.value),
                },
                option.label,
              ),
          ),
        );
    },
  });
  const Modal = defineComponent({
    name: 'AntModalStub',
    props: {
      open: Boolean,
      confirmLoading: Boolean,
      okText: { type: String, default: '' },
    },
    emits: ['update:open', 'ok'],
    setup(props, { emit, slots }) {
      return () =>
        h('div', [
          slots.default?.(),
          h(
            'button',
            {
              type: 'button',
              disabled: props.confirmLoading,
              onClick: () => emit('ok'),
            },
            props.okText || 'ok',
          ),
        ]);
    },
  });
  return {
    Alert: defineComponent({
      name: 'AntAlertStub',
      props: { message: { default: '', type: String } },
      setup(props, { slots }) {
        return () => h('div', [props.message, slots.default?.()]);
      },
    }),
    Button,
    Checkbox,
    Input,
    Modal,
    Select,
    Spin: passthrough('AntSpinStub'),
    Tag: passthrough('AntTagStub'),
    TextArea,
    TreeSelect: passthrough('AntTreeSelectStub'),
  };
});

const document = ref<FlowDocument>(createEmptyDocument());
const editor = {
  commit: vi.fn((mutator: (draft: FlowDocument) => void) => {
    mutator(document.value);
  }),
  document,
};

function createWrapper() {
  document.value = createEmptyDocument();
  document.value.formBinding = {
    kind: 'BUSINESS',
    route: 'system/process/approve',
  };
  editor.commit.mockClear();
  return mount(FormDesignTab);
}

function buttonByText(wrapper: ReturnType<typeof createWrapper>, text: string) {
  const button = wrapper
    .findAll('button')
    .find((item) => item.text().includes(text));
  if (!button) throw new Error(`未找到按钮：${text}`);
  return button;
}

function setJsonText(wrapper: ReturnType<typeof createWrapper>, text: string) {
  return wrapper
    .findComponent({ name: 'AntTextAreaStub' })
    .vm.$emit('update:value', text);
}

describe('FormDesignTab', () => {
  beforeEach(() => {
    vi.mocked(flowFormCategoryTree).mockResolvedValue([]);
  });

  it('缺描述符时 validate 不硬拦（由设计器 blocking warning 引导）', async () => {
    const wrapper = createWrapper();
    await flushPromises();
    document.value.startExt = {};

    const validate = (wrapper.vm as unknown as { validate: () => string[] })
      .validate;
    expect(validate()).toEqual([]);
    expect(editor.commit).not.toHaveBeenCalled();
    wrapper.unmount();
  });

  it('业务表单字段经子组件校验并应用写入开始节点快照', async () => {
    const wrapper = createWrapper();
    await flushPromises();

    await buttonByText(wrapper, '添加字段').trigger('click');
    await buttonByText(wrapper, '校验并应用').trigger('click');

    expect(editor.commit).toHaveBeenCalledOnce();
    const stored = document.value.startExt?.BusinessFormDescriptor as {
      fields: { field: string }[];
      route?: string;
    };
    expect(stored.fields[0]?.field).toBe('field1');
    expect(stored.route).toBe('system/process/approve');
    wrapper.unmount();
  });

  it('编辑态粘贴含 route 的存储态快照被拒绝（route 唯一真源是绑定）', async () => {
    const wrapper = createWrapper();
    await flushPromises();

    await setJsonText(
      wrapper,
      JSON.stringify({
        schemaVersion: 1,
        engine: 'business-descriptor',
        fields: [],
        route: 'system/process/approve',
      }),
    );
    await nextTick();
    await buttonByText(wrapper, '校验并应用').trigger('click');

    expect(editor.commit).not.toHaveBeenCalled();
    expect(wrapper.text()).toContain('包含不支持的属性');
    wrapper.unmount();
  });

  it('validate 只做纯校验，不隐式写入设计快照', async () => {
    const wrapper = createWrapper();
    await flushPromises();

    await buttonByText(wrapper, '添加字段').trigger('click');
    const validate = (wrapper.vm as unknown as { validate: () => string[] })
      .validate;
    expect(validate()).toEqual([]);
    expect(editor.commit).not.toHaveBeenCalled();

    await buttonByText(wrapper, '校验并应用').trigger('click');
    expect(editor.commit).toHaveBeenCalledOnce();
    wrapper.unmount();
  });

  it('非法 JSON 显示可读错误且不写入设计快照', async () => {
    const wrapper = createWrapper();
    await flushPromises();

    await setJsonText(wrapper, '{');
    await nextTick();
    await buttonByText(wrapper, '校验并应用').trigger('click');

    expect(editor.commit).not.toHaveBeenCalled();
    expect(wrapper.text()).toContain('JSON 解析失败');
    wrapper.unmount();
  });
});

describe('FormDesignTab 已绑定在线表单（WP2）', () => {
  beforeEach(() => {
    vi.mocked(flowFormCategoryTree).mockResolvedValue([]);
    vi.mocked(flowFormVersion).mockReset();
  });

  function mountOnline(
    binding: { formId: string; formVersionId: string; kind: 'ONLINE' },
    formDesign?: Record<string, unknown>,
  ) {
    document.value = createEmptyDocument();
    document.value.formBinding = binding;
    document.value.formDesign = formDesign as never;
    editor.commit.mockClear();
    return mount(FormDesignTab);
  }

  it('已绑定精确版本：只读预览且不再把 schema 写回文档', async () => {
    vi.mocked(flowFormVersion).mockResolvedValue({
      formId: 'form-1',
      formVersionId: 'ver-1',
      version: 1,
      status: 0,
      schema: '{"schemaVersion":1,"engine":"form-create","rule":[]}',
    } as never);
    const wrapper = mountOnline({
      kind: 'ONLINE',
      formId: 'form-1',
      formVersionId: 'ver-1',
    });
    await flushPromises();

    expect(flowFormVersion).toHaveBeenCalledWith('form-1', 'ver-1');
    // 只读态不提供内联编辑入口：设计器 update 事件被移除
    expect(wrapper.find('.fd-stub').attributes('data-readonly')).toBe('true');

    const before = document.value.formDesign?.schema;
    editor.commit.mockClear();
    await wrapper.find('.fd-emit').trigger('click');
    expect(editor.commit).not.toHaveBeenCalled();
    expect(document.value.formDesign?.schema).toBe(before);

    // 唯一编辑入口跳表单库设计页并带上表单 id
    await buttonByText(wrapper, '去表单库编辑').trigger('click');
    expect(routerPush).toHaveBeenCalledWith({
      path: '/workflow/formDesign/index',
      query: { id: 'form-1' },
    });
    wrapper.unmount();
  });

  it('已绑定但缺精确版本：展示空态引导，不加载设计器、不报错', async () => {
    const wrapper = mountOnline({
      kind: 'ONLINE',
      formId: 'form-1',
      formVersionId: '',
    });
    await flushPromises();

    expect(flowFormVersion).not.toHaveBeenCalled();
    expect(wrapper.find('.fd-stub').exists()).toBe(false);
    expect(wrapper.text()).toContain('内容与版本唯一真源在表单库');
    expect(wrapper.text()).not.toContain('加载失败');

    await buttonByText(wrapper, '前往表单库').trigger('click');
    expect(routerPush).toHaveBeenCalledWith('/workflow/formCenter/library');
    wrapper.unmount();
  });

  it('新建在线表单：设计器可写', async () => {
    const wrapper = mountOnline({
      kind: 'ONLINE',
      formId: '',
      formVersionId: '',
    });
    await flushPromises();

    expect(wrapper.find('.fd-stub').attributes('data-readonly')).toBe('false');

    editor.commit.mockClear();
    await wrapper.find('.fd-emit').trigger('click');
    expect(editor.commit).toHaveBeenCalledTimes(1);
    expect(String(document.value.formDesign?.schema)).toContain('demo_field');
    wrapper.unmount();
  });
});
