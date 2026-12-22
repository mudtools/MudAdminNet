import { mount } from '@vue/test-utils';

import { describe, expect, it } from 'vitest';

import { Page } from '..';

describe('page.vue', () => {
  it('renders title when passed', () => {
    const wrapper = mount(Page, {
      props: {
        title: 'Test Title',
      },
    });

    expect(wrapper.text()).toContain('Test Title');
  });

  it('renders icon when passed', () => {
    const wrapper = mount(Page, {
      props: {
        icon: 'icon-[lucide--inbox]',
        title: 'Test Title',
      },
    });

    const icon = wrapper.find('span[aria-hidden="true"]');
    expect(icon.exists()).toBe(true);
    expect(icon.classes()).toContain('icon-[lucide--inbox]');
  });

  it('renders description when passed', () => {
    const wrapper = mount(Page, {
      props: {
        description: 'Test Description',
      },
    });

    expect(wrapper.text()).toContain('Test Description');
  });

  it('renders default slot content', () => {
    const wrapper = mount(Page, {
      slots: {
        default: '<p>Default Slot Content</p>',
      },
    });

    expect(wrapper.html()).toContain('<p>Default Slot Content</p>');
  });

  it('renders footer slot when provided', () => {
    const wrapper = mount(Page, {
      slots: {
        footer: '<p>Footer Slot Content</p>',
      },
    });

    expect(wrapper.html()).toContain('Footer Slot Content');
  });

  it('applies the custom contentClass', () => {
    const wrapper = mount(Page, {
      props: {
        contentClass: 'custom-class',
      },
    });

    const contentDiv = wrapper.find('.custom-class');
    expect(contentDiv.classes()).toContain('p-3');
  });

  it('applies extraClass to the header extra wrapper', () => {
    const wrapper = mount(Page, {
      props: {
        extraClass: 'custom-extra',
        title: 'Test Title',
      },
      slots: {
        extra: '<span>Extra Slot</span>',
      },
    });

    const extra = wrapper.find('.custom-extra');
    expect(extra.exists()).toBe(true);
    expect(extra.text()).toContain('Extra Slot');
  });

  it('does not render title prop if title slot is provided', () => {
    const wrapper = mount(Page, {
      props: {
        title: 'Test Title',
      },
      slots: {
        title: '<p>Title Slot Content</p>',
      },
    });

    expect(wrapper.text()).toContain('Title Slot Content');
    expect(wrapper.html()).not.toContain('Test Title');
  });
});
