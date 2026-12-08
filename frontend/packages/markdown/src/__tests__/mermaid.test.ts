import type { MermaidTheme } from '../core/mermaid/theme.js';

import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest';

import {
  enqueueMermaidTask,
  resetMermaidRuntime,
} from '../core/mermaid/runtime.js';

const state = vi.hoisted(() => ({
  configs: [] as Record<string, unknown>[],
  current: 0,
  maxConcurrency: 0,
  parseFails: false,
  renderCalls: 0,
  renderHangs: false,
  svg: '<svg class="diagram"><text>ok</text></svg>',
}));

vi.mock('mermaid', () => ({
  default: {
    initialize: (config: Record<string, unknown>) => {
      state.configs.push(config);
    },
    parse: async () =>
      state.parseFails ? false : { diagramType: 'flowchart' },
    render: async () => {
      state.renderCalls += 1;
      state.current += 1;
      state.maxConcurrency = Math.max(state.maxConcurrency, state.current);
      try {
        if (state.renderHangs) {
          await new Promise(() => {});
        }
        await new Promise((resolve) => setTimeout(resolve, 5));
        return { svg: state.svg };
      } finally {
        state.current -= 1;
      }
    },
  },
}));

vi.mock('dompurify', () => ({
  default: {
    addHook: () => {},
    removeHook: () => {},
    sanitize: (svg: string) => svg,
  },
}));

const LIGHT: MermaidTheme = {
  background: '#ffffff',
  fontFamily: 'sans-serif',
  lineColor: '#e5e7eb',
  mode: 'light',
  primaryColor: '#1677ff',
  textColor: '#1f2937',
};

const DARK: MermaidTheme = {
  ...LIGHT,
  background: '#111827',
  lineColor: '#374151',
  mode: 'dark',
  textColor: '#e5e7eb',
};

function createTask(
  source: string,
  overrides: Partial<{ theme: MermaidTheme; timeoutMs: number }> = {},
) {
  return {
    doc: document,
    isStale: () => false,
    onError: vi.fn(),
    onSuccess: vi.fn(),
    source,
    theme: overrides.theme ?? LIGHT,
    timeoutMs: overrides.timeoutMs ?? 200,
  };
}

beforeEach(() => {
  resetMermaidRuntime();
  state.configs.length = 0;
  state.current = 0;
  state.maxConcurrency = 0;
  state.parseFails = false;
  state.renderCalls = 0;
  state.renderHangs = false;
});

afterEach(() => {
  vi.clearAllMocks();
});

describe('Mermaid 运行时', () => {
  it('M-06 全局串行：并发峰值始终为 1', async () => {
    const first = createTask('flowchart TD\nA-->B');
    const second = createTask('flowchart TD\nB-->C');

    enqueueMermaidTask(first);
    enqueueMermaidTask(second);

    await vi.waitFor(() => expect(first.onSuccess).toHaveBeenCalled());
    await vi.waitFor(() => expect(second.onSuccess).toHaveBeenCalled());
    expect(state.maxConcurrency).toBe(1);
  });

  it('M-07 超时后降级并清理任务', async () => {
    state.renderHangs = true;
    const task = createTask('flowchart TD\nA-->B', { timeoutMs: 30 });

    enqueueMermaidTask(task);

    await vi.waitFor(() =>
      expect(task.onError).toHaveBeenCalledWith('timeout'),
    );
    expect(task.onSuccess).not.toHaveBeenCalled();
  });

  it('M-08 parse 返回 false 时按语法错误降级', async () => {
    state.parseFails = true;
    const task = createTask('wrong diagram');

    enqueueMermaidTask(task);

    await vi.waitFor(() => expect(task.onError).toHaveBeenCalledWith('syntax'));
    expect(task.onSuccess).not.toHaveBeenCalled();
  });

  it('初始化配置固定安全基线，且同主题只初始化一次', async () => {
    const first = createTask('flowchart TD\nA-->B');
    const second = createTask('flowchart TD\nB-->C');

    enqueueMermaidTask(first);
    enqueueMermaidTask(second);
    await vi.waitFor(() => expect(second.onSuccess).toHaveBeenCalled());

    expect(state.configs).toHaveLength(1);
    expect(state.configs[0]).toMatchObject({
      htmlLabels: false,
      securityLevel: 'strict',
      startOnLoad: false,
      suppressErrorRendering: true,
      theme: 'base',
    });
  });

  it('主题变化重新初始化', async () => {
    const light = createTask('flowchart TD\nA-->B');
    enqueueMermaidTask(light);
    await vi.waitFor(() => expect(light.onSuccess).toHaveBeenCalled());

    const dark = createTask('flowchart TD\nA-->B', { theme: DARK });
    enqueueMermaidTask(dark);
    await vi.waitFor(() => expect(dark.onSuccess).toHaveBeenCalled());

    expect(state.configs).toHaveLength(2);
  });

  it('连线/箭头按明暗派生中对比色，不与画布融为一体', async () => {
    const light = createTask('flowchart TD\nA-->B');
    enqueueMermaidTask(light);
    await vi.waitFor(() => expect(light.onSuccess).toHaveBeenCalled());
    const lightVars = state.configs.at(-1)?.themeVariables as Record<
      string,
      string
    >;
    expect(lightVars.lineColor).toBe('#454a54');
    expect(lightVars.arrowheadColor).toBe('#454a54');
    expect(lightVars.mainBkg).toBe('#e9e3f7');
    expect(lightVars.clusterBkg).toBe('#f2f7fc');

    resetMermaidRuntime();
    state.configs.length = 0;
    const dark = createTask('flowchart TD\nA-->B', { theme: DARK });
    enqueueMermaidTask(dark);
    await vi.waitFor(() => expect(dark.onSuccess).toHaveBeenCalled());
    const darkVars = state.configs.at(-1)?.themeVariables as Record<
      string,
      string
    >;
    expect(darkVars.lineColor).toBe('#9aa3b5');
    expect(darkVars.mainBkg).toBe('#312a45');
    expect(darkVars.clusterBkg).toBe('#1c2434');
    expect(darkVars.clusterBkg).not.toBe(lightVars.clusterBkg);
    expect(darkVars.clusterBorder).not.toBe(lightVars.clusterBorder);
  });

  it('同主题同源码命中缓存，不重复渲染', async () => {
    const first = createTask('flowchart TD\nA-->B');
    enqueueMermaidTask(first);
    await vi.waitFor(() => expect(first.onSuccess).toHaveBeenCalled());

    const second = createTask('flowchart TD\nA-->B');
    enqueueMermaidTask(second);
    await vi.waitFor(() => expect(second.onSuccess).toHaveBeenCalled());

    expect(state.renderCalls).toBe(1);
  });

  it('净化按 SVG profile 调用 DOMPurify 并禁用脚本类标签', async () => {
    const { default: purify } = await import('dompurify');
    const spy = vi.spyOn(purify, 'sanitize');
    const task = createTask('flowchart TD\nA-->B');

    enqueueMermaidTask(task);
    await vi.waitFor(() => expect(task.onSuccess).toHaveBeenCalled());

    expect(spy).toHaveBeenCalledWith(
      expect.stringContaining('<svg'),
      expect.objectContaining({
        FORBID_TAGS: expect.arrayContaining(['script']),
        USE_PROFILES: { svg: true, svgFilters: true },
      }),
    );
  });
});
