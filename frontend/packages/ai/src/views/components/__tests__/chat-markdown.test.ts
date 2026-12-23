import type { AiChatCitation } from '@mud/contracts/ai';

import { flushPromises, mount } from '@vue/test-utils';

import { describe, expect, it, vi } from 'vitest';

import ChatMarkdown from '../chat-markdown.vue';

vi.mock('@mud/ui/icons', async () => {
  const { defineComponent, h } = await import('vue');
  return {
    IconifyIcon: defineComponent({
      name: 'IconifyIcon',
      inheritAttrs: false,
      props: { icon: String },
      setup(props, { attrs }) {
        return () => h('i', { ...attrs, 'data-icon': props.icon });
      },
    }),
  };
});

function makeCitation(overrides: Partial<AiChatCitation> = {}): AiChatCitation {
  return {
    chunkId: 'c1',
    chunkNo: 7,
    documentId: 'd1',
    fileName: '制度.txt',
    knowledgeId: 'k1',
    knowledgeName: '规章知识库',
    score: 0.8123,
    snippet: '命中片段内容',
    ...overrides,
  };
}

function mountMarkdown(props: Record<string, unknown> = {}) {
  return mount(ChatMarkdown, {
    props: {
      content: '据[1]规定',
      ...props,
    },
  });
}

describe('ChatMarkdown 引用角标', () => {
  it('citations 到位后渲染角标，带编号+文件名的 aria-label，点击按 1 基编号上抛', async () => {
    const wrapper = mountMarkdown({ citations: [makeCitation()] });
    await flushPromises();

    const cite = wrapper.find('.mud-md-cite');
    expect(cite.exists()).toBe(true);
    expect(cite.text()).toBe('1');
    expect(cite.attributes('aria-label')).toBe('引用 1 · 制度.txt');

    await cite.trigger('click');
    expect(wrapper.emitted('citationClick')?.[0]).toEqual([1]);
  });

  it('文件名缺失时 aria-label 只保留编号', async () => {
    const wrapper = mountMarkdown({
      citations: [makeCitation({ fileName: '' })],
    });
    await flushPromises();

    expect(wrapper.find('.mud-md-cite').attributes('aria-label')).toBe(
      '引用 1',
    );
  });

  it('越界编号保持原文、不生成角标', async () => {
    const wrapper = mountMarkdown({
      citations: [makeCitation()],
      content: '据[9]规定',
    });
    await flushPromises();

    expect(wrapper.find('.mud-md-cite').exists()).toBe(false);
    expect(wrapper.text()).toContain('[9]');
  });

  it('悬浮角标显示预览卡，移出后延迟收起', async () => {
    vi.useFakeTimers();
    try {
      const wrapper = mountMarkdown({ citations: [makeCitation()] });
      await flushPromises();

      await wrapper.find('.mud-md-cite').trigger('mouseover');
      const card = wrapper.find('.citation-hover-card');
      expect(card.exists()).toBe(true);
      expect(card.text()).toContain('规章知识库');
      expect(card.text()).toContain('0.8123');

      await wrapper.find('p').trigger('mouseover');
      // 宽限期内仍保留，给指针移入卡片预留时间
      expect(wrapper.find('.citation-hover-card').exists()).toBe(true);

      await vi.advanceTimersByTimeAsync(200);
      expect(wrapper.find('.citation-hover-card').exists()).toBe(false);
    } finally {
      vi.useRealTimers();
    }
  });

  it('指针移入悬浮卡不收起，离开卡片后延迟收起', async () => {
    vi.useFakeTimers();
    try {
      const wrapper = mountMarkdown({ citations: [makeCitation()] });
      await flushPromises();

      await wrapper.find('.mud-md-cite').trigger('mouseover');
      await wrapper.find('p').trigger('mouseover');
      await wrapper.find('.citation-hover-card').trigger('mouseenter');

      await vi.advanceTimersByTimeAsync(300);
      expect(wrapper.find('.citation-hover-card').exists()).toBe(true);

      await wrapper.find('.citation-hover-card').trigger('mouseleave');
      await vi.advanceTimersByTimeAsync(200);
      expect(wrapper.find('.citation-hover-card').exists()).toBe(false);
    } finally {
      vi.useRealTimers();
    }
  });

  it('悬浮卡「查看详情」按 1 基编号上抛', async () => {
    const wrapper = mountMarkdown({ citations: [makeCitation()] });
    await flushPromises();

    await wrapper.find('.mud-md-cite').trigger('mouseover');
    const detail = wrapper
      .findAll('button')
      .find((button) => button.text().includes('查看详情'));
    await detail?.trigger('click');
    expect(wrapper.emitted('citationDetail')?.[0]).toEqual([1]);
  });

  it('Esc 关闭悬浮卡', async () => {
    const wrapper = mountMarkdown({ citations: [makeCitation()] });
    await flushPromises();

    await wrapper.find('.mud-md-cite').trigger('mouseover');
    expect(wrapper.find('.citation-hover-card').exists()).toBe(true);

    window.dispatchEvent(new KeyboardEvent('keydown', { key: 'Escape' }));
    await flushPromises();
    expect(wrapper.find('.citation-hover-card').exists()).toBe(false);
  });

  it('citations 收缩后多余角标还原为文本', async () => {
    const wrapper = mountMarkdown({
      citations: [makeCitation(), makeCitation({ chunkId: 'c2' })],
      content: '见[1]与[2]',
    });
    await flushPromises();
    expect(wrapper.findAll('.mud-md-cite')).toHaveLength(2);

    await wrapper.setProps({ citations: [makeCitation()] });
    await flushPromises();

    expect(wrapper.findAll('.mud-md-cite')).toHaveLength(1);
    expect(wrapper.text()).toContain('[2]');
  });

  it('无 citations 时正文中的 [1] 保持纯文本', async () => {
    const wrapper = mountMarkdown();
    await flushPromises();

    expect(wrapper.find('.mud-md-cite').exists()).toBe(false);
    expect(wrapper.text()).toContain('[1]');
  });

  it('加粗引导段紧跟列表时保持 ul/ol 结构并恢复列表标记样式', async () => {
    const preflight = document.createElement('style');
    preflight.textContent = 'ul, ol { list-style-type: none; }';
    document.head.append(preflight);
    const host = document.createElement('div');
    document.body.append(host);
    try {
      const wrapper = mount(ChatMarkdown, {
        attachTo: host,
        props: {
          citations: [
            makeCitation({ chunkId: 'c1' }),
            makeCitation({ chunkId: 'c2' }),
            makeCitation({ chunkId: 'c3' }),
            makeCitation({ chunkId: 'c4' }),
          ],
          content: [
            '基于已提供片段，男员工也需遵守通用规则。',
            '',
            '**专门针对男员工的仪容要求：**',
            '- 头发要梳理整齐，前不过眉、后不过领。[1]',
            '- 男员工不留胡须，并保持脸部干净整洁。[1]',
            '  - 嵌套说明[9]',
            '',
            '**通用或岗位要求：**',
            '1. 近视员工尽量配戴隐形眼镜。[2][3]',
            '   - 有序项下的嵌套无序项',
            '2. 紧急情况下应服从指挥，报警电话为119。[4]',
          ].join('\n'),
        },
      });
      await flushPromises();

      const uls = wrapper.findAll('ul');
      const outerUl = uls.at(0);
      const nestedUl = uls.at(1);
      const olNestedUl = uls.at(2);
      if (!outerUl || !nestedUl || !olNestedUl) {
        throw new Error('未渲染预期的外层与嵌套无序列表');
      }
      expect(uls).toHaveLength(3);
      expect(outerUl.findAll(':scope > li')).toHaveLength(2);
      expect(wrapper.text()).not.toContain('**');
      expect(wrapper.text()).toContain('[9]');

      const ol = wrapper.find('ol');
      expect(ol.exists()).toBe(true);
      expect(ol.findAll(':scope > li')).toHaveLength(2);
      expect(ol.findAll('.mud-md-cite').map((node) => node.text())).toEqual([
        '2',
        '3',
        '4',
      ]);
      expect(outerUl.element.querySelectorAll('.mud-md-cite')).toHaveLength(2);

      expect(getComputedStyle(outerUl.element).listStyleType).toBe('disc');
      expect(getComputedStyle(nestedUl.element).listStyleType).toBe('circle');
      expect(getComputedStyle(olNestedUl.element).listStyleType).toBe('circle');
      expect(getComputedStyle(ol.element).listStyleType).toBe('decimal');
      wrapper.unmount();
    } finally {
      preflight.remove();
      host.remove();
    }
  });

  it('mermaid=false 时围栏按普通代码块输出，不生成图表占位', async () => {
    const wrapper = mountMarkdown({
      content: ['```mermaid', 'graph TD;', 'A-->B;', '```'].join('\n'),
      mermaid: false,
    });
    await flushPromises();

    expect(wrapper.find('[data-mermaid-state]').exists()).toBe(false);
    expect(wrapper.find('pre code').text()).toContain('graph TD;');
  });

  it('表格单元格中的 br 渲染为真实换行，跨行引用角标正常装饰且不显示字面 br', async () => {
    const wrapper = mountMarkdown({
      citations: [
        makeCitation({ chunkId: 'c1' }),
        makeCitation({ chunkId: 'c2' }),
        makeCitation({ chunkId: 'c3' }),
        makeCitation({ chunkId: 'c4' }),
      ],
      content: [
        '| 档位/情形 | 约束内容 |',
        '| --- | --- |',
        '| 扣5-10分 | ① 上班时间打瞌睡者。[4]<br>② 上班时间不按规定穿着工装者。[4]<br>③ 未参加会议者。[4] |',
      ].join('\n'),
    });
    await flushPromises();

    const td = wrapper.findAll('td').at(1);
    if (!td) {
      throw new Error('未渲染表格内容单元格');
    }
    expect(td.findAll('br')).toHaveLength(2);
    expect(td.text()).not.toContain('<br>');
    expect(td.findAll('.mud-md-cite')).toHaveLength(3);
    expect(td.findAll('.mud-md-cite').map((node) => node.text())).toEqual([
      '4',
      '4',
      '4',
    ]);
  });
});
