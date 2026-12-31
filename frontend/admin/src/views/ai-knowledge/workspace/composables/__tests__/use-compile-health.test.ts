import { flushPromises, mount } from '@vue/test-utils';
import { defineComponent, h, KeepAlive, ref } from 'vue';

import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

import { useCompileHealth } from '../use-compile-health';

const api = vi.hoisted(() => ({
  aiKnowledgeCompileHealth: vi.fn(),
}));

vi.mock('@/api/ai/knowledge', () => api);

interface HealthRow {
  documentId: string;
  status: string;
}

function health(rows: HealthRow[]) {
  return {
    compileEnabled: true,
    compilingCount: rows.filter((row) => row.status === 'compiling').length,
    documentCount: rows.length,
    failedCount: 0,
    pendingCount: rows.filter(
      (row) => row.status === 'pending' || row.status === 'compiling',
    ).length,
    queuedCount: rows.filter((row) => row.status === 'pending').length,
    readyCount: rows.filter((row) => row.status === 'ready').length,
    skippedCount: 0,
    details: rows,
    knowledgeId: '77',
  } as any;
}

let latest: ReturnType<typeof useCompileHealth>;

const Panel = defineComponent({
  name: 'CompileHealthProbe',
  setup() {
    latest = useCompileHealth(
      () => '77',
      () => 0,
      '加载失败',
      5000,
    );
    return () => h('div');
  },
});

beforeEach(() => {
  vi.useFakeTimers();
  api.aiKnowledgeCompileHealth.mockReset();
});

afterEach(() => {
  vi.useRealTimers();
});

describe('use-compile-health 轮询', () => {
  it('仅有 pending 也启动轮询，终态后停止', async () => {
    api.aiKnowledgeCompileHealth
      .mockResolvedValueOnce(health([{ documentId: '1', status: 'pending' }]))
      .mockResolvedValueOnce(health([{ documentId: '1', status: 'ready' }]));
    mount(Panel);
    await flushPromises();

    expect(api.aiKnowledgeCompileHealth).toHaveBeenCalledTimes(1);
    vi.advanceTimersByTime(5000);
    await flushPromises();

    // 首次轮询拿到 ready 后 activeTaskCount 归零，定时器自动停止
    expect(api.aiKnowledgeCompileHealth).toHaveBeenCalledTimes(2);

    vi.advanceTimersByTime(20000);
    await flushPromises();
    expect(api.aiKnowledgeCompileHealth).toHaveBeenCalledTimes(2);
    expect(latest.health.value?.details[0]?.status).toBe('ready');
  });

  it('全部处于 failed/skipped 时不启动轮询', async () => {
    api.aiKnowledgeCompileHealth.mockResolvedValue(
      health([
        { documentId: '1', status: 'failed' },
        { documentId: '2', status: 'skipped' },
      ]),
    );
    mount(Panel);
    await flushPromises();
    const baseline = api.aiKnowledgeCompileHealth.mock.calls.length;

    vi.advanceTimersByTime(20000);
    await flushPromises();

    expect(api.aiKnowledgeCompileHealth).toHaveBeenCalledTimes(baseline);
  });

  it('静默刷新失败保留上一次快照', async () => {
    api.aiKnowledgeCompileHealth
      .mockResolvedValueOnce(health([{ documentId: '1', status: 'pending' }]))
      .mockRejectedValueOnce(new Error('network'));
    mount(Panel);
    await flushPromises();

    vi.advanceTimersByTime(5000);
    await flushPromises();

    expect(latest.error.value).toContain('network');
    expect(latest.health.value?.details[0]?.status).toBe('pending');
  });
});

describe('use-compile-health 激活生命周期', () => {
  it('KeepAlive 首挂不重复请求，再次激活立即补拉', async () => {
    api.aiKnowledgeCompileHealth.mockResolvedValue(
      health([{ documentId: '1', status: 'ready' }]),
    );
    const active = ref(true);
    const Host = defineComponent({
      setup() {
        return () => hKeeAlive(active.value);
      },
    });
    function hKeeAlive(active: boolean) {
      return h(KeepAlive, null, active ? [h(Panel)] : []);
    }
    const wrapper = mount(Host);
    await flushPromises();
    expect(api.aiKnowledgeCompileHealth).toHaveBeenCalledTimes(1);

    active.value = false;
    await flushPromises();
    active.value = true;
    await flushPromises();

    expect(api.aiKnowledgeCompileHealth).toHaveBeenCalledTimes(2);
    wrapper.unmount();
  });

  it('失活时停止定时器', async () => {
    api.aiKnowledgeCompileHealth.mockResolvedValue(
      health([{ documentId: '1', status: 'pending' }]),
    );
    const active = ref(true);
    const Host = defineComponent({
      setup() {
        return () => h(KeepAlive, null, active.value ? [h(Panel)] : []);
      },
    });
    mount(Host);
    await flushPromises();
    const baseline = api.aiKnowledgeCompileHealth.mock.calls.length;

    active.value = false;
    await flushPromises();
    vi.advanceTimersByTime(20000);
    await flushPromises();

    expect(api.aiKnowledgeCompileHealth).toHaveBeenCalledTimes(baseline);
  });
});
