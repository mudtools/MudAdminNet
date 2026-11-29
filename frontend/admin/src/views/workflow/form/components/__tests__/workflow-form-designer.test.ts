/* eslint-disable vue/one-component-per-file -- 测试依赖多个内联模拟组件 */
import type { FormRuleSchema } from '@mud/workflow/views/start';

import { enableAutoUnmount, flushPromises, mount } from '@vue/test-utils';
import { nextTick } from 'vue';

import { toDesignerRule } from '@mud/workflow/views/start';
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

import WorkflowFormDesigner from '../WorkflowFormDesigner.vue';

const mocks = vi.hoisted(() => ({
  disabled: vi.fn(),
  flowFormAiSchema: vi.fn(),
  installDesignerControls: vi.fn(),
  loadFormRuntime: vi.fn(),
  setOption: vi.fn(),
  setRule: vi.fn(),
}));

vi.mock('@/api/workflow/form', () => ({
  flowFormAiSchema: mocks.flowFormAiSchema,
}));
vi.mock('@mud/workflow/views/start', async (importOriginal) => {
  const actual =
    await importOriginal<typeof import('@mud/workflow/views/start')>();
  return { ...actual, loadFormRuntime: mocks.loadFormRuntime };
});
vi.mock('../designer-controls', () => ({
  installDesignerControls: mocks.installDesignerControls,
}));
vi.mock('vue-router', () => ({
  useRoute: () => ({ query: {} }),
}));
vi.mock('json-editor-vue', () => ({
  default: { name: 'JsonEditorStub', render: () => null },
}));
vi.mock('form-create-antd-designer-next/src/style/index.css', () => ({}));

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
    props: {
      danger: Boolean,
      loading: Boolean,
      type: { default: '', type: String },
    },
    setup(_, { attrs, slots }) {
      return () => h('button', attrs, slots.default?.());
    },
  });
  const Modal = defineComponent({
    name: 'AntModalStub',
    props: {
      confirmLoading: Boolean,
      open: Boolean,
      okText: { default: '', type: String },
      title: { default: '', type: String },
      width: { default: '', type: String },
    },
    setup(props, { slots }) {
      return () => (props.open ? h('div', slots.default?.()) : null);
    },
  });
  return {
    Alert: passthrough('AntAlertStub'),
    Button,
    Input: passthrough('AntInputStub'),
    message: { error: vi.fn(), success: vi.fn(), warning: vi.fn() },
    Modal,
    Select: passthrough('AntSelectStub'),
    Space: passthrough('AntSpaceStub'),
    Spin: passthrough('AntSpinStub'),
    Switch: passthrough('AntSwitchStub'),
    Tag: passthrough('AntTagStub'),
    TextArea: passthrough('AntTextAreaStub'),
  };
});

vi.mock('form-create-antd-designer-next', async () => {
  const { defineComponent, h, ref } = await import('vue');
  return {
    default: defineComponent({
      name: 'FcDesignerStub',
      props: {
        config: { default: undefined, type: Object },
        disabled: Boolean,
        height: { default: '', type: String },
      },
      emits: ['change'],
      setup(props, { expose }) {
        const rule = ref<any[]>([
          { field: 'demo', title: '演示字段', type: 'input' },
        ]);
        const option = ref<Record<string, any>>({ demo: true });
        expose({
          disabled: (value: boolean) => mocks.disabled(value),
          getOption: () => option.value,
          getRule: () => rule.value,
          setOption: (value: Record<string, any>) => {
            mocks.setOption(value);
            option.value = value;
          },
          setRule: (value: any[]) => {
            mocks.setRule(value);
            rule.value = value;
          },
        });
        return () =>
          h('div', {
            'data-disabled': props.disabled,
            'data-testid': 'fc-designer',
          });
      },
    }),
  };
});

enableAutoUnmount(afterEach);

function deferred<T = void>() {
  let resolve!: (value: PromiseLike<T> | T) => void;
  let reject!: (reason?: unknown) => void;
  const promise = new Promise<T>((resolvePromise, rejectPromise) => {
    resolve = resolvePromise;
    reject = rejectPromise;
  });
  return { promise, reject, resolve };
}

function schema(rule: any[], option: Record<string, any> = {}): FormRuleSchema {
  return {
    engine: 'form-create',
    engineVersion: '3.3.6',
    option,
    rule,
    schemaVersion: 1,
  };
}

interface DesignerPublicInstance {
  applySchema: (value: FormRuleSchema) => void;
  getSchema: () => FormRuleSchema;
  validate: () => string[];
}

let runtimeGate: ReturnType<typeof deferred>;

beforeEach(() => {
  vi.clearAllMocks();
  runtimeGate = deferred();
  mocks.loadFormRuntime.mockReturnValue(runtimeGate.promise);
});

async function resolveRuntime() {
  runtimeGate.resolve(undefined);
  await flushPromises();
  await nextTick();
  await flushPromises();
}

describe('WorkflowFormDesigner', () => {
  it('异步实例就绪后回填最新 Schema，不丢首次回填', async () => {
    const initial = schema([
      { field: 'firstName', title: '首次字段', type: 'input' },
    ]);
    const wrapper = mount(WorkflowFormDesigner, {
      props: { modelValue: initial },
    });
    const designer = wrapper.vm as unknown as DesignerPublicInstance;

    expect(designer.getSchema()).toEqual(initial);
    expect(mocks.setRule).not.toHaveBeenCalled();

    const latest = schema(
      [
        {
          field: 'latest',
          title: '最新字段',
          type: 'input',
          validate: [{ message: '请输入最新字段', required: true }],
        },
      ],
      { labelCol: { span: 6 } },
    );
    designer.applySchema(latest);

    expect(designer.getSchema()).toEqual(latest);
    expect(wrapper.emitted('update:modelValue')?.at(-1)).toEqual([latest]);

    await resolveRuntime();

    expect(mocks.installDesignerControls).toHaveBeenCalledOnce();
    expect(mocks.setRule).toHaveBeenLastCalledWith(toDesignerRule(latest).rule);
    expect(mocks.setOption).toHaveBeenLastCalledWith(latest.option);
    expect(designer.getSchema()).toEqual(latest);
  });

  it('applySchema/getSchema 往返稳定并跟随父层 modelValue', async () => {
    const wrapper = mount(WorkflowFormDesigner, {
      props: { modelValue: schema([]) },
    });
    const designer = wrapper.vm as unknown as DesignerPublicInstance;
    await resolveRuntime();

    const applied = schema(
      [
        {
          calculate: { expr: 'price * quantity', strict: true },
          field: 'amount',
          title: '金额',
          type: 'inputNumber',
          validate: [{ message: '请输入金额', required: true }],
        },
        { field: 'price', title: '单价', type: 'inputNumber' },
        { field: 'quantity', title: '数量', type: 'inputNumber' },
      ],
      { form: { labelWidth: '120px' } },
    );
    designer.applySchema(applied);

    expect(designer.getSchema()).toEqual(applied);
    expect(designer.validate()).toEqual([]);

    const external = schema([
      { field: 'external', title: '父层字段', type: 'input' },
    ]);
    await wrapper.setProps({ modelValue: external });

    expect(mocks.setRule).toHaveBeenLastCalledWith(
      toDesignerRule(external).rule,
    );
    expect(designer.getSchema()).toEqual(external);
  });

  it('readonly/disabled 禁用实例与编辑入口，恢复后可编辑', async () => {
    const wrapper = mount(WorkflowFormDesigner, {
      props: { modelValue: schema([]), readonly: true },
    });
    const designer = wrapper.vm as unknown as DesignerPublicInstance;
    await resolveRuntime();

    expect(mocks.disabled).toHaveBeenLastCalledWith(true);
    expect(
      wrapper.get('[data-testid="fc-designer"]').attributes(),
    ).toMatchObject({ 'data-disabled': 'true' });
    expect(wrapper.findAll('button')).toHaveLength(0);

    await wrapper.setProps({ disabled: true, readonly: false });
    await nextTick();
    expect(mocks.disabled).toHaveBeenLastCalledWith(true);
    expect(wrapper.findAll('button')).toHaveLength(0);

    const programmatic = schema([
      { field: 'readonlyField', title: '只读回填', type: 'input' },
    ]);
    designer.applySchema(programmatic);
    expect(designer.getSchema()).toEqual(programmatic);

    await wrapper.setProps({ disabled: false });
    await nextTick();
    expect(mocks.disabled).toHaveBeenLastCalledWith(false);
    expect(wrapper.findAll('button')).toHaveLength(4);
  });

  it('暴露 validate 并发布 validation 结果', async () => {
    const wrapper = mount(WorkflowFormDesigner, {
      props: { modelValue: schema([]) },
    });
    const designer = wrapper.vm as unknown as DesignerPublicInstance;
    await resolveRuntime();

    expect(designer.validate()).toEqual([]);
    expect(wrapper.emitted('validation')?.at(-1)).toEqual([[]]);

    designer.applySchema(
      schema([{ field: 'unsafe', hook: 'alert(1)', type: 'input' }]),
    );
    const errors = designer.validate();

    expect(errors.length).toBeGreaterThan(0);
    expect(errors.join(' ')).toContain('hook');
    expect(wrapper.emitted('validation')?.at(-1)).toEqual([errors]);
  });
});
