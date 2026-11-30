import { flushPromises, mount } from '@vue/test-utils';

import { workflowContextKey } from '@mud/workflow/provider';
import { FormRender } from '@mud/workflow/views/start';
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

beforeEach(() => {
  runtime.create.mockReset();
  const api = {
    destroy: vi.fn(),
    disabled: vi.fn(),
    formData: vi.fn(() => rawData),
    resetFields: vi.fn(),
    setValue: vi.fn(),
    validate: vi.fn(async () => undefined),
  };
  runtime.create.mockReturnValue(api);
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
});
