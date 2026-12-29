import { mount } from '@vue/test-utils';

import Antd from 'antdv-next';
import { describe, expect, it, vi } from 'vitest';

import ChunkPipelineModal from '../chunk-pipeline-modal.vue';

const modalApi = {
  lock: vi.fn(),
  close: vi.fn(),
  getData: vi.fn(() => ({ knowledgeId: '1' })),
  modalLoading: vi.fn(),
  open: vi.fn(),
  setData: vi.fn(),
};

vi.mock('@/components', async () => {
  const { h } = await import('vue');
  return {
    useVbenModal: () => [
      {
        name: 'BasicModal',
        props: ['title', 'width', 'confirmDisabled'],
        setup(_: unknown, { slots }: any) {
          return () =>
            h('div', { class: 'basic-modal' }, slots.default?.() ?? []);
        },
      },
      modalApi,
    ],
  };
});

vi.mock('@/components/access', () => ({
  useAccess: () => ({ hasAccessByCodes: () => true }),
}));

vi.mock('@/api/ai/knowledge', () => ({
  aiKnowledgeCreatePipeline: vi.fn(),
}));

function mountModal() {
  return mount(ChunkPipelineModal, {
    global: { plugins: [Antd] },
  });
}

async function switchKind(
  wrapper: Awaited<ReturnType<typeof mountModal>>,
  target: 'dsl' | 'template',
) {
  const radios = wrapper.findAll('input[type=radio]');
  expect(radios.length).toBe(2);
  const targetRadio = target === 'dsl' ? radios[1] : radios[0];
  if (!targetRadio) {
    throw new Error('radio input not found');
  }
  await targetRadio.setValue();
  await wrapper.vm.$nextTick();
}

describe('chunk-pipeline-modal', () => {
  it('template → dsl → template 往返切换后模板字段与预设选项不丢失', async () => {
    const wrapper = mountModal();
    expect(wrapper.findAll('.grid').length).toBe(3);

    await switchKind(wrapper, 'dsl');
    expect(wrapper.find('.grid').exists()).toBe(false);
    expect(wrapper.find('textarea').exists()).toBe(true);

    await switchKind(wrapper, 'template');
    expect(wrapper.findAll('.grid').length).toBe(3);
  });

  it('DSL 占位符按字面量渲染 JSON 形状（含大括号不触发 vue-i18n 插值编译错误）', async () => {
    const wrapper = mountModal();
    await switchKind(wrapper, 'dsl');
    const textarea = wrapper.find('textarea');
    expect(textarea.exists()).toBe(true);
    expect(textarea.attributes('placeholder')).toBe(
      '{"version":1,"operators":[...]}',
    );
  });
});
