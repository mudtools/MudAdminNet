import { mount } from '@vue/test-utils';
import { ref } from 'vue';

import { afterEach, describe, expect, it, vi } from 'vitest';

import MudBizDrawer from '../biz-drawer/biz-drawer.vue';
import MudFormDialog from '../form-dialog/form-dialog.vue';

const setUiStyle = vi.fn();
const currentUiStyle = ref('chrome');

vi.mock('@mud/core/preferences', () => ({
  usePreferences: () => ({
    setUiStyle: (key: string) => {
      currentUiStyle.value = key;
      setUiStyle(key);
    },
    uiStyle: currentUiStyle,
  }),
}));

const LABELS: Record<string, string> = {
  'preferences.theme.uiStyle.chrome': '谷歌',
  'preferences.theme.uiStyle.plain': '朴素',
  'preferences.theme.uiStyle.card': '卡片',
  'preferences.theme.uiStyle.brisk': '轻快',
  'preferences.theme.uiStyle.stylePreview': '风格预览',
};

vi.mock('@mud/ui/locales', () => ({
  useI18n: () => ({
    t: (key: string) => LABELS[key] ?? key,
  }),
}));

vi.mock('../modal', () => ({
  VbenModal: {
    name: 'ModalStub',
    props: ['title', 'width', 'style'],
    template: `
      <div class="modal-stub" :data-width="width" :data-top="(Array.isArray(style) ? style[0] : style)?.top">
        <header class="h"><slot name="title" /><span class="hx"><slot name="header-extra" /></span></header>
        <main class="b"><slot /></main>
        <footer class="f"><slot name="prepend-footer" /><slot name="footer" /></footer>
      </div>
    `,
  },
}));

vi.mock('../drawer', () => ({
  VbenDrawer: {
    name: 'DrawerStub',
    props: ['size', 'placement', 'title', 'description', 'styles', 'classes'],
    template: `
      <div class="drawer-stub" :data-size="size" :data-place="placement" :data-desc="description" :data-classes="JSON.stringify(classes)" :data-wrapper="JSON.stringify(styles?.wrapper)">
        <header class="h"><slot name="title" /><span class="hx"><slot name="extra" /></span></header>
        <main class="b"><slot /></main>
        <footer class="f"><slot name="prepend-footer" /><slot name="footer" /></footer>
      </div>
    `,
  },
}));

const wrappers: Array<{ unmount: () => void }> = [];

function track<T extends { unmount: () => void }>(wrapper: T): T {
  wrappers.push(wrapper);
  return wrapper;
}

afterEach(() => {
  for (const wrapper of wrappers.splice(0)) wrapper.unmount();
  setUiStyle.mockClear();
  currentUiStyle.value = 'chrome';
});

describe('MudFormDialog', () => {
  it('默认 600 宽与 72px 顶部留白，主副标题分行且 header-extra 位于标题栏而非正文', () => {
    const wrapper = track(
      mount(MudFormDialog, {
        props: { title: '新增用户', subtitle: '带星号必填' },
        slots: {
          default: '<div class="body-marker">正文</div>',
          'header-extra': '<button class="extra-btn">标记</button>',
        },
      }),
    );

    const root = wrapper.get('.modal-stub');
    expect(root.attributes('data-width')).toBe('600');
    expect(root.attributes('data-top')).toBe('72px');
    expect(wrapper.get('.h').text()).toContain('新增用户');
    expect(wrapper.get('.h').text()).toContain('带星号必填');
    expect(wrapper.find('.h .hx .extra-btn').exists()).toBe(true);
    expect(wrapper.get('.b').find('.extra-btn').exists()).toBe(false);
    expect(wrapper.findAll('.mud-style-preview-btn')).toHaveLength(0);
  });

  it('风格预览条展示本地化文案，点击切换全局风格且不关闭弹窗', async () => {
    const wrapper = track(
      mount(MudFormDialog, {
        props: { showStylePreview: true },
      }),
    );

    const buttons = wrapper.findAll('.mud-style-preview-btn');
    expect(buttons.map((b) => b.text())).toEqual([
      '谷歌',
      '朴素',
      '卡片',
      '轻快',
    ]);
    expect(buttons[0]?.attributes('title')).toBe('谷歌');

    await buttons[1]?.trigger('click');
    expect(setUiStyle).toHaveBeenCalledWith('plain');
    expect(buttons[1]?.classes()).toContain('is-active');
    expect(wrapper.find('.modal-stub').exists()).toBe(true);
  });
});

describe('MudBizDrawer', () => {
  it('左右方向通过 size 传宽、限制 maxWidth 94vw，副标题透传 description', () => {
    const wrapper = track(
      mount(MudBizDrawer, {
        props: { title: '配置', subtitle: '副标题', width: 680 },
      }),
    );

    const root = wrapper.get('.drawer-stub');
    expect(root.attributes('data-size')).toBe('680');
    expect(root.attributes('data-place')).toBe('right');
    expect(root.attributes('data-desc')).toBe('副标题');
    expect(JSON.parse(root.attributes('data-wrapper') ?? '{}')).toEqual({
      maxWidth: '94vw',
    });
    expect(JSON.parse(root.attributes('data-classes') ?? '{}')).toEqual({
      section: 'mud-biz-drawer',
    });
  });

  it('上下方向固定高 486、宽铺满且不被 max-width 卡住', () => {
    const wrapper = track(
      mount(MudBizDrawer, {
        props: { placement: 'top', width: 420 },
      }),
    );

    const root = wrapper.get('.drawer-stub');
    expect(root.attributes('data-size')).toBe('486');
    expect(JSON.parse(root.attributes('data-wrapper') ?? '{}')).toMatchObject({
      width: '100%',
      maxWidth: '100vw',
      maxHeight: '88vh',
    });
  });

  it('header-extra 映射到抽屉 extra 区，预览按钮文案本地化并切换风格', async () => {
    const wrapper = track(
      mount(MudBizDrawer, {
        props: { showStylePreview: true },
        slots: { 'header-extra': '<span class="dw-extra">转对话框</span>' },
      }),
    );

    expect(wrapper.find('.h .hx .dw-extra').exists()).toBe(true);
    expect(wrapper.get('.b').find('.dw-extra').exists()).toBe(false);

    const buttons = wrapper.findAll('.mud-style-preview-btn');
    expect(buttons.map((b) => b.text())).toEqual([
      '谷歌',
      '朴素',
      '卡片',
      '轻快',
    ]);
    await buttons[3]?.trigger('click');
    expect(setUiStyle).toHaveBeenCalledWith('brisk');
  });
});
