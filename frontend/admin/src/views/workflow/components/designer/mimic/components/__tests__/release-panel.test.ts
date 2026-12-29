import type { DesignerSaveBo } from '@mud/contracts/workflow';

import { flushPromises, mount } from '@vue/test-utils';

import { workflowDefinitionPublish } from '@/api/workflow/definition';
import { validateDesignerDefinition } from '@/api/workflow/designer';
import { createEmptyDocument, serializeDocument } from '@mud/workflow/core';
import { describe, expect, it, vi } from 'vitest';

import ReleasePanel from '../ReleasePanel.vue';

vi.mock('@/api/workflow/designer', () => ({
  validateDesignerDefinition: vi.fn(),
}));

vi.mock('@/api/workflow/definition', () => ({
  workflowDefinitionPublish: vi.fn(),
}));

function createPayload(): DesignerSaveBo {
  const document = createEmptyDocument();
  document.id = '1761400000000011500';
  return {
    definition: serializeDocument(document),
    expectedRevision: '7',
    form: { mode: 'none' },
  };
}

function createWrapper(payload = createPayload()) {
  return mount(ReleasePanel, {
    props: {
      canPublish: true,
      canPublishForm: true,
      dirty: false,
      disabled: false,
      issues: [],
      payload,
    },
  });
}

function preflightButton(wrapper: ReturnType<typeof createWrapper>) {
  const button = wrapper
    .findAll('button')
    .find((item) => item.text().includes('发布预检'));
  if (!button) throw new Error('未找到发布预检按钮');
  return button;
}

function publishButton(wrapper: ReturnType<typeof createWrapper>) {
  const button = wrapper
    .findAll('button')
    .find((item) => item.text().includes('确认发布'));
  if (!button) throw new Error('未找到确认发布按钮');
  return button;
}

describe('ReleasePanel', () => {
  it('预检通过后按精确 revision 和表单哈希发布', async () => {
    vi.mocked(validateDesignerDefinition).mockResolvedValue({
      issues: [],
      valid: true,
    });
    vi.mocked(workflowDefinitionPublish).mockResolvedValue(true);
    const payload = createPayload();
    payload.form = {
      expectedFormContentHash: 'sha256:abc',
      formId: '1761400000000011600',
      formVersionId: '1761400000000011601',
      mode: 'online',
    };
    const wrapper = createWrapper(payload);

    await preflightButton(wrapper).trigger('click');
    await flushPromises();
    expect(publishButton(wrapper).attributes('disabled')).toBeUndefined();

    await publishButton(wrapper).trigger('click');
    await flushPromises();

    expect(validateDesignerDefinition).toHaveBeenCalledWith(payload);
    expect(workflowDefinitionPublish).toHaveBeenCalledWith(
      '1761400000000011500',
      {
        expectedFormContentHash: 'sha256:abc',
        expectedRevision: '7',
      },
    );
    expect(wrapper.emitted('published')).toHaveLength(1);
    wrapper.unmount();
  });

  it('预检后载荷变化必须重新预检且不能发布', async () => {
    vi.mocked(validateDesignerDefinition).mockResolvedValue({
      issues: [],
      valid: true,
    });
    const wrapper = createWrapper();
    await preflightButton(wrapper).trigger('click');
    await flushPromises();
    expect(publishButton(wrapper).attributes('disabled')).toBeUndefined();

    await wrapper.setProps({
      payload: { ...createPayload(), expectedRevision: '8' },
    });
    expect(publishButton(wrapper).attributes('disabled')).toBeDefined();
    await publishButton(wrapper).trigger('click');
    expect(workflowDefinitionPublish).not.toHaveBeenCalled();
    wrapper.unmount();
  });

  it('未预检时提示先执行预检而非静默禁用', () => {
    const wrapper = createWrapper();
    expect(wrapper.text()).toContain('请先执行发布预检');
    expect(publishButton(wrapper).attributes('disabled')).toBeDefined();
    wrapper.unmount();
  });

  it('预检过期后提示重新预检', async () => {
    vi.mocked(validateDesignerDefinition).mockResolvedValue({
      issues: [],
      valid: true,
    });
    const wrapper = createWrapper();
    await preflightButton(wrapper).trigger('click');
    await flushPromises();
    expect(wrapper.text()).not.toContain('请重新预检');

    await wrapper.setProps({
      payload: { ...createPayload(), expectedRevision: '8' },
    });
    expect(wrapper.text()).toContain('设计或表单已变更');
    wrapper.unmount();
  });

  it('预检在途载荷变化时丢弃过期结果并恢复按钮状态', async () => {
    let resolveValidate!: (value: { issues: []; valid: boolean }) => void;
    vi.mocked(validateDesignerDefinition).mockReturnValue(
      new Promise<{ issues: []; valid: boolean }>((resolve) => {
        resolveValidate = resolve;
      }) as never,
    );
    const wrapper = createWrapper();
    await preflightButton(wrapper).trigger('click');
    expect(validateDesignerDefinition).toHaveBeenCalledTimes(1);

    await wrapper.setProps({
      payload: { ...createPayload(), expectedRevision: '8' },
    });
    resolveValidate({ issues: [], valid: true });
    await flushPromises();

    expect(preflightButton(wrapper).attributes('disabled')).toBeUndefined();
    expect(publishButton(wrapper).attributes('disabled')).toBeDefined();
    expect(wrapper.text()).toContain('请先执行发布预检');
    wrapper.unmount();
  });

  it('载荷不可构建时禁用预检并展示原因', () => {
    const wrapper = mount(ReleasePanel, {
      props: {
        canPublish: true,
        canPublishForm: true,
        dirty: false,
        disabled: false,
        issues: [],
        payload: null,
        payloadError:
          '定义级表单绑定错误：在线表单绑定必须同时指定 formId 与 formVersionId',
      },
    });
    expect(wrapper.text()).toContain('当前定义不完整，无法预检或发布');
    expect(preflightButton(wrapper).attributes('disabled')).toBeDefined();
    expect(publishButton(wrapper).attributes('disabled')).toBeDefined();
    wrapper.unmount();
  });

  it('服务端错误阻断发布而警告允许继续', async () => {
    vi.mocked(validateDesignerDefinition).mockResolvedValue({
      issues: [
        { level: 'warning', message: '存在提醒' },
        { level: 'error', message: '节点缺少办理人' },
      ],
      valid: false,
    });
    const wrapper = createWrapper();
    await preflightButton(wrapper).trigger('click');
    await flushPromises();

    expect(wrapper.text()).toContain('节点缺少办理人');
    expect(publishButton(wrapper).attributes('disabled')).toBeDefined();

    vi.mocked(validateDesignerDefinition).mockResolvedValue({
      issues: [{ level: 'warning', message: '存在提醒' }],
      valid: true,
    });
    await preflightButton(wrapper).trigger('click');
    await flushPromises();
    expect(publishButton(wrapper).attributes('disabled')).toBeUndefined();
    wrapper.unmount();
  });
});
