import { flushPromises, mount } from '@vue/test-utils';
import { h } from 'vue';
import { createI18n } from 'vue-i18n';

import { Pagination } from 'antdv-next';
import { describe, expect, it } from 'vitest';

import { CardViewPanel } from '..';

const i18n = createI18n({
  legacy: false,
  locale: 'zh-CN',
  messages: {
    'zh-CN': {
      pages: {
        common: {
          clearFilters: '清空筛选',
          loadFailed: '加载失败',
          noData: '暂无数据',
          noFilteredResults: '未找到符合筛选条件的结果',
          refreshFailed: '刷新失败，当前展示上次数据',
          retry: '重试',
          totalCount: '共 {total} 条',
        },
      },
    },
  },
  missingWarn: false,
});

const globalConfig = { plugins: [i18n] };

interface Row {
  id: string;
  name: string;
}

const cardSlot = {
  default: ({ record }: { record: Row }) =>
    h('div', { class: 'panel-card' }, record.name),
};

describe('CardViewPanel', () => {
  it('首屏加载渲染骨架屏，数量不超过 12', () => {
    const wrapper = mount(CardViewPanel, {
      global: globalConfig,
      props: { pageSize: 24, rows: [], status: 'loading' },
    });
    expect(wrapper.findAll('[data-testid="card-skeleton"]')).toHaveLength(12);
    expect(wrapper.find('[data-testid="card-empty"]').exists()).toBe(false);
  });

  it('首屏错误展示错误文案与重试按钮并触发 retry', async () => {
    const wrapper = mount(CardViewPanel, {
      global: globalConfig,
      props: {
        errorMessage: 'AI 工具清单加载失败',
        rows: [],
        status: 'error',
      },
    });
    const error = wrapper.get('[data-testid="card-error"]');
    expect(error.text()).toContain('AI 工具清单加载失败');
    await error.get('button').trigger('click');
    expect(wrapper.emitted('retry')).toHaveLength(1);
  });

  it('已有快照刷新失败时保留卡片并展示可关闭警示条', async () => {
    const wrapper = mount(CardViewPanel, {
      global: globalConfig,
      props: {
        rows: [{ id: '1', name: '卡片一' }],
        status: 'error',
        total: 1,
      },
      slots: cardSlot,
    });

    expect(wrapper.findAll('.panel-card')).toHaveLength(1);
    const banner = wrapper.get('[data-testid="card-refresh-error"]');
    expect(banner.text()).toContain('刷新失败');
    await banner.findAll('button')[0]?.trigger('click');
    expect(wrapper.emitted('retry')).toHaveLength(1);

    await banner.findAll('button')[1]?.trigger('click');
    expect(wrapper.find('[data-testid="card-refresh-error"]').exists()).toBe(
      false,
    );
  });

  it('筛选无结果显示专用空态并可清空筛选', async () => {
    const wrapper = mount(CardViewPanel, {
      global: globalConfig,
      props: { filtered: true, rows: [], status: 'success' },
    });

    const empty = wrapper.get('[data-testid="card-filtered-empty"]');
    expect(empty.text()).toContain('未找到符合筛选条件的结果');
    const clearButton = empty
      .findAll('button')
      .find((item) => item.text().includes('清空筛选'));
    expect(clearButton).toBeDefined();
    await clearButton?.trigger('click');
    expect(wrapper.emitted('clearFilters')).toHaveLength(1);
  });

  it('初始无数据展示 emptyText 或默认文案', () => {
    const wrapper = mount(CardViewPanel, {
      global: globalConfig,
      props: {
        emptyText: '暂无工具',
        rows: [],
        status: 'success',
      },
    });
    const empty = wrapper.get('[data-testid="card-empty"]');
    expect(empty.text()).toContain('暂无工具');
    expect(empty.find('button').exists()).toBe(false);
  });

  it('渲染卡片、顶部扩展区并展示总数', () => {
    const wrapper = mount(CardViewPanel, {
      global: globalConfig,
      props: {
        pageNum: 1,
        pageSize: 12,
        rows: [
          { id: '1', name: '卡片一' },
          { id: '2', name: '卡片二' },
        ],
        status: 'success',
        total: 30,
      },
      slots: {
        ...cardSlot,
        header: () => h('span', { class: 'panel-header' }, '结果统计'),
      },
    });

    expect(wrapper.find('.panel-header').text()).toBe('结果统计');
    expect(wrapper.findAll('.panel-card').map((item) => item.text())).toEqual([
      '卡片一',
      '卡片二',
    ]);
    expect(wrapper.text()).toContain('共 30 条');
    expect(wrapper.findComponent(Pagination).props('total')).toBe(30);
  });

  it('翻页与改页大小分别 emit 正确事件，改页大小同时回到第 1 页', async () => {
    const wrapper = mount(CardViewPanel, {
      global: globalConfig,
      props: {
        pageNum: 2,
        pageSize: 12,
        rows: [{ id: '1', name: '卡片一' }],
        status: 'success',
        total: 40,
      },
      slots: cardSlot,
    });

    const pagination = wrapper.findComponent(Pagination);
    pagination.vm.$emit('change', 3, 12);
    await flushPromises();
    expect(wrapper.emitted('update:pageNum')).toEqual([[3]]);

    pagination.vm.$emit('showSizeChange', 2, 24);
    await flushPromises();
    expect(wrapper.emitted('update:pageSize')).toEqual([[24]]);
    expect(wrapper.emitted('update:pageNum')).toEqual([[3], [1]]);
  });

  it('hideOnSinglePage 为 true 且总数不超过一页时隐藏分页器', () => {
    const wrapper = mount(CardViewPanel, {
      global: globalConfig,
      props: {
        hideOnSinglePage: true,
        pageSize: 12,
        rows: [{ id: '1', name: '卡片一' }],
        status: 'success',
        total: 1,
      },
      slots: cardSlot,
    });
    expect(wrapper.findComponent(Pagination).exists()).toBe(false);
  });

  it('静默刷新时保留卡片并显示细进度条', () => {
    const wrapper = mount(CardViewPanel, {
      global: globalConfig,
      props: {
        refreshing: true,
        rows: [{ id: '1', name: '卡片一' }],
        status: 'success',
        total: 1,
      },
      slots: cardSlot,
    });
    expect(wrapper.find('[data-testid="card-refreshing"]').exists()).toBe(true);
    expect(wrapper.findAll('.panel-card')).toHaveLength(1);
  });
});
