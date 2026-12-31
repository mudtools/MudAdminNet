import { afterEach, describe, expect, it, vi } from 'vitest';

import {
  enqueueMermaidTask,
  resetMermaidRuntime,
} from '../core/mermaid/runtime.js';

vi.mock('mermaid', () => {
  throw new Error('mermaid chunk load failed');
});

afterEach(() => {
  resetMermaidRuntime();
  vi.restoreAllMocks();
});

describe('Mermaid 动态加载失败', () => {
  it('加载失败按 load 原因回调且不阻塞后续任务', async () => {
    const onError = vi.fn();
    const onSuccess = vi.fn();
    enqueueMermaidTask({
      doc: document,
      isStale: () => false,
      onError,
      onSuccess,
      source: 'flowchart TD\nA-->B',
      theme: {
        background: '#ffffff',
        fontFamily: 'sans-serif',
        lineColor: '#e5e7eb',
        mode: 'light',
        primaryColor: '#1677ff',
        textColor: '#1f2937',
      },
      timeoutMs: 200,
    });

    await vi.waitFor(() => expect(onError).toHaveBeenCalledWith('load'));
    expect(onSuccess).not.toHaveBeenCalled();
  });
});
