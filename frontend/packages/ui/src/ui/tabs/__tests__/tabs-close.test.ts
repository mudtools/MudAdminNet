import type { TabDefinition } from '@mud/stores';

import { mount } from '@vue/test-utils';

import { describe, expect, it, vi } from 'vitest';

import TabsChrome from '../components/tabs-chrome/tabs.vue';
import Tabs from '../components/tabs/tabs.vue';

vi.mock('@mud/ui/adapter', () => ({
  VbenContextMenu: {
    name: 'VbenContextMenuStub',
    template: '<div><slot /></div>',
  },
  VbenIcon: {
    name: 'VbenIconStub',
    props: ['icon'],
    template: '<i class="icon-stub" />',
  },
}));

vi.mock('@mud/ui/icons', () => ({
  Pin: { name: 'PinStub', template: '<svg />' },
  X: { name: 'XStub', template: '<svg />' },
}));

function makeTabs(): TabDefinition[] {
  return [
    {
      fullPath: '/overview',
      key: '/overview',
      meta: {
        affixTab: true,
        icon: 'lucide:grid',
        tabClosable: false,
        title: '概览',
      },
      name: 'Overview',
      path: '/overview',
    },
    {
      fullPath: '/document/tag',
      key: '/document/tag',
      meta: { icon: 'lucide:tag', title: '文档标签' },
      name: 'DocumentTag',
      path: '/document/tag',
    },
    {
      fullPath: '/document/list',
      key: '/document/list',
      meta: { icon: 'lucide:file', title: '文档分类' },
      name: 'DocumentCategory',
      path: '/document/list',
    },
  ] as unknown as TabDefinition[];
}

const isShown = (el: Element) => (el as HTMLElement).style.display !== 'none';

describe('标签项关闭与固定图标结构', () => {
  for (const [name, Comp] of [
    ['TabsChrome', TabsChrome],
    ['Tabs', Tabs],
  ] as const) {
    it(`${name} 固定标签常显图钉、非固定标签保留关闭占位，图标与字号类对齐原型`, () => {
      const wrapper = mount(Comp, {
        props: {
          active: '/document/tag',
          showIcon: true,
          tabs: makeTabs(),
          uiStyle: name === 'TabsChrome' ? 'chrome' : 'card',
        },
      });
      const items = wrapper.findAll('[data-tab-item="true"]');
      expect(items).toHaveLength(3);
      const affix = items.at(0);
      const activeLeaf = items.at(1);
      if (!affix || !activeLeaf) {
        throw new Error('缺少标签项');
      }
      expect(isShown(affix.find('.tab-pin-action').element)).toBe(true);
      expect(isShown(affix.find('.tab-close-action').element)).toBe(false);

      expect(activeLeaf.classes()).toContain('is-active');
      expect(isShown(activeLeaf.find('.tab-close-action').element)).toBe(true);
      expect(activeLeaf.find('.tab-item-icon').classes()).toContain(
        'size-[13px]',
      );
      expect(activeLeaf.find('span.flex-1').classes()).toContain(
        'text-[12.5px]',
      );
    });
  }
});
