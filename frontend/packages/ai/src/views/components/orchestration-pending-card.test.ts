import type { AiPendingAction } from '@mud/contracts/ai';

import { mount } from '@vue/test-utils';

import { describe, expect, it } from 'vitest';

import OrchestrationPendingCard from './orchestration-pending-card.vue';

function build(overrides: Partial<AiPendingAction> = {}): AiPendingAction {
  return {
    id: 'p-1',
    title: '补充信息',
    format: 'docx',
    summary: '请填写后续节点所需字段。',
    actionKind: 'user_fillup',
    detailsJson: null,
    runId: 7,
    nodeId: 'f',
    requiredFields: ['email'],
    ...overrides,
  };
}

/** 按文案定位按钮，缺失即抛错，避免非空断言或静默跳过。 */
function buttonBy(wrapper: ReturnType<typeof mount>, text: string) {
  const node = wrapper
    .findAll('button')
    .find((item) => item.text().replace(/\s+/g, '').includes(text));
  if (!node) {
    throw new Error(`缺少按钮：${text}`);
  }
  return node;
}

const formSchema = JSON.stringify({
  properties: {
    amount: { type: 'number', title: '金额' },
    email: { type: 'string', title: '邮箱' },
    note: { type: 'string', title: '备注' },
  },
  required: ['email'],
});

describe('OrchestrationPendingCard', () => {
  it('审批类渲染批准与驳回，批准提交通过结论', async () => {
    const wrapper = mount(OrchestrationPendingCard, {
      props: { action: build({ actionKind: 'approval' }) },
    });

    const text = wrapper.text();
    expect(text).toContain('待审批');
    expect(wrapper.find('input').exists()).toBe(false);

    await buttonBy(wrapper, '驳回').trigger('click');
    expect(wrapper.emitted('reject')).toHaveLength(1);
    expect(wrapper.emitted('confirm')).toBeUndefined();

    await buttonBy(wrapper, '批准').trigger('click');
    expect(wrapper.emitted('confirm')).toEqual([[{ approved: true }]]);
  });

  it('填表类按_schema_渲染字段并在必填未填时禁用提交', async () => {
    const wrapper = mount(OrchestrationPendingCard, {
      props: { action: build({ formSchemaJson: formSchema }) },
    });

    expect(wrapper.text()).toContain('待填表');
    expect(wrapper.findAll('label')).toHaveLength(3);

    const submit = wrapper
      .findAll('button')
      .find((node) => node.text().includes('提交'));
    expect(submit?.attributes('disabled')).toBeDefined();

    const email = wrapper
      .findAll('input')
      .find((node) => node.attributes('type') === 'text');
    await email?.setValue('a@b.c');

    expect(submit?.attributes('disabled')).toBeUndefined();
  });

  it('提交只回传用户可见字段，未填的非必填字段不进载荷', async () => {
    const wrapper = mount(OrchestrationPendingCard, {
      props: { action: build({ formSchemaJson: formSchema }) },
    });

    const inputs = wrapper.findAll('input');
    await inputs
      .find((node) => node.attributes('type') === 'number')
      ?.setValue('12');
    await inputs
      .find((node) => node.attributes('type') === 'text')
      ?.setValue('a@b.c');

    const submit = wrapper
      .findAll('button')
      .find((node) => node.text().includes('提交'));
    await submit?.trigger('click');

    expect(wrapper.emitted('confirm')).toEqual([
      [{ amount: 12, email: 'a@b.c' }],
    ]);
  });

  it('切换待办后重置草稿，不把上一条待办的输入带入新表单', async () => {
    const wrapper = mount(OrchestrationPendingCard, {
      props: { action: build({ formSchemaJson: formSchema }) },
    });
    const email = wrapper
      .findAll('input')
      .find((node) => node.attributes('type') === 'text');
    await email?.setValue('old@b.c');

    await wrapper.setProps({
      action: build({
        id: 'p-2',
        nodeId: 'g',
        runId: 8,
        formSchemaJson: formSchema,
      }),
    });

    const reset = wrapper
      .findAll('input')
      .find((node) => node.attributes('type') === 'text');
    expect((reset?.element as HTMLInputElement).value).toBe('');
    const submit = wrapper
      .findAll('button')
      .find((node) => node.text().includes('提交'));
    expect(submit?.attributes('disabled')).toBeDefined();
  });

  it('schema 声明默认值时回填草稿并允许直接提交默认值', async () => {
    const wrapper = mount(OrchestrationPendingCard, {
      props: {
        action: build({
          requiredFields: ['amount'],
          formSchemaJson: JSON.stringify({
            properties: {
              amount: { default: 5, title: '金额', type: 'number' },
              email: { title: '邮箱', type: 'string' },
            },
            required: ['amount'],
          }),
        }),
      },
    });

    const submit = wrapper
      .findAll('button')
      .find((node) => node.text().includes('提交'));
    expect(submit?.attributes('disabled')).toBeUndefined();
    await submit?.trigger('click');
    expect(wrapper.emitted('confirm')).toEqual([[{ amount: 5 }]]);
  });

  it('_schema_损坏时降级为无字段提示且仍可提交空载荷', async () => {
    const wrapper = mount(OrchestrationPendingCard, {
      props: { action: build({ formSchemaJson: '{不是合法 JSON' }) },
    });

    expect(wrapper.findAll('label')).toHaveLength(0);
    expect(wrapper.text()).toContain('该表单未声明字段');

    const submit = wrapper
      .findAll('button')
      .find((node) => node.text().includes('提交'));
    expect(submit?.attributes('disabled')).toBeUndefined();
    await submit?.trigger('click');
    expect(wrapper.emitted('confirm')).toEqual([[{}]]);
  });
});
