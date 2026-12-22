import { mount } from '@vue/test-utils';

import { describe, expect, it } from 'vitest';

import { buildStatusEntries } from './chat-status';
import ChatStatusBar from './chat-status-bar.vue';

function mountBar(props: Record<string, unknown> = {}) {
  return mount(ChatStatusBar, {
    props: {
      phases: [],
      streaming: false,
      ...props,
    },
    global: {
      stubs: {
        Spin: { template: '<span class="spin-stub" />' },
      },
    },
  });
}

describe('消息区状态条装配', () => {
  it('错误优先于提示与阶段，且同一文案只保留最高优先级', () => {
    const entries = buildStatusEntries({
      error: '模型调用失败',
      notice: '已切换到深度推理',
      phases: ['已切换到深度推理', '正在检索知识库'],
      streaming: true,
    });
    expect(entries.map((item) => item.text)).toEqual([
      '模型调用失败',
      '已切换到深度推理',
      '正在检索知识库',
    ]);
    expect(entries[0]?.tone).toBe('error');
  });

  it('无任何状态时不渲染占位文案', () => {
    expect(buildStatusEntries({ phases: [], streaming: false })).toEqual([]);
  });

  it('流式中但没有阶段帧时给出处理中提示', () => {
    const entries = buildStatusEntries({ phases: [], streaming: true });
    expect(entries).toHaveLength(1);
    expect(entries[0]?.text).toContain('正在处理');
  });
});

describe('ChatStatusBar 展示与交互', () => {
  it('默认只显示最高优先级的一条', () => {
    const wrapper = mountBar({
      error: '模型调用失败',
      notice: '已读取 3 个文档',
      phases: ['正在检索知识库', '正在生成答案'],
    });
    expect(wrapper.text()).toContain('模型调用失败');
    expect(wrapper.text()).not.toContain('已读取 3 个文档');
    expect(wrapper.text()).toContain('展开（4）');
  });

  it('展开后可以看到全部阶段', async () => {
    const wrapper = mountBar({
      notice: '已读取 3 个文档',
      phases: ['正在检索知识库', '正在生成答案'],
    });
    await wrapper
      .findAll('button')
      .find((item) => item.text().includes('展开'))
      ?.trigger('click');
    expect(wrapper.text()).toContain('正在检索知识库');
    expect(wrapper.text()).toContain('正在生成答案');
    expect(wrapper.text()).toContain('收起');
  });

  it('关闭按钮按主条目类型分别抛出事件', async () => {
    const error = mountBar({ error: '模型调用失败' });
    await error.find('button[aria-label="关闭提示"]').trigger('click');
    expect(error.emitted('closeError')).toHaveLength(1);

    const notice = mountBar({ notice: '已切换模型' });
    await notice.find('button[aria-label="关闭提示"]').trigger('click');
    expect(notice.emitted('closeNotice')).toHaveLength(1);
  });

  it('阶段帧不提供关闭按钮，避免状态被误清除', () => {
    const wrapper = mountBar({ phases: ['正在检索知识库'] });
    expect(wrapper.find('button[aria-label="关闭提示"]').exists()).toBe(false);
  });

  it('检索轮次与工具耗时同屏呈现（Agentic 阶段条）', async () => {
    const wrapper = mountBar({
      notice: '检索中（第 1 轮）',
      phases: [
        '正在调用「知识检索」',
        '检索中（第 1 轮）',
        '知识检索完成（120ms）',
      ],
    });
    // 主行显示最高优先级的轮次提示；同一文案在时间线里去重
    expect(wrapper.text()).toContain('检索中（第 1 轮）');
    expect(wrapper.text()).toContain('展开（3）');

    await wrapper
      .findAll('button')
      .find((item) => item.text().includes('展开'))
      ?.trigger('click');
    expect(wrapper.text()).toContain('正在调用「知识检索」');
    expect(wrapper.text()).toContain('知识检索完成（120ms）');
  });
});
