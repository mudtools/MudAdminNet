import { flushPromises, mount } from '@vue/test-utils';
import { h, nextTick } from 'vue';
import { createI18n } from 'vue-i18n';

import { Dropdown, Modal } from 'antdv-next';
import { describe, expect, it, vi } from 'vitest';

import { CardActions, EntityCard, EntityCardField, TagOverflowGroup } from '..';

const i18n = createI18n({
  legacy: false,
  locale: 'zh-CN',
  messages: {
    'zh-CN': {
      pages: {
        common: {
          cancel: '取消',
          confirm: '确认',
          more: '更多',
        },
      },
    },
  },
  missingWarn: false,
});

const globalConfig = { plugins: [i18n] };

describe('EntityCard', () => {
  it('身份行位于标签之前，corner 在身份行右侧，底部为 meta 与 actions 吸底组', () => {
    const wrapper = mount(EntityCard, {
      global: globalConfig,
      props: {
        description: '卡片描述',
        metaLabelWidth: '88px',
        title: '模型名称',
      },
      slots: {
        actions: () => h('button', { class: 'action-slot' }, '编辑'),
        corner: () => h('span', { class: 'corner-slot' }, '默认'),
        meta: () =>
          h(EntityCardField, { label: '端点', text: 'https://api.test' }),
        tags: () => h('span', { class: 'tag-slot' }, '启用'),
      },
    });

    const root = wrapper.get('.flex.h-full.flex-col');
    const children = Array.from(root.element.children);
    const identityIndex = children.findIndex((node) =>
      node.contains(wrapper.find('.corner-slot').element),
    );
    const tagsIndex = children.findIndex((node) =>
      node.contains(wrapper.find('.tag-slot').element),
    );
    expect(identityIndex).toBeGreaterThanOrEqual(0);
    expect(tagsIndex).toBeGreaterThan(identityIndex);

    const cornerWrapper = wrapper.get('.corner-slot').element.parentElement;
    expect(cornerWrapper?.className).toContain('ml-auto');

    const bottomGroup = wrapper.get('.mt-auto');
    expect(bottomGroup.text()).toContain('端点');
    expect(bottomGroup.text()).toContain('编辑');
    expect(bottomGroup.find('.action-slot').exists()).toBe(true);

    const metaContainer = bottomGroup.element.children[0] as HTMLElement;
    expect(metaContainer.getAttribute('style')).toContain(
      '--entity-card-label-width: 88px',
    );

    expect(wrapper.findAll('[aria-hidden="true"]')).toHaveLength(0);
    expect(wrapper.find('span.absolute.rounded-full').exists()).toBe(false);
  });

  it('EntityCardField 通过 CSS 变量分列并保留文本提示', () => {
    const wrapper = mount(EntityCard, {
      global: globalConfig,
      props: { title: '卡片', metaLabelWidth: '96px' },
      slots: {
        meta: () =>
          h(EntityCardField, {
            label: '端点',
            mono: true,
            text: 'https://api.test',
          }),
      },
    });

    const field = wrapper.get('.grid');
    expect(field.attributes('style')).toContain(
      'grid-template-columns: var(--entity-card-label-width, 72px) minmax(0, 1fr)',
    );
    const value = field.findAll('span').at(1) ?? field.find('span');
    expect(value.classes()).toContain('truncate');
    expect(value.classes()).toContain('font-mono');
    expect(value.attributes('title')).toBe('https://api.test');
  });
});

describe('TagOverflowGroup', () => {
  it('超过上限时只平铺 max 个标签并显示 +N 浮层', async () => {
    const items = [
      { key: 'a', label: '甲' },
      { key: 'b', label: '乙' },
      { key: 'c', label: '丙' },
      { color: 'blue', key: 'd', label: '丁' },
      { color: 'red', key: 'e', label: '戊' },
    ];
    const wrapper = mount(TagOverflowGroup, {
      attachTo: document.body,
      props: { items, max: 3 },
    });

    expect(wrapper.text()).toContain('甲');
    expect(wrapper.text()).toContain('乙');
    expect(wrapper.text()).toContain('丙');
    expect(wrapper.text()).toContain('+2');
    expect(wrapper.text()).not.toContain('丁');

    const trigger = wrapper
      .findAll('span')
      .find((node) => node.text().trim() === '+2');
    expect(trigger).toBeDefined();
    await trigger?.trigger('click');
    await flushPromises();
    await nextTick();
    expect(document.body.textContent).toContain('丁');
    expect(document.body.textContent).toContain('戊');
    wrapper.unmount();
  });

  it('标签不足上限时不显示 +N', () => {
    const wrapper = mount(TagOverflowGroup, {
      props: {
        items: [
          { key: 'a', label: '甲' },
          { key: 'b', label: '乙' },
        ],
        max: 3,
      },
    });
    expect(wrapper.text()).toContain('甲');
    expect(wrapper.text()).not.toContain('+');
  });
});

describe('CardActions', () => {
  it('平铺不超过 maxInline-1 个，其余动作收进更多菜单且过滤隐藏项', () => {
    const actions = [
      { key: 'a', label: '动作A', onClick: vi.fn() },
      { disabled: true, key: 'b', label: '动作B', onClick: vi.fn() },
      { key: 'c', label: '动作C', onClick: vi.fn() },
      { key: 'd', label: '动作D', onClick: vi.fn() },
      { hidden: true, key: 'e', label: '动作E', onClick: vi.fn() },
      { danger: true, key: 'f', label: '动作F', onClick: vi.fn() },
    ];
    const wrapper = mount(CardActions, {
      global: globalConfig,
      props: { items: actions },
    });

    const buttons = wrapper.findAll('button');
    expect(buttons.map((item) => item.text().trim())).toEqual([
      '动作A',
      '动作B',
      '更多',
    ]);
    expect(wrapper.text()).not.toContain('动作E');

    const dropdown = wrapper.findComponent(Dropdown);
    const menu = dropdown.props('menu') as {
      items: { danger?: boolean; disabled?: boolean; key: string }[];
    };
    expect(menu.items.map((item) => item.key)).toEqual(['c', 'd', 'f']);
    expect(menu.items[2]?.danger).toBe(true);
  });

  it('点击动作执行回调，配置确认标题的动作先确认后执行', async () => {
    const onClick = vi.fn();
    const remove = vi.fn();
    const confirmSpy = vi
      .spyOn(Modal, 'confirm')
      .mockImplementation((() => undefined) as never);

    const wrapper = mount(CardActions, {
      global: globalConfig,
      props: {
        items: [
          { key: 'edit', label: '编辑', onClick },
          {
            confirmContent: '确认删除该条记录？',
            confirmTitle: '删除确认',
            danger: true,
            key: 'delete',
            label: '删除',
            onClick: remove,
          },
        ],
      },
    });

    const buttons = wrapper.findAll('button');
    await buttons[0]?.trigger('click');
    expect(onClick).toHaveBeenCalledTimes(1);

    await buttons[1]?.trigger('click');
    expect(remove).not.toHaveBeenCalled();
    expect(confirmSpy).toHaveBeenCalledTimes(1);
    const options = confirmSpy.mock.calls[0]?.[0] as {
      content: string;
      okType: string;
      onOk: () => Promise<void>;
      title: string;
    };
    expect(options.title).toBe('删除确认');
    expect(options.content).toBe('确认删除该条记录？');
    expect(options.okType).toBe('danger');
    await options.onOk();
    expect(remove).toHaveBeenCalledTimes(1);
    confirmSpy.mockRestore();
  });

  it('溢出菜单项点击同样支持确认后执行', async () => {
    const remove = vi.fn();
    const confirmSpy = vi
      .spyOn(Modal, 'confirm')
      .mockImplementation((() => undefined) as never);
    const wrapper = mount(CardActions, {
      global: globalConfig,
      props: {
        items: [
          { key: 'a', label: 'A', onClick: vi.fn() },
          { key: 'b', label: 'B', onClick: vi.fn() },
          { confirmTitle: '删除', key: 'c', label: 'C', onClick: vi.fn() },
          {
            confirmContent: '确认删除？',
            confirmTitle: '删除',
            danger: true,
            key: 'delete',
            label: '删除',
            onClick: remove,
          },
        ],
      },
    });

    const menu = wrapper.findComponent(Dropdown).props('menu') as {
      onClick: (info: { key: string }) => void;
    };
    menu.onClick({ key: 'delete' });
    expect(confirmSpy).toHaveBeenCalledTimes(1);
    const options = confirmSpy.mock.calls[0]?.[0] as {
      onOk: () => Promise<void>;
    };
    await options.onOk();
    expect(remove).toHaveBeenCalledTimes(1);
    confirmSpy.mockRestore();
  });
});
