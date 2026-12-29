import type { AiKnowledgeChunkPipeline } from '@/api/ai/knowledge/model';

import { mount } from '@vue/test-utils';
import { h } from 'vue';

import Antd from 'antdv-next';
import { beforeEach, describe, expect, it, vi } from 'vitest';

import ChunkPipelineModal from '../chunk-pipeline-modal.vue';

const state = vi.hoisted(() => ({
  data: { knowledgeId: '1' } as Record<string, unknown>,
  options: null as any,
}));

vi.mock('@/components', () => ({
  useVbenModal: (options: any) => {
    state.options = options;
    const modalApi = {
      lock: vi.fn(),
      close: vi.fn(),
      getData: vi.fn(() => state.data),
      modalLoading: vi.fn(),
      open: vi.fn(),
      setData: vi.fn(),
    };
    return [
      {
        name: 'BasicModal',
        props: ['title', 'width', 'confirmDisabled'],
        setup(_: unknown, { slots }: any) {
          return () =>
            h('div', { class: 'basic-modal' }, slots.default?.() ?? []);
        },
      },
      modalApi,
    ];
  },
}));

function pipeline(
  partial: Partial<AiKnowledgeChunkPipeline> = {},
): AiKnowledgeChunkPipeline {
  return {
    id: '9',
    knowledgeId: '1',
    name: '底稿管线',
    kind: 'template',
    pipelineVersion: 3,
    pipelineHash: 'hash-3',
    enabled: true,
    templateSnapshotJson:
      '{"version":1,"preset":"paper","target_chars":800,"overlap_chars":100,'
      + '"overlap_percent":10,"parent_child":true,"table_rows_per_chunk":4}',
    dslJson: null,
    createTime: null,
    updateTime: null,
    ...partial,
  };
}

async function openWithPrefill() {
  const wrapper = mountModal();
  state.options.onOpenChange(true);
  await wrapper.vm.$nextTick();
  return wrapper;
}

beforeEach(() => {
  state.data = { knowledgeId: '1' };
  state.options = null;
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

  it('复制 DSL 底稿：预填名称、DSL 算子并选中 DSL 种类', async () => {
    state.data = {
      knowledgeId: '1',
      source: pipeline({
        kind: 'dsl',
        templateSnapshotJson: null,
        dslJson: '{"version":1,"operators":[{"op":"split","mode":"char"}]}',
      }),
    };
    const wrapper = await openWithPrefill();

    const name = wrapper.find('input');
    expect((name.element as HTMLInputElement).value).toBe('底稿管线');
    expect(wrapper.find('textarea').element.value).toContain(
      '"op": "split"',
    );
    const dslRadio = wrapper.findAll('input[type=radio]').at(1);
    expect((dslRadio?.element as HTMLInputElement | undefined)?.checked).toBe(
      true,
    );
  });

  it('复制模板底稿：反解模板快照回表单字段', async () => {
    state.data = { knowledgeId: '1', source: pipeline() };
    const wrapper = await openWithPrefill();

    const name = wrapper.find('input');
    expect((name.element as HTMLInputElement).value).toBe('底稿管线');
    const numbers = wrapper
      .findAll('.ant-input-number-input')
      .map((node) => (node.element as HTMLInputElement).value);
    expect(numbers).toEqual(['800', '100', '10', '4']);
    expect(wrapper.find('textarea').exists()).toBe(false);
  });

  it('无底稿打开时保持默认空表单', async () => {
    const wrapper = await openWithPrefill();

    const name = wrapper.find('input');
    expect((name.element as HTMLInputElement).value).toBe('');
    expect(wrapper.findAll('.ant-input-number-input').length).toBe(4);
  });
});
