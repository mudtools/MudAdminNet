import { mount } from '@vue/test-utils';
import { createI18n } from 'vue-i18n';

import { ZH_CORE_MESSAGES } from '@mud/foundation/i18n/zh-core-messages';
import { Table } from 'antdv-next';
import { describe, expect, it } from 'vitest';

import { DataTable } from '..';

const i18n = createI18n({
  legacy: false,
  locale: 'zh-CN',
  messages: { 'zh-CN': ZH_CORE_MESSAGES },
  missingWarn: false,
});
const globalConfig = { plugins: [i18n] };

const columns = [{ dataIndex: 'name', key: 'name', title: '名称' }];
const dataSource = [{ id: '1', name: '示例文档' }];

describe('data-table.vue', () => {
  it('渲染表头与数据行', () => {
    const wrapper = mount(DataTable, {
      props: { columns, dataSource },
      global: globalConfig,
    });

    expect(wrapper.text()).toContain('名称');
    expect(wrapper.text()).toContain('示例文档');
  });

  it('默认开启自适应高度，表体按 100% 高度滚动', () => {
    const wrapper = mount(DataTable, {
      props: { columns, dataSource },
      global: globalConfig,
    });

    expect(wrapper.find('.data-table-auto').exists()).toBe(true);
    expect(wrapper.findComponent(Table).props('scroll')).toEqual({ y: '100%' });
  });

  it('关闭自适应高度时不再限制表体高度', () => {
    const wrapper = mount(DataTable, {
      props: { autoHeight: false, columns, dataSource },
      global: globalConfig,
    });

    expect(wrapper.find('.data-table-auto').exists()).toBe(false);
    expect(wrapper.findComponent(Table).props('scroll')).toEqual({});
  });

  it('空数据展示统一文案', () => {
    const wrapper = mount(DataTable, {
      props: { columns, dataSource: [] },
      global: globalConfig,
    });

    expect(wrapper.text()).toContain('暂无数据');
  });

  it('分页总数文案走 i18n', () => {
    const rows = Array.from({ length: 15 }, (_, index) => ({
      id: String(index + 1),
      name: `文档${index + 1}`,
    }));
    const wrapper = mount(DataTable, {
      props: { columns, dataSource: rows },
      global: globalConfig,
    });

    expect(wrapper.text()).toContain('共 15 条');
  });
});
