import { flushPromises, mount } from '@vue/test-utils';

import { buildCategoryTree } from '@/views/document/shared';
import { beforeEach, describe, expect, it, vi } from 'vitest';

import CategoryModal from '../category-modal.vue';

const state = vi.hoisted(() => ({
  formValidate: null as (() => Promise<void>) | null,
  messageError: vi.fn(),
  messageSuccess: vi.fn(),
  modalApi: {
    close: vi.fn(),
    getData: vi.fn(),
    lock: vi.fn(),
    resetFields: vi.fn(),
  },
  modalOptions: null as any,
}));

const api = vi.hoisted(() => ({
  documentCategoryCreate: vi.fn(),
  documentCategoryUpdate: vi.fn(),
}));

vi.mock('@/api/document', () => ({
  documentCategoryCreate: api.documentCategoryCreate,
  documentCategoryUpdate: api.documentCategoryUpdate,
}));
vi.mock('@/components', () => ({
  useVbenModal: (options: any) => {
    state.modalOptions = options;
    return [
      {
        name: 'BasicModal',
        props: ['title', 'width'],
        setup:
          (_: unknown, { slots }: any) =>
          () =>
            slots.default?.(),
      },
      state.modalApi,
    ];
  },
}));
vi.mock('@mud/ui/locales', () => ({
  useMudI18n: () => ({ t: (key: string) => key }),
}));
vi.mock('@mud/ui/business/icon-picker', () => ({
  IconPicker: {
    name: 'IconPicker',
    setup: () => () => null,
  },
}));
vi.mock('antdv-next', async () => {
  const { h } = await import('vue');

  function collectValues(options: any[]): string[] {
    return options.flatMap((option) => [
      String(option.value),
      ...(option.children?.length ? collectValues(option.children) : []),
    ]);
  }

  return {
    ColorPicker: {
      name: 'ColorPicker',
      setup: () => () => null,
    },
    Form: {
      name: 'Form',
      setup(_: unknown, { expose, slots }: any) {
        expose({
          resetFields: state.modalApi.resetFields,
          validate: () =>
            state.formValidate ? state.formValidate() : Promise.resolve(),
        });
        return () => h('form', slots.default?.());
      },
    },
    FormItem: {
      name: 'FormItem',
      setup:
        (_: unknown, { slots }: any) =>
        () =>
          h('div', slots.default?.()),
    },
    Input: {
      name: 'Input',
      props: ['value'],
      emits: ['update:value'],
      setup(props: any, { emit }: any) {
        return () =>
          h('input', {
            onInput: (event: Event) =>
              emit('update:value', (event.target as HTMLInputElement).value),
            value: props.value,
          });
      },
    },
    InputNumber: {
      name: 'InputNumber',
      setup: () => () => null,
    },
    TextArea: {
      name: 'TextArea',
      setup: () => () => null,
    },
    TreeSelect: {
      name: 'TreeSelect',
      props: ['treeData', 'value'],
      emits: ['update:value'],
      setup(props: any, { emit }: any) {
        return () =>
          h(
            'div',
            collectValues(props.treeData ?? []).map((value) =>
              h(
                'button',
                {
                  class: `opt-${value}`,
                  onClick: () => emit('update:value', value),
                },
                value,
              ),
            ),
          );
      },
    },
    message: { error: state.messageError, success: state.messageSuccess },
  };
});

interface FlatCategory {
  children?: undefined[];
  code: string;
  icon?: null;
  id: string;
  isSystem?: boolean;
  name: string;
  parentId: string;
  sort: number;
  updateTime?: string;
  version?: number;
}

/** 深度 8 的链式分类，另加一个平级根分类 */
const chain: FlatCategory[] = Array.from({ length: 8 }, (_, index) => ({
  children: [],
  code: `L${index + 1}`,
  id: `${index + 1}`,
  name: `层级${index + 1}`,
  parentId: index === 0 ? '0' : `${index}`,
  sort: index + 1,
}));
chain.push({
  children: [],
  code: 'OTHER',
  id: '9',
  name: '其他',
  parentId: '0',
  sort: 9,
});

const tree = buildCategoryTree(chain as any);

function recordAt(id: string): FlatCategory & { children: [] } {
  const found = chain.find((item) => item.id === id);
  if (!found) {
    throw new Error(`缺少夹具分类 ${id}`);
  }
  return { ...found, children: [] } as any;
}

async function mountAndOpen(
  data: {
    categories?: typeof tree;
    parentId?: string;
    record?: null | ReturnType<typeof recordAt>;
  } = {},
) {
  const wrapper = mount(CategoryModal);
  state.modalApi.getData.mockReturnValue({
    categories: tree,
    parentId: '0',
    record: null,
    ...data,
  });
  await state.modalOptions.onOpenChange(true);
  await flushPromises();
  return wrapper;
}

function pickParent(wrapper: ReturnType<typeof mount>, value: string) {
  return wrapper.find(`.opt-${value}`).trigger('click');
}

async function fillRequiredInputs(wrapper: ReturnType<typeof mount>) {
  const inputs = wrapper.findAllComponents({ name: 'Input' });
  const texts = ['新分类', 'NEW_CODE'];
  for (let index = 0; index < texts.length; index += 1) {
    const input = inputs[index];
    if (!input) {
      continue;
    }
    input.element.value = texts[index];
    await input.trigger('input');
  }
}

beforeEach(() => {
  vi.clearAllMocks();
  state.formValidate = null;
  state.modalOptions = null;
  state.modalApi.getData.mockReturnValue({});
  api.documentCategoryCreate.mockResolvedValue(true);
  api.documentCategoryUpdate.mockResolvedValue(true);
});

describe('文档分类弹窗', () => {
  it('编辑时回填表单并按版本提交更新', async () => {
    const wrapper = await mountAndOpen({ record: recordAt('3') });

    expect(wrapper.findComponent({ name: 'TreeSelect' }).props('value')).toBe(
      '2',
    );
    await state.modalOptions.onConfirm();
    await flushPromises();

    expect(api.documentCategoryUpdate).toHaveBeenCalledWith(
      '3',
      expect.objectContaining({ code: 'L3', id: '3', version: undefined }),
    );
    wrapper.unmount();
  });

  it('新增时父级下拉提供全部分类', async () => {
    const wrapper = await mountAndOpen({ parentId: '0' });

    expect(wrapper.find('.opt-1').exists()).toBe(true);
    expect(wrapper.find('.opt-8').exists()).toBe(true);
    expect(wrapper.find('.opt-9').exists()).toBe(true);
    wrapper.unmount();
  });

  it('编辑分类时父级下拉排除自身及其整棵子树', async () => {
    const wrapper = await mountAndOpen({ record: recordAt('1') });

    const options = wrapper
      .findComponent({ name: 'TreeSelect' })
      .props('treeData') as any[];
    const values: string[] = [];
    const visit = (rows: any[]) => {
      for (const row of rows) {
        values.push(String(row.value));
        if (row.children?.length) {
          visit(row.children);
        }
      }
    };
    visit(options);

    for (const excluded of ['1', '2', '3', '4', '5', '6', '7', '8']) {
      expect(values).not.toContain(excluded);
    }
    expect(values).toContain('9');
    wrapper.unmount();
  });

  it('挂到第 7 层父级仍允许（深度 8 未超上限）', async () => {
    const wrapper = await mountAndOpen();
    await pickParent(wrapper, '7');
    await fillRequiredInputs(wrapper);

    await state.modalOptions.onConfirm();
    await flushPromises();

    expect(state.messageError).not.toHaveBeenCalledWith(
      'pages.document.category.maxDepth',
    );
    expect(api.documentCategoryCreate).toHaveBeenCalledWith(
      expect.objectContaining({
        code: 'NEW_CODE',
        name: '新分类',
        parentId: '7',
      }),
    );
    wrapper.unmount();
  });

  it('挂到第 8 层父级被拒绝且提示深度上限', async () => {
    const wrapper = await mountAndOpen();
    await pickParent(wrapper, '8');
    await fillRequiredInputs(wrapper);

    await state.modalOptions.onConfirm();
    await flushPromises();

    expect(state.messageError).toHaveBeenCalledWith(
      'pages.document.category.maxDepth',
    );
    expect(api.documentCategoryCreate).not.toHaveBeenCalled();
    expect(state.modalApi.lock).not.toHaveBeenCalled();
    wrapper.unmount();
  });

  it('表单校验失败时不提交也不锁定弹窗', async () => {
    state.formValidate = () => Promise.reject(new Error('invalid'));
    const wrapper = await mountAndOpen();
    await fillRequiredInputs(wrapper);

    await state.modalOptions.onConfirm();
    await flushPromises();

    expect(api.documentCategoryCreate).not.toHaveBeenCalled();
    expect(state.modalApi.lock).not.toHaveBeenCalled();
    wrapper.unmount();
  });
});
