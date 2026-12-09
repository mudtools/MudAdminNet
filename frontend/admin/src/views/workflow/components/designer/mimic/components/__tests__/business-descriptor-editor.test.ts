/* eslint-disable vue/one-component-per-file -- 测试使用多个轻量桩组件 */
import type { FlowDocument } from '@mud/workflow/core';

import { flushPromises, mount } from '@vue/test-utils';
import { nextTick, ref } from 'vue';

import { createEmptyDocument, deriveFieldDescriptor } from '@mud/workflow/core';
import { beforeEach, describe, expect, it, vi } from 'vitest';

import BusinessDescriptorEditor from '../BusinessDescriptorEditor.vue';

vi.mock('@/api/workflow/definition', () => ({
  workflowDefinitionList: vi.fn(),
}));
vi.mock('@/api/workflow/designer', () => ({
  queryDefById: vi.fn(),
}));

const document = ref<FlowDocument>(createEmptyDocument());
const notify = vi.fn();
const editor = {
  commit: vi.fn((mutator: (draft: FlowDocument) => void) => {
    mutator(document.value);
  }),
  document,
  notify,
};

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
      title: { type: String, default: '' },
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
  const Alert = defineComponent({
    name: 'AntAlertStub',
    props: { message: { default: '', type: String } },
    setup(props, { slots }) {
      return () => h('div', [props.message, slots.default?.()]);
    },
  });
  return {
    Alert,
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

function createWrapper(route = 'system/process/approve') {
  document.value = createEmptyDocument();
  document.value.formBinding = { kind: 'BUSINESS', route };
  editor.commit.mockClear();
  notify.mockClear();
  return mount(BusinessDescriptorEditor);
}

function buttonByText(
  wrapper: ReturnType<typeof createWrapper>,
  text: string,
  exact = false,
) {
  const button = wrapper
    .findAll('button')
    .find((item) =>
      exact ? item.text() === text : item.text().includes(text),
    );
  if (!button) throw new Error(`未找到按钮：${text}`);
  return button;
}

function jsonText(wrapper: ReturnType<typeof createWrapper>) {
  return (wrapper.find('textarea').element as HTMLTextAreaElement).value;
}

function setJsonText(wrapper: ReturnType<typeof createWrapper>, text: string) {
  return wrapper
    .findComponent({ name: 'AntTextAreaStub' })
    .vm.$emit('update:value', text);
}

describe('BusinessDescriptorEditor', () => {
  beforeEach(() => {
    vi.clearAllMocks();
  });

  it('添加字段按控件语义自动推导 valueType 与运算符', async () => {
    const wrapper = createWrapper();
    await buttonByText(wrapper, '添加字段').trigger('click');
    expect(jsonText(wrapper)).toContain('"field": "field1"');
    expect(jsonText(wrapper)).toContain('"valueType": "string"');

    const numberControl = buttonByText(wrapper, 'inputNumber');
    await numberControl.trigger('click');
    expect(jsonText(wrapper)).toContain('"valueType": "number"');
    expect(jsonText(wrapper)).toContain('gt');
    wrapper.unmount();
  });

  it('校验并应用写入存储态（route 取当前绑定）', async () => {
    const wrapper = createWrapper('/workflow/leave/start');
    await buttonByText(wrapper, '添加字段').trigger('click');
    await buttonByText(wrapper, '校验并应用').trigger('click');

    expect(editor.commit).toHaveBeenCalledOnce();
    const stored = document.value.startExt?.BusinessFormDescriptor as {
      fields: { field: string }[];
      route?: string;
    };
    expect(stored.fields[0]?.field).toBe('field1');
    expect(stored.route).toBe('/workflow/leave/start');
    wrapper.unmount();
  });

  it('编辑态粘贴含 route 的存储态快照被拒绝', async () => {
    const wrapper = createWrapper();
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

  it('JSON 解析失败给出可读错误且不提交', async () => {
    const wrapper = createWrapper();
    await setJsonText(wrapper, '{');
    await nextTick();
    await buttonByText(wrapper, '校验并应用').trigger('click');

    expect(editor.commit).not.toHaveBeenCalled();
    expect(wrapper.text()).toContain('JSON 解析失败');
    wrapper.unmount();
  });

  it('服务端托管开启后条件/权限互斥', async () => {
    const wrapper = createWrapper();
    await buttonByText(wrapper, '添加字段').trigger('click');

    const checkboxes = wrapper.findAllComponents({
      name: 'AntCheckboxStub',
    });
    const conditionable = checkboxes[0];
    const permissionable = checkboxes[1];
    const serverOwned = checkboxes[2];
    if (!conditionable || !permissionable || !serverOwned) {
      throw new Error('复选框桩数量不足');
    }
    // 单行顺序：可条件 / 权限 / 服务端托管
    await serverOwned.trigger('click');
    expect(jsonText(wrapper)).toContain('"serverOwned": true');
    expect(jsonText(wrapper)).toContain('"conditionable": false');
    expect(conditionable.props('disabled')).toBe(true);
    expect(permissionable.props('disabled')).toBe(true);

    await serverOwned.trigger('click');
    expect(jsonText(wrapper)).not.toContain('"serverOwned": true');
    expect(conditionable.props('disabled')).toBe(false);
    wrapper.unmount();
  });

  it('未登记 route 展示预警与未登记标记', async () => {
    const wrapper = createWrapper('not/registered');
    expect(wrapper.text()).toContain('未登记');
    expect(wrapper.text()).toContain('未在业务表单清单登记');
    wrapper.unmount();
  });

  it('从其他流程导入字段', async () => {
    const { workflowDefinitionList } =
      await import('@/api/workflow/definition');
    const { queryDefById } = await import('@/api/workflow/designer');
    vi.mocked(workflowDefinitionList).mockResolvedValue({
      rows: [{ id: '9', flowCode: 'leave', flowName: '请假流程' }],
    } as never);
    const descriptorValue = {
      schemaVersion: 1,
      engine: 'business-descriptor',
      route: '/workflow/leave/start',
      fields: [
        {
          ...deriveFieldDescriptor({
            field: 'leaveType',
            title: '请假类型',
            type: 'select',
            options: [{ label: '年假', value: 'annual' }],
          }),
          allowedOperators: ['eq'],
        },
      ],
    };
    vi.mocked(queryDefById).mockResolvedValue({
      formBinding: { kind: 'BUSINESS', route: '/workflow/leave/start' },
      nodeList: [
        {
          nodeCode: 'start',
          nodeType: 0,
          ext: JSON.stringify([
            { code: 'BusinessFormDescriptor', value: descriptorValue },
          ]),
        },
      ],
    } as never);

    const wrapper = createWrapper();
    await buttonByText(wrapper, '从其他流程导入').trigger('click');
    await flushPromises();

    await buttonByText(wrapper, '请假流程').trigger('click');
    await buttonByText(wrapper, '导入', true).trigger('click');
    await flushPromises();

    expect(queryDefById).toHaveBeenCalledWith('9');
    expect(jsonText(wrapper)).toContain('leaveType');
    wrapper.unmount();
  });

  it('仅改绑定 route 不清空已声明字段，应用时写入新 route', async () => {
    const wrapper = createWrapper('/workflow/leave/start');
    await buttonByText(wrapper, '添加字段').trigger('click');
    await buttonByText(wrapper, '校验并应用').trigger('click');
    expect(
      (document.value.startExt?.BusinessFormDescriptor as { route?: string })
        .route,
    ).toBe('/workflow/leave/start');

    document.value.formBinding = { kind: 'BUSINESS', route: '/workflow/leave' };
    await nextTick();

    expect(jsonText(wrapper)).toContain('"field": "field1"');
    await buttonByText(wrapper, '校验并应用').trigger('click');

    const stored = document.value.startExt?.BusinessFormDescriptor as {
      fields: { field: string }[];
      route?: string;
    };
    expect(stored.route).toBe('/workflow/leave');
    expect(stored.fields[0]?.field).toBe('field1');
    wrapper.unmount();
  });

  it('快照 route 与绑定不一致时保留字段内容（由文档级校验报错）', async () => {
    document.value = createEmptyDocument();
    document.value.formBinding = { kind: 'BUSINESS', route: '/workflow/leave' };
    document.value.startExt = {
      BusinessFormDescriptor: {
        schemaVersion: 1,
        engine: 'business-descriptor',
        route: '/old/route',
        fields: [
          deriveFieldDescriptor({
            field: 'leaveDays',
            title: '请假天数',
            type: 'inputNumber',
          }),
        ],
      },
    };
    editor.commit.mockClear();
    const wrapper = mount(BusinessDescriptorEditor);
    await flushPromises();

    expect(jsonText(wrapper)).toContain('leaveDays');
    wrapper.unmount();
  });

  it('从本地文件导入 JSON 写入编辑态', async () => {
    const wrapper = createWrapper('/workflow/leave/start');
    const input = wrapper.find('input[type="file"]')
      .element as HTMLInputElement;
    const clickSpy = vi.spyOn(input, 'click');

    await buttonByText(wrapper, '导入 JSON').trigger('click');
    expect(clickSpy).toHaveBeenCalledTimes(1);

    const payload = JSON.stringify({
      schemaVersion: 1,
      engine: 'business-descriptor',
      fields: [
        deriveFieldDescriptor({
          field: 'leaveDays',
          title: '请假天数',
          type: 'inputNumber',
        }),
      ],
    });
    const file = new File([payload], 'descriptor.json', {
      type: 'application/json',
    });
    Object.defineProperty(input, 'files', {
      configurable: true,
      value: [file],
    });
    input.dispatchEvent(new Event('change'));
    await flushPromises();

    expect(jsonText(wrapper)).toContain('leaveDays');
    wrapper.unmount();
  });

  it('全屏编辑 JSON 与主编辑区共用同一份文本', async () => {
    const wrapper = createWrapper();
    await buttonByText(wrapper, '添加字段').trigger('click');
    await buttonByText(wrapper, '全屏编辑').trigger('click');

    const fullscreen = wrapper
      .findAllComponents({ name: 'AntModalStub' })
      .find((modal) => modal.props('title') === '全屏编辑');
    expect(fullscreen).toBeTruthy();
    expect(fullscreen?.props('open')).toBe(true);

    // 主编辑区 + 全屏弹窗各一个 textarea，内容同源
    const areas = wrapper.findAllComponents({ name: 'AntTextAreaStub' });
    expect(areas).toHaveLength(2);
    expect(areas[1]?.props('value')).toContain('field1');
    wrapper.unmount();
  });

  it('复制 JSON 写入剪贴板', async () => {
    const writeText = vi.fn().mockResolvedValue(undefined);
    Object.defineProperty(navigator, 'clipboard', {
      configurable: true,
      value: { writeText },
    });
    const wrapper = createWrapper();
    await buttonByText(wrapper, '添加字段').trigger('click');
    await buttonByText(wrapper, '复制 JSON').trigger('click');
    expect(writeText).toHaveBeenCalledWith(expect.stringContaining('field1'));
    wrapper.unmount();
  });
});
