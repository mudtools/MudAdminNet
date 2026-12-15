import type {
  SelectorPage,
  SelectorQuery,
  SelectorSource,
} from '@mud/selectors';

import { flushPromises, mount } from '@vue/test-utils';
import { createI18n } from 'vue-i18n';

import { clearSelectorCache } from '@mud/selectors';
import { beforeEach, describe, expect, it, vi } from 'vitest';

import SelectorDialog from '../selector-dialog.vue';

vi.mock('@mud/core/preferences', () => ({
  usePreferences: () => ({ globalEscapeShortcutKey: { value: true } }),
}));

const i18n = createI18n({
  legacy: false,
  locale: 'zh-CN',
  messages: { 'zh-CN': {} },
  missingWarn: false,
});

function makeSource(overrides: Partial<SelectorSource> = {}): SelectorSource {
  return {
    id: 'fake',
    async resolve(keys) {
      return keys.map((key) => ({ key, label: `name-${key}` }));
    },
    async search() {
      return {
        rows: [
          { key: '1', label: '甲' },
          { key: '2', label: '乙' },
          { key: '3', label: '丙' },
        ],
        total: 3,
      };
    },
    ...overrides,
  };
}

/** Modal 默认 teleport 到 body，stub 掉 teleport 后可直接在 wrapper 内断言。 */
function mountDialog(props: Record<string, unknown> = {}) {
  return mount(SelectorDialog, {
    global: { plugins: [i18n], stubs: { teleport: true } },
    props: { open: true, source: makeSource(), ...props },
  });
}

function okButton(wrapper: ReturnType<typeof mountDialog>) {
  return wrapper.find('.ant-modal-footer .ant-btn-primary');
}

beforeEach(() => {
  clearSelectorCache();
});

describe('SelectorDialog 选择回填', () => {
  it('initialKeys 打开即选中并显示名称', async () => {
    const wrapper = mountDialog({ initialKeys: ['2'], mode: 'multiple' });
    await flushPromises();

    expect(wrapper.find('.selector__count').text()).toBe('1');
    expect(wrapper.find('.selector__selected-body').text().includes('乙')).toBe(
      true,
    );
  });

  it('单选未选时确认按钮禁用', async () => {
    const wrapper = mountDialog({ mode: 'single' });
    await flushPromises();

    expect(okButton(wrapper).attributes('disabled')).toBeDefined();
  });

  it('达上限后未选项的勾选框禁用', async () => {
    const wrapper = mountDialog({ initialKeys: ['1'], maxSelect: 1 });
    await flushPromises();

    const boxes = wrapper.findAll(
      '.ant-table-tbody tr.ant-table-row .ant-checkbox-input',
    );
    expect(boxes).toHaveLength(3);
    // 已选中的第 1 行保持可用，其余两行因达上限而禁用
    expect(boxes[0]?.attributes('disabled')).toBeUndefined();
    expect(boxes[1]?.attributes('disabled')).toBeDefined();
    expect(boxes[2]?.attributes('disabled')).toBeDefined();
  });

  it('从已选面板移除后提交不再包含该 key', async () => {
    const wrapper = mountDialog({ initialKeys: ['1', '2'], mode: 'multiple' });
    await flushPromises();

    const [firstRemove] = wrapper.findAll('.selector__selected-item button');
    if (!firstRemove) {
      throw new Error('缺少已选项移除按钮');
    }
    await firstRemove.trigger('click');
    await flushPromises();
    expect(wrapper.find('.selector__count').text()).toBe('1');

    await okButton(wrapper).trigger('click');
    await flushPromises();
    expect(wrapper.emitted('finish')?.[0]?.[1]).toEqual(['2']);
  });
});

describe('SelectorDialog 分组树', () => {
  it('分组节点展示数据源提供的图标', async () => {
    const wrapper = mountDialog({
      source: makeSource({
        groups: async () => [
          {
            children: [{ key: 'g1-1', label: 'Word' }],
            icon: 'lucide:folder-open',
            key: 'g1',
            label: '办公文档',
          },
        ],
      }),
    });
    await flushPromises();

    const titles = wrapper.findAll('.ant-tree-title');
    expect(titles[0]?.text()).toContain('办公文档');
    expect(titles[0]?.find('svg').exists()).toBe(true);
    expect(titles[1]?.text()).toContain('Word');
    expect(titles[1]?.find('svg').exists()).toBe(true);
  });

  it('点击分组节点后以该 groupId 重新查询', async () => {
    const search = vi.fn(
      async (_query: SelectorQuery): Promise<SelectorPage> => ({
        rows: [],
        total: 0,
      }),
    );
    const wrapper = mountDialog({
      source: makeSource({
        groups: async () => [
          { key: 'g1', label: '研发部' },
          { key: 'g2', label: '市场部' },
        ],
        search,
      }),
    });
    await flushPromises();

    const nodes = wrapper.findAll('.ant-tree-node-content-wrapper');
    expect(nodes).toHaveLength(2);
    const secondNode = nodes.at(1);
    if (!secondNode) {
      throw new Error('缺少第二个分组节点');
    }
    await secondNode.trigger('click');
    await flushPromises();

    expect(search.mock.calls.at(-1)?.[0]).toMatchObject({ groupId: 'g2' });
  });
});

describe('SelectorDialog 提交链路', () => {
  it('确认后抛出 finish 并关闭', async () => {
    const wrapper = mountDialog({ initialKeys: ['1'] });
    await flushPromises();

    await okButton(wrapper).trigger('click');
    await flushPromises();

    expect(wrapper.emitted('finish')?.[0]).toEqual([
      [{ key: '1', label: '甲' }],
      ['1'],
    ]);
    expect(wrapper.emitted('update:open')?.[0]).toEqual([false]);
  });

  it('beforeSubmit 返回 false 时保持打开', async () => {
    const beforeSubmit = vi.fn(() => false);
    const wrapper = mountDialog({ beforeSubmit, initialKeys: ['1'] });
    await flushPromises();

    await okButton(wrapper).trigger('click');
    await flushPromises();

    expect(beforeSubmit).toHaveBeenCalledWith([{ key: '1', label: '甲' }]);
    expect(wrapper.emitted('finish')).toBeUndefined();
    expect(wrapper.emitted('update:open')).toBeUndefined();
  });

  it('submitHandler 返回 false 时保持打开', async () => {
    const wrapper = mountDialog({
      initialKeys: ['1'],
      submitHandler: vi.fn(async () => false),
    });
    await flushPromises();

    await okButton(wrapper).trigger('click');
    await flushPromises();

    expect(wrapper.emitted('finish')).toBeUndefined();
  });

  it('labels 覆盖默认标题与确认文案', async () => {
    const wrapper = mountDialog({
      labels: { confirm: '导入', title: '选择待导入文档' },
    });
    await flushPromises();

    expect(wrapper.find('.ant-modal-title').text()).toBe('选择待导入文档');
    // antdv 会在两个汉字之间插入空格，断言前先去掉空白
    expect(okButton(wrapper).text().replaceAll(/\s/g, '')).toBe('导入');
  });
});

describe('SelectorDialog 降级', () => {
  it('查询命中 403 时抛出 degrade 并关闭', async () => {
    const wrapper = mountDialog({
      source: makeSource({
        async search() {
          throw Object.assign(new Error('无权访问'), { status: 403 });
        },
      }),
    });
    await flushPromises();

    expect(wrapper.emitted('degrade')).toHaveLength(1);
    expect(wrapper.emitted('update:open')?.[0]).toEqual([false]);
  });
});

describe('SelectorDialog 候选表格布局', () => {
  it('Spin 包裹层参与伸缩链，表体随容器伸展并按需滚动', async () => {
    const wrapper = mount(SelectorDialog, {
      attachTo: document.body,
      global: { plugins: [i18n], stubs: { teleport: true } },
      props: { open: true, source: makeSource(), mode: 'multiple' },
    });
    await flushPromises();

    // antdv-next 的 Spin 根节点是 .ant-spin；漏掉它表格会按内容高度收缩、底部留白
    const spin = wrapper.find('.selector__candidate-table > .ant-spin');
    const spinStyle = getComputedStyle(spin.element as HTMLElement);
    expect(spinStyle.display).toBe('flex');
    expect(spinStyle.flexGrow).toBe('1');

    const bodyStyle = getComputedStyle(
      wrapper.find('.ant-table-body').element as HTMLElement,
    );
    expect(bodyStyle.maxHeight).toBe('none');
    expect(bodyStyle.overflowY).toBe('auto');

    wrapper.unmount();
  });
});
