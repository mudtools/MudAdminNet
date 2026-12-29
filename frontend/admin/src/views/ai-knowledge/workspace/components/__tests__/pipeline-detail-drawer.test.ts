import type { AiKnowledgeChunkPipeline } from '@/api/ai/knowledge/model';

import { mount } from '@vue/test-utils';
import { nextTick } from 'vue';

import Antd from 'antdv-next';
import { beforeEach, describe, expect, it, vi } from 'vitest';

import PipelineDetailDrawer from '../pipeline-detail-drawer.vue';

const state = vi.hoisted(() => ({
  data: null as null | { pipeline: AiKnowledgeChunkPipeline },
  drawerOptions: null as any,
}));

vi.mock('@/components', () => ({
  useVbenDrawer: (options: any) => {
    state.drawerOptions = options;
    const drawerApi = {
      getData: () => state.data,
      open: vi.fn(),
      setData: vi.fn(),
    };
    return [
      {
        name: 'BasicDrawer',
        props: ['title', 'width'],
        setup:
          (_: unknown, { slots }: any) =>
          () =>
            slots.default?.(),
      },
      drawerApi,
    ];
  },
}));

vi.mock('@/components/access', () => ({
  useAccess: () => ({ hasAccessByCodes: () => true }),
}));

function pipeline(
  partial: Partial<AiKnowledgeChunkPipeline> = {},
): AiKnowledgeChunkPipeline {
  return {
    id: '1',
    knowledgeId: '1',
    name: 'test',
    kind: 'template',
    pipelineVersion: 1,
    pipelineHash: 'a8d71710b005',
    enabled: true,
    templateSnapshotJson:
      '{"chunkingPreset":"enriched","chunkTargetChars":800}',
    dslJson: null,
    createTime: '2026-01-02 03:04:05',
    updateTime: null,
    ...partial,
  };
}

async function mountWith(data: { pipeline: AiKnowledgeChunkPipeline }) {
  state.data = data;
  const wrapper = mount(PipelineDetailDrawer, {
    global: { plugins: [Antd] },
  });
  state.drawerOptions.onOpenChange(true);
  await nextTick();
  return wrapper;
}

beforeEach(() => {
  state.data = null;
  state.drawerOptions = null;
});

describe('pipeline-detail-drawer', () => {
  it('模板版本展示模板快照并格式化 JSON，基础信息齐全', async () => {
    const wrapper = await mountWith({ pipeline: pipeline() });
    const pre = wrapper.find('pre');

    expect(pre.exists()).toBe(true);
    expect(pre.text()).toContain('"chunkingPreset": "enriched"');
    expect(wrapper.text()).toContain('v1');
    expect(wrapper.text()).toContain('a8d71710b005');
    expect(wrapper.text()).toContain('启用');
    expect(wrapper.text()).toContain('2026-01-02 03:04:05');
  });

  it('DSL 版本展示 DSL 标题与算子序列', async () => {
    const wrapper = await mountWith({
      pipeline: pipeline({
        kind: 'dsl',
        templateSnapshotJson: null,
        dslJson:
          '{"version":1,"operators":[{"type":"split","mode":"paragraph"}]}',
      }),
    });

    expect(wrapper.text()).toContain('DSL 算子序列');
    expect(wrapper.find('pre').text()).toContain('"operators"');
  });

  it('无配置内容时展示占位提示而不是空白', async () => {
    const wrapper = await mountWith({
      pipeline: pipeline({ templateSnapshotJson: null }),
    });

    expect(wrapper.find('pre').exists()).toBe(false);
    expect(wrapper.text()).toContain('该版本未携带配置内容');
  });

  it('更新时间为空时展示占位符', async () => {
    const wrapper = await mountWith({
      pipeline: pipeline({ templateSnapshotJson: null }),
    });

    expect(wrapper.text()).toContain('该版本未携带配置内容');
    expect(wrapper.text()).toContain('更新时间');
  });

  it('管理态展示复制入口并在点击时抛出 copy 事件', async () => {
    const wrapper = await mountWith({ pipeline: pipeline() });
    const copyButton = wrapper
      .findAll('button')
      .find((node) => node.text().includes('以此版本为底稿新建'));

    expect(copyButton).toBeDefined();
    await copyButton?.trigger('click');

    const emitted = wrapper.emitted('copy');
    expect(emitted).toBeTruthy();
    expect(emitted?.[0]?.[0]).toEqual(pipeline());
  });
});
