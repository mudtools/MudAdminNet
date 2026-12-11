import { mount } from '@vue/test-utils';

import { describe, expect, it } from 'vitest';

import ChatReadiness from './chat-readiness.vue';

/** 缺模型/缺智能体两种未就绪态的文案与行动分叉（权限 × 平台注入能力） */
function mountReadiness(props: Record<string, unknown> = {}) {
  return mount(ChatReadiness, {
    props: { reason: 'no-model', ...props },
  });
}

describe('ChatReadiness 缺模型（no-model）', () => {
  it('有权限且平台注入入口时展示两步引导与「前往 AI 模型配置」', async () => {
    const wrapper = mountReadiness({
      canManageModels: true,
      canOpenModelConfig: true,
    });

    const text = wrapper.text();
    expect(text).toContain('AI 助手尚未就绪');
    // 引导必须覆盖两个前置：总开关 + 启用模型（避免只说"添加模型"导致开关没开白跑一趟）
    expect(text).toContain('总开关');
    expect(text).toContain('添加并启用至少一个对话模型');

    await wrapper.find('button').trigger('click');
    expect(wrapper.emitted('openModelConfig')).toHaveLength(1);
  });

  it('无权限时不给配置入口，降级为求助文案 + 刷新重试', async () => {
    const wrapper = mountReadiness();

    const text = wrapper.text();
    expect(text).toContain('请联系管理员');
    expect(text).not.toContain('前往 AI 模型配置');

    await wrapper.find('button').trigger('click');
    expect(wrapper.emitted('refresh')).toHaveLength(1);
  });

  it('有权限但端未注入入口（业务端/APP）同样不给配置按钮', () => {
    const wrapper = mountReadiness({ canManageModels: true });

    expect(wrapper.text()).not.toContain('前往 AI 模型配置');
    expect(wrapper.text()).toContain('请联系管理员');
  });

  it('缺模型文案不涉及智能体引导', () => {
    const wrapper = mountReadiness({
      canManageModels: true,
      canOpenModelConfig: true,
    });

    expect(wrapper.text()).not.toContain('智能体');
  });
});

describe('ChatReadiness 缺智能体（no-agent）', () => {
  it('有权限且平台注入入口时展示「前往智能体管理」，并保留基础对话降级出路', async () => {
    const wrapper = mountReadiness({
      canManageAgents: true,
      canOpenAgentConfig: true,
      reason: 'no-agent',
    });

    const text = wrapper.text();
    expect(text).toContain('还没有可用的智能体');
    expect(text).toContain('前往智能体管理');
    // 尊重后端「智能体是可选增强」：基础对话不被阻塞，但不作为默认推荐
    expect(text).toContain('先直接体验基础对话');

    const manageButton = wrapper
      .findAll('button')
      .find((button) => button.text().includes('前往智能体管理'));
    await manageButton?.trigger('click');
    expect(wrapper.emitted('openAgentConfig')).toHaveLength(1);

    const basicChatButton = wrapper
      .findAll('button')
      .find((button) => button.text().includes('先直接体验基础对话'));
    await basicChatButton?.trigger('click');
    expect(wrapper.emitted('useBasicChat')).toHaveLength(1);
  });

  it('无权限时求助管理员发布，仍可进入基础对话', () => {
    const wrapper = mountReadiness({ reason: 'no-agent' });

    const text = wrapper.text();
    expect(text).toContain('请联系管理员');
    expect(text).not.toContain('前往智能体管理');
    expect(text).toContain('先直接体验基础对话');
  });

  it('缺智能体文案不引导去模型配置', () => {
    const wrapper = mountReadiness({
      canManageAgents: true,
      canOpenAgentConfig: true,
      reason: 'no-agent',
    });

    expect(wrapper.text()).not.toContain('前往 AI 模型配置');
    expect(wrapper.text()).not.toContain('总开关');
  });
});
