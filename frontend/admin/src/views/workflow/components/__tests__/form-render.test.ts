import { flushPromises, mount } from '@vue/test-utils';

import { beforeEach, describe, expect, it, vi } from 'vitest';

import FormRender from '../form-render.vue';

const runtime = vi.hoisted(() => ({
  create: vi.fn(),
  loadFormRuntime: vi.fn(),
  waitForFormUploadTasks: vi.fn(async () => undefined),
}));

vi.mock('@/views/workflow/components/form-runtime', () => ({
  loadFormRuntime: runtime.loadFormRuntime,
  waitForFormUploadTasks: runtime.waitForFormUploadTasks,
}));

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
  runtime.loadFormRuntime.mockReset();
  runtime.waitForFormUploadTasks.mockClear();
  const api = {
    destroy: vi.fn(),
    disabled: vi.fn(),
    formData: vi.fn(() => rawData),
    resetFields: vi.fn(),
    setValue: vi.fn(),
    validate: vi.fn(async () => undefined),
  };
  runtime.create.mockReturnValue(api);
  runtime.loadFormRuntime.mockResolvedValue({ create: runtime.create });
});

describe('FormRender', () => {
  it('getData 剥离根层和子表隐藏字段且不修改引擎原始数据', async () => {
    const wrapper = mount(FormRender, {
      props: {
        content,
        fieldPermissions: { secret: 'hidden', 'items.secret': 'hidden' },
      },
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
    const wrapper = mount(FormRender, {
      props: {
        content,
        fieldPermissions: { secret: 'hidden', 'items.secret': 'hidden' },
      },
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

  it('waitForUploads 等待当前渲染器根节点登记的上传任务', async () => {
    const wrapper = mount(FormRender, { props: { content } });
    await flushPromises();
    const root = wrapper.get('[data-workflow-form-root]').element;

    await (wrapper.vm as any).waitForUploads();

    expect(runtime.waitForFormUploadTasks).toHaveBeenCalledWith(root);
  });
});
