import type { MermaidTheme } from './theme.js';

/**
 * Mermaid 运行时（模块级单例）。
 *
 * 职责：动态加载、全局串行渲染、主题初始化、超时、缓存与临时节点清理。
 * 不感知 Vue，也不感知具体组件实例；调用方通过 `isStale()` 判断结果是否还该写回。
 */
import { sanitizeMermaidSvg, stripUnsafeDirectives } from './sanitize.js';
import { mermaidThemeSignature } from './theme.js';

export type MermaidFailureReason = 'load' | 'syntax' | 'timeout';

export interface MermaidTask {
  /** 宿主文档：用于 SVG 净化与临时节点清理 */
  doc: Document;
  /** 是否已失效（节点被替换/组件卸载） */
  isStale: () => boolean;
  onError: (reason: MermaidFailureReason) => void;
  onSuccess: (svg: string) => void;
  /** 图表源码（未剥离指令） */
  source: string;
  theme: MermaidTheme;
  timeoutMs: number;
}

interface MermaidLike {
  initialize: (config: Record<string, unknown>) => void;
  parse: (
    text: string,
    options?: { suppressErrors?: boolean },
  ) => Promise<false | unknown>;
  render: (id: string, text: string) => Promise<{ svg: string }>;
}

const CACHE_LIMIT = 32;
const queue: MermaidTask[] = [];
const cache = new Map<string, string>();
const failures = new Set<string>();

let loader: null | Promise<MermaidLike> = null;
let initializedSignature: null | string = null;
let running = false;
let sequence = 0;

class MermaidTimeoutError extends Error {
  constructor() {
    super('Mermaid 渲染超时');
    this.name = 'MermaidTimeoutError';
  }
}

/** 超时清理：Mermaid 渲染失败/超时可能在 body 留下临时节点。 */
function cleanupTempNodes(id: string, doc: Document) {
  for (const nodeId of [`d${id}`, id]) {
    doc.getElementById(nodeId)?.remove();
  }
}

/** 渲染串行队列的可见性：出队前先让出一帧，避免长任务阻塞输入。 */
function scheduleIdle(task: () => void) {
  const idle = (
    globalThis as {
      requestIdleCallback?: (callback: () => void, options?: unknown) => number;
    }
  ).requestIdleCallback;
  if (typeof idle === 'function') {
    idle(task, { timeout: 200 });
    return;
  }
  setTimeout(task, 0);
}

function hexToRgb(hex: string): [number, number, number] | null {
  const match = /^#([0-9a-f]{6})$/.exec(hex.trim().toLowerCase());
  if (!match) {
    return null;
  }
  const value = Number.parseInt(match[1] ?? '', 16);
  return [(value >> 16) & 255, (value >> 8) & 255, value & 255];
}

/** 两个 `#rrggbb` 按比例混合，用于派生节点底色、簇底等柔和色。 */
function mixHex(from: string, to: string, ratio: number): string {
  const source = hexToRgb(from);
  const target = hexToRgb(to);
  if (!source || !target) {
    return to;
  }
  const amount = Math.min(1, Math.max(0, ratio));
  const channels = source.map((channel, index) =>
    Math.round(channel + ((target[index] ?? 0) - channel) * amount),
  );
  return `#${channels.map((channel) => channel.toString(16).padStart(2, '0')).join('')}`;
}

/**
 * 视觉基线参照柔和的“粉彩关系图”风格：淡紫节点、淡蓝 subgraph、深灰细连线、
 * 近无底的边标签——低饱和、线条清晰，深/浅两种模式各自成套。
 */
const MERMAID_PALETTE = {
  dark: {
    clusterBkg: '#1c2434',
    clusterBorder: '#3d4f74',
    edgeLabelBackground: '#222b3c',
    line: '#9aa3b5',
    nodeBorder: '#8b7cc4',
    nodeFill: '#312a45',
    noteBkgColor: '#222b3c',
    surface: '#202839',
  },
  light: {
    clusterBkg: '#f2f7fc',
    clusterBorder: '#c6d5e6',
    edgeLabelBackground: '#f7f8fa',
    line: '#454a54',
    nodeBorder: '#8f7cc9',
    nodeFill: '#e9e3f7',
    noteBkgColor: '#f7f8fa',
    surface: '#f5f8fb',
  },
} as const;

/**
 * 由解析出的少数令牌派生 Mermaid 全套主题变量。
 *
 * 只给 primary/mainBkg 裸色时，mermaid 会留下纯黑 subgraph、透明边标签底等问题；
 * 这里用低饱和调色板补齐全套变量，品牌主色只混入节点与 subgraph 描边，
 * 保证跟随系统主题色而不破坏整体气质。
 */
function buildThemeVariables(theme: MermaidTheme): Record<string, string> {
  const dark = theme.mode === 'dark';
  const palette = dark ? MERMAID_PALETTE.dark : MERMAID_PALETTE.light;
  const primary = theme.primaryColor;
  const accentNodeBorder = mixHex(palette.nodeBorder, primary, 0.35);
  const accentClusterBorder = mixHex(palette.clusterBorder, primary, 0.15);
  return {
    arrowheadColor: palette.line,
    background: theme.background,
    clusterBkg: palette.clusterBkg,
    clusterBorder: accentClusterBorder,
    edgeLabelBackground: palette.edgeLabelBackground,
    fontFamily: theme.fontFamily,
    labelTextColor: theme.textColor,
    lineColor: palette.line,
    mainBkg: palette.nodeFill,
    nodeBkg: palette.nodeFill,
    nodeBorder: accentNodeBorder,
    nodeTextColor: theme.textColor,
    noteBkgColor: palette.noteBkgColor,
    noteBorderColor: palette.line,
    noteTextColor: theme.textColor,
    primaryBorderColor: accentNodeBorder,
    primaryColor: primary,
    primaryTextColor: theme.textColor,
    secondaryColor: palette.surface,
    tertiaryColor: theme.background,
    textColor: theme.textColor,
    titleColor: theme.textColor,
  };
}

function buildConfig(theme: MermaidTheme): Record<string, unknown> {
  return {
    fontFamily: theme.fontFamily,
    htmlLabels: false,
    maxEdges: 300,
    maxTextSize: 20_000,
    securityLevel: 'strict',
    startOnLoad: false,
    suppressErrorRendering: true,
    theme: 'base',
    themeVariables: buildThemeVariables(theme),
  };
}

function loadMermaid(): Promise<MermaidLike> {
  loader ??= import('mermaid').then(
    (module) => module.default as unknown as MermaidLike,
    (error: unknown) => {
      // 动态加载失败可能是瞬时网络问题：清空缓存，下次仍可重试
      loader = null;
      throw error;
    },
  );
  return loader;
}

function ensureInitialized(mermaid: MermaidLike, theme: MermaidTheme) {
  const signature = mermaidThemeSignature(theme);
  if (initializedSignature === signature) {
    return;
  }
  mermaid.initialize(buildConfig(theme));
  initializedSignature = signature;
}

function withTimeout<T>(
  promise: Promise<T>,
  timeoutMs: number,
  onTimeout?: () => void,
): Promise<T> {
  return new Promise<T>((resolve, reject) => {
    let settled = false;
    const timer = setTimeout(() => {
      if (settled) {
        return;
      }
      settled = true;
      onTimeout?.();
      reject(new MermaidTimeoutError());
    }, timeoutMs);
    promise.then(
      (value) => {
        if (settled) {
          return;
        }
        settled = true;
        clearTimeout(timer);
        resolve(value);
      },
      (error: unknown) => {
        if (settled) {
          return;
        }
        settled = true;
        clearTimeout(timer);
        reject(error);
      },
    );
  });
}

/** FNV-1a：仅用于缓存键，不做安全用途。 */
function hashSource(source: string): string {
  let hash = 0x81_1c_9d_c5;
  for (let index = 0; index < source.length; index += 1) {
    hash ^= source.charCodeAt(index);
    hash = Math.imul(hash, 0x01_00_01_93);
  }
  return (hash >>> 0).toString(36);
}

function cacheKey(theme: MermaidTheme, source: string): string {
  return `${mermaidThemeSignature(theme)}|${hashSource(source)}`;
}

function rememberCache(key: string, svg: string) {
  cache.delete(key);
  cache.set(key, svg);
  while (cache.size > CACHE_LIMIT) {
    const oldest = cache.keys().next().value;
    if (oldest === undefined) {
      break;
    }
    cache.delete(oldest);
  }
}

async function runTask(task: MermaidTask) {
  if (task.isStale()) {
    return;
  }
  // 失败/成功缓存都按「主题签名 + 源码」区分，主题切换后仍能命中对应颜色
  const source = stripUnsafeDirectives(task.source);
  if (!source) {
    task.onError('syntax');
    return;
  }
  const key = cacheKey(task.theme, source);
  const cached = cache.get(key);
  if (cached) {
    task.onSuccess(cached);
    return;
  }
  if (failures.has(key)) {
    task.onError('syntax');
    return;
  }

  let mermaid: MermaidLike;
  try {
    mermaid = await withTimeout(loadMermaid(), task.timeoutMs);
  } catch {
    task.onError('load');
    return;
  }
  if (task.isStale()) {
    return;
  }

  try {
    ensureInitialized(mermaid, task.theme);
  } catch {
    task.onError('load');
    return;
  }

  const id = `mud-mermaid-${(sequence += 1)}`;
  try {
    const parsePromise = mermaid.parse(source, { suppressErrors: true });
    let parsed: false | unknown;
    try {
      parsed = await withTimeout(parsePromise, task.timeoutMs);
    } catch (error) {
      if (error instanceof MermaidTimeoutError) {
        // 超时先回调失败，但保持全局串行：等待底层解析结束后再释放队列
        task.onError('timeout');
        await parsePromise.then(
          () => undefined,
          () => undefined,
        );
        cleanupTempNodes(id, task.doc);
        return;
      }
      throw error;
    }
    if (parsed === false) {
      failures.add(key);
      task.onError('syntax');
      return;
    }
    if (task.isStale()) {
      return;
    }
    const renderPromise = mermaid.render(id, source);
    let svg: string;
    try {
      ({ svg } = await withTimeout(renderPromise, task.timeoutMs));
    } catch (error) {
      if (error instanceof MermaidTimeoutError) {
        // 超时提示与大图并行渲染互斥：等底层 render 结束后再继续下一个任务
        task.onError('timeout');
        await renderPromise.then(
          () => cleanupTempNodes(id, task.doc),
          () => cleanupTempNodes(id, task.doc),
        );
        return;
      }
      throw error;
    }
    if (task.isStale()) {
      return;
    }
    const safeSvg = await sanitizeMermaidSvg(svg, task.doc);
    if (!safeSvg) {
      failures.add(key);
      task.onError('syntax');
      return;
    }
    if (task.isStale()) {
      return;
    }
    rememberCache(key, safeSvg);
    task.onSuccess(safeSvg);
  } catch (error) {
    cleanupTempNodes(id, task.doc);
    if (error instanceof MermaidTimeoutError) {
      // 兜底：超时属于瞬时错误，不写入失败缓存，允许后续内容直接重试
      task.onError('timeout');
      return;
    }
    failures.add(key);
    task.onError('syntax');
  }
}

async function drain() {
  if (running) {
    return;
  }
  const task = queue.shift();
  if (!task) {
    return;
  }
  running = true;
  try {
    await runTask(task);
  } finally {
    running = false;
    if (queue.length > 0) {
      scheduleIdle(() => void drain());
    }
  }
}

/** 入队一个渲染任务；排队期间由调用方的 `isStale()` 决定是否丢弃。 */
export function enqueueMermaidTask(task: MermaidTask): void {
  queue.push(task);
  if (running) {
    return;
  }
  scheduleIdle(() => void drain());
}

/** 同一源码失败后不再重复尝试；用户点击"重试"时清除该条失败缓存。 */
export function clearMermaidFailure(theme: MermaidTheme, source: string): void {
  failures.delete(cacheKey(theme, stripUnsafeDirectives(source)));
}

/** 仅供单测重置模块级状态（生产代码不要调用）。 */
export function resetMermaidRuntime(): void {
  queue.length = 0;
  cache.clear();
  failures.clear();
  initializedSignature = null;
  loader = null;
  running = false;
  sequence = 0;
}
