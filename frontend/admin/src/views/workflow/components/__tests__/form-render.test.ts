import { flushPromises, mount } from '@vue/test-utils';

import { workflowContextKey } from '@mud/workflow/provider';
import { FormRender, registerFormUploadTask } from '@mud/workflow/views/start';
import { beforeEach, describe, expect, it, vi } from 'vitest';

const runtime = vi.hoisted(() => ({
  create: vi.fn(),
}));

vi.mock('@form-create/antdv-next', () => {
  const formCreate: any = {
    component: vi.fn(),
    factory: vi.fn(),
    useApp: vi.fn(),
  };
  formCreate.create = runtime.create;
  formCreate.factory.mockReturnValue(formCreate);
  return { default: formCreate };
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

function makeApi(overrides: Record<string, unknown> = {}) {
  return {
    destroy: vi.fn(),
    disabled: vi.fn(),
    formData: vi.fn(() => rawData),
    resetFields: vi.fn(),
    setValue: vi.fn(),
    validate: vi.fn(async () => undefined),
    ...overrides,
  };
}

function deferred() {
  let resolve!: () => void;
  const promise = new Promise<void>((done) => {
    resolve = done;
  });
  return { promise, resolve };
}

beforeEach(() => {
  runtime.create.mockReset();
  runtime.create.mockReturnValue(makeApi());
});

describe('FormRender', () => {
  it('getData 剥离根层和子表隐藏字段且不修改引擎原始数据', async () => {
    const wrapper = mountFormRender({
      content,
      fieldPermissions: { secret: 'hidden', 'items.secret': 'hidden' },
    });
    await flushPromises();

    expect((wrapper.vm as any).getData()).toEqual({
      visible: '根层可见值',
      items: [{ visible: '第一行可见值' }, { visible: '第二行可见值' }],
    });
    expect(rawData.secret).toBe('根层隐藏值');
    expect(rawData.items[0]?.secret).toBe('第一行隐藏值');
  });

  it('change 事件同样不向草稿或提交链路泄露隐藏字段', async () => {
    const wrapper = mountFormRender({
      content,
      fieldPermissions: { secret: 'hidden', 'items.secret': 'hidden' },
    });
    await flushPromises();
    const api = runtime.create.mock.results[0]?.value;
    const onChange = runtime.create.mock.calls[0]?.[1]?.onChange;

    onChange(undefined, undefined, { api });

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
    runtime.create.mockReturnValue(
      makeApi({ formData: vi.fn(() => linkageData) }),
    );
    const wrapper = mountFormRender({ content: linkageContent });
    await flushPromises();

    expect((wrapper.vm as any).getData()).toEqual({
      items: [{ extra: '行一可见', kind: 'show' }, { kind: 'hide' }],
      type: 'b',
    });
  });

  it('未配置表单内容时展示提示且不创建引擎实例', async () => {
    const wrapper = mountFormRender({ content: '' });
    await flushPromises();

    expect(runtime.create).not.toHaveBeenCalled();
    expect(wrapper.text()).toContain('该流程尚未配置可填写的表单内容。');
    expect((wrapper.vm as any).getData()).toEqual({});
    await expect((wrapper.vm as any).validate()).resolves.toBe(false);
  });

  it('validate 按引擎校验结果返回布尔值', async () => {
    const api = makeApi();
    runtime.create.mockReturnValue(api);
    const wrapper = mountFormRender({ content });
    await flushPromises();

    await expect((wrapper.vm as any).validate()).resolves.toBe(true);
    api.validate.mockRejectedValueOnce(new Error('必填未填'));
    await expect((wrapper.vm as any).validate()).resolves.toBe(false);
  });

  it('waitForUploads 等待当前表单根上的上传任务', async () => {
    const wrapper = mountFormRender({ content });
    await flushPromises();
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
    const api = makeApi();
    runtime.create.mockReturnValue(api);
    const wrapper = mountFormRender({
      content,
      modelValue: { visible: '旧值' },
    });
    await flushPromises();

    await wrapper.setProps({ modelValue: { visible: '新值' } });
    await flushPromises();

    expect(runtime.create).toHaveBeenCalledOnce();
    expect(api.setValue).toHaveBeenCalledWith({ visible: '新值' });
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
    const api = makeApi({
      formData: vi.fn(() => ({
        price: 2,
        qty: 3,
        secret: '隐藏',
        total: null,
      })),
    });
    runtime.create.mockReturnValue(api);
    const wrapper = mountFormRender({
      content: formulaContent,
      fieldPermissions: { secret: 'hidden' },
    });
    await flushPromises();
    const onChange = runtime.create.mock.calls[0]?.[1]?.onChange;
    api.setValue.mockImplementation(() => {
      onChange(undefined, undefined, { api });
    });

    onChange(undefined, undefined, { api });

    expect(api.setValue).toHaveBeenCalledWith({ total: 6 });
    expect(wrapper.emitted('change')).toEqual([
      [{ price: 2, qty: 3, total: 6 }],
    ]);
  });
});
