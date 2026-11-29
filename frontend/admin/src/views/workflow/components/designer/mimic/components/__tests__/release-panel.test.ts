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
      fields: [],
      issues: [],
      valid: true,
    });
    vi.mocked(workflowDefinitionPublish).mockResolvedValue(undefined);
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
      fields: [],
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

  it('服务端错误阻断发布而警告允许继续', async () => {
    vi.mocked(validateDesignerDefinition).mockResolvedValue({
      fields: [],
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
      fields: [],
      issues: [{ level: 'warning', message: '存在提醒' }],
      valid: true,
    });
    await preflightButton(wrapper).trigger('click');
    await flushPromises();
    expect(publishButton(wrapper).attributes('disabled')).toBeUndefined();
    wrapper.unmount();
  });
});
