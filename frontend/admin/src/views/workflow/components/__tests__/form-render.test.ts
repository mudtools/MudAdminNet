import { flushPromises, mount } from '@vue/test-utils';

import { workflowContextKey } from '@mud/workflow/provider';
import { FormRender, registerFormUploadTask } from '@mud/workflow/views/start';
import { beforeEach, describe, expect, it, vi } from 'vitest';

const runtime = vi.hoisted(() => {
  const defaultData = {
    secret: '根层隐藏值',
    visible: '根层可见值',
    items: [
      { secret: '第一行隐藏值', visible: '第一行可见值' },
      { secret: '第二行隐藏值', visible: '第二行可见值' },
    ],
  };

  const state = {
    apis: [] as any[],
    /** 测试可按需改写引擎 formData 的返回 */
    data: null as null | Record<string, any>,
    options: [] as Array<Record<string, any>>,
    rejectValidate: false,
    makeApi() {
      return {
        clearValidateState: vi.fn(),
        coverValue: vi.fn(),
        destroy: vi.fn(),
        disabled: vi.fn(),
        formData: vi.fn(() => state.data ?? defaultData),
        resetFields: vi.fn(),
        setValue: vi.fn(),
        validate: vi.fn(async () => {
          if (state.rejectValidate) {
            throw new Error('必填未填');
          }
        }),
      };
    },
  };
  return state;
});

vi.mock('@form-create/antdv-next', async () => {
  const { defineComponent, h, onMounted } = await import('vue');

  // form-create 组件在宿主树内渲染，created 时通过 update:api 回传 fapi
  const mockComponent = defineComponent({
    name: 'MockFormCreate',
    props: {
      option: { type: Object, required: true },
      rule: { type: Array, default: () => [] },
    },
    emits: ['update:api'],
    setup(props, { emit }) {
      runtime.options.push(props.option);
      onMounted(() => {
        const api = runtime.makeApi();
        runtime.apis.push(api);
        emit('update:api', api);
      });
      return () => h('div', { class: 'mock-form' });
    },
  });
  (mockComponent as any).useApp = vi.fn();

  const formCreate: any = {
    component: vi.fn(),
    factory: vi.fn(() => mockComponent),
    useApp: vi.fn(),
  };
  return { default: formCreate };
});

vi.mock('antdv-next', async (importOriginal) => {
  const actual = await importOriginal<typeof import('antdv-next')>();
  return {
    ...actual,
    default: { ...actual.default, install: vi.fn(actual.default.install) },
  };
});

const formRuntimeApi = {};

function mountFormRender(props: Record<string, unknown>) {
  return mount(FormRender, {
    props,
    global: {
      provide: {
        [workflowContextKey]: { api: { form: formRuntimeApi } },
      },
    },
  });
}

async function mountAndFlush(props: Record<string, unknown>) {
  const wrapper = mountFormRender(props);
  await flushPromises();
  return wrapper;
}

function lastOption(): Record<string, any> {
  const option = runtime.options[runtime.options.length - 1];
  if (!option) {
    throw new Error('表单运行时未渲染');
  }
  return option;
}

function lastApi(): any {
  const api = runtime.apis[runtime.apis.length - 1];
  if (!api) {
    throw new Error('表单运行时未回传 api');
  }
  return api;
}

const rawData = {
  secret: '根层隐藏值',
  visible: '根层可见值',
  items: [
    { secret: '第一行隐藏值', visible: '第一行可见值' },
    { secret: '第二行隐藏值', visible: '第二行可见值' },
  ],
};

const content = JSON.stringify({
  schemaVersion: 1,
  engine: 'form-create',
  rule: [
    { type: 'aInput', field: 'secret', title: '隐藏字段' },
    { type: 'aInput', field: 'visible', title: '可见字段' },
    {
      type: 'subForm',
      field: 'items',
      title: '子表',
      props: {
        rule: [
          { type: 'aInput', field: 'secret', title: '子表隐藏字段' },
          { type: 'aInput', field: 'visible', title: '子表可见字段' },
        ],
      },
    },
  ],
});

function deferred() {
  let resolve!: () => void;
  const promise = new Promise<void>((done) => {
    resolve = done;
  });
  return { promise, resolve };
}

beforeEach(() => {
  runtime.apis.length = 0;
  runtime.data = null;
  runtime.options.length = 0;
  runtime.rejectValidate = false;
});

describe('FormRender', () => {
  it('getData 剥离根层和子表隐藏字段且不修改引擎原始数据', async () => {
    const wrapper = await mountAndFlush({
      content,
      fieldPermissions: { secret: 'hidden', 'items.secret': 'hidden' },
    });

    expect((wrapper.vm as any).getData()).toEqual({
      visible: '根层可见值',
      items: [{ visible: '第一行可见值' }, { visible: '第二行可见值' }],
    });
    expect(rawData.secret).toBe('根层隐藏值');
    expect(rawData.items[0]?.secret).toBe('第一行隐藏值');
  });

  it('change 事件同样不向草稿或提交链路泄露隐藏字段', async () => {
    const wrapper = await mountAndFlush({
      content,
      fieldPermissions: { secret: 'hidden', 'items.secret': 'hidden' },
    });
    const api = lastApi();

    lastOption().onChange(undefined, undefined, { api });

    expect(wrapper.emitted('change')?.[0]).toEqual([
      {
        visible: '根层可见值',
        items: [{ visible: '第一行可见值' }, { visible: '第二行可见值' }],
      },
    ]);
  });

  it('getData 剥离联动隐藏的根层与子表字段', async () => {
    const linkageContent = JSON.stringify({
      schemaVersion: 1,
      engine: 'form-create',
      rule: [
        {
          type: 'select',
          field: 'type',
          control: [
            {
              condition: '==',
              method: 'display',
              rule: ['detail'],
              value: 'a',
            },
          ],
        },
        { type: 'input', field: 'detail' },
        {
          type: 'subForm',
          field: 'items',
          props: {
            rule: [
              {
                type: 'select',
                field: 'kind',
                control: [
                  {
                    condition: '==',
                    method: 'display',
                    rule: ['extra'],
                    value: 'show',
                  },
                ],
              },
              { type: 'input', field: 'extra' },
            ],
          },
        },
      ],
    });
    const linkageData = {
      detail: '联动隐藏',
      items: [
        { extra: '行一可见', kind: 'show' },
        { extra: '行二隐藏', kind: 'hide' },
      ],
      type: 'b',
    };
    runtime.data = linkageData;
    const wrapper = await mountAndFlush({ content: linkageContent });

    expect((wrapper.vm as any).getData()).toEqual({
      items: [{ extra: '行一可见', kind: 'show' }, { kind: 'hide' }],
      type: 'b',
    });
  });

  it('未配置表单内容时展示提示且不创建引擎实例', async () => {
    const wrapper = await mountAndFlush({ content: '' });

    expect(runtime.options).toHaveLength(0);
    expect(runtime.apis).toHaveLength(0);
    expect(wrapper.text()).toContain('该流程尚未配置可填写的表单内容。');
    expect((wrapper.vm as any).getData()).toEqual({});
    await expect((wrapper.vm as any).validate()).resolves.toBe(false);
  });

  it('validate 按引擎校验结果返回布尔值', async () => {
    const wrapper = await mountAndFlush({ content });
    const api = lastApi();

    await expect((wrapper.vm as any).validate()).resolves.toBe(true);
    runtime.rejectValidate = true;
    await expect((wrapper.vm as any).validate()).resolves.toBe(false);
    expect(api.validate).toHaveBeenCalled();
  });

  it('waitForUploads 等待当前表单根上的上传任务', async () => {
    const wrapper = await mountAndFlush({ content });
    const root = wrapper.find('[data-workflow-form-root]')
      .element as HTMLElement;
    const upload = deferred();
    registerFormUploadTask(root, upload.promise);

    let settled = false;
    const waiting = (wrapper.vm as any).waitForUploads().then(() => {
      settled = true;
    });
    await flushPromises();
    expect(settled).toBe(false);

    upload.resolve();
    await waiting;
    expect(settled).toBe(true);
  });

  it('modelValue 更新只回写数据，不重建表单实例', async () => {
    const wrapper = await mountAndFlush({
      content,
      modelValue: { visible: '旧值' },
    });

    await wrapper.setProps({ modelValue: { visible: '新值' } });
    await flushPromises();

    expect(runtime.options).toHaveLength(1);
    expect(lastApi().setValue).toHaveBeenCalledWith({ visible: '新值' });
  });

  it('change 回写公式且公式触发的引擎变更不递归派发', async () => {
    const formulaContent = JSON.stringify({
      schemaVersion: 1,
      engine: 'form-create',
      rule: [
        { type: 'inputNumber', field: 'price' },
        { type: 'inputNumber', field: 'qty' },
        {
          type: 'inputNumber',
          field: 'total',
          calculate: { expr: '#{price * qty}' },
        },
        { type: 'input', field: 'secret' },
      ],
    });
    const api = {
      price: 2,
      qty: 3,
      secret: '隐藏',
      total: null,
    };
    runtime.data = api;
    const wrapper = await mountAndFlush({
      content: formulaContent,
      fieldPermissions: { secret: 'hidden' },
    });
    const bound = lastApi();
    const onChange = lastOption().onChange;
    bound.setValue.mockImplementation(() => {
      onChange(undefined, undefined, { api: bound });
    });

    onChange(undefined, undefined, { api: bound });

    expect(bound.setValue).toHaveBeenCalledWith({ total: 6 });
    expect(wrapper.emitted('change')).toEqual([
      [{ price: 2, qty: 3, total: 6 }],
    ]);
  });
});
