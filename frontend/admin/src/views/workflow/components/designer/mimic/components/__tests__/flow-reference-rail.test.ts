import { mount } from '@vue/test-utils';

import { deriveFieldDescriptor } from '@mud/workflow/core';
import { beforeEach, describe, expect, it } from 'vitest';

import FlowReferenceRail from '../FlowReferenceRail.vue';

const amount = deriveFieldDescriptor({
  field: 'amount',
  path: 'amount',
  title: '金额',
  type: 'inputNumber',
});

function mountRail() {
  return mount(FlowReferenceRail, {
    props: { descriptors: [amount], isDesktop: true },
    shallow: true,
  });
}

function buttonAt(view: ReturnType<typeof mountRail>, index: number) {
  const button = view.findAll('button')[index];
  if (!button) throw new Error(`缺少第 ${index} 个按钮`);
  return button;
}

describe('FlowReferenceRail', () => {
  beforeEach(() => {
    localStorage.clear();
  });

  it('默认收起，只占窄条并提供展开入口', () => {
    const view = mountRail();
    expect(buttonAt(view, 0).attributes('aria-label')).toBe('展开字段栏');
    expect(view.text()).not.toContain('收起字段栏');
  });

  it('点击后展开，入口切换为收起', async () => {
    const view = mountRail();
    await buttonAt(view, 0).trigger('click');
    expect(buttonAt(view, 0).attributes('aria-label')).toBe('收起字段栏');
  });

  it('展开状态写入本地存储，重新挂载后保持', async () => {
    const first = mountRail();
    await buttonAt(first, 0).trigger('click');
    expect(localStorage.getItem('workflow-designer:field-rail')).toBe('0');
    const second = mountRail();
    expect(buttonAt(second, 0).attributes('aria-label')).toBe('收起字段栏');
  });
});
