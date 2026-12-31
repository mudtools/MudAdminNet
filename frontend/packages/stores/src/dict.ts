import type { DictData } from '@mud/contracts';

import { reactive, ref } from 'vue';

import { UnauthorizedException } from '@mud/contracts/http';
import { defineStore } from 'pinia';

/**
 * antd使用 select和radio通用
 * 本质上是对DictData的拓展
 */
export interface DictOption extends DictData {
  disabled?: boolean;
  label: string;
  value: number | string;
}

/** 单字典取数状态：未请求 / 请求中 / 已就绪（含空列表）/ 请求失败 */
export type DictLoadState = 'error' | 'idle' | 'loading' | 'ready';

/**
 * 字典预设颜色名：与后端 `listClass` 的语义色板一致。
 * 预设值由各端 UI 层映射到自己的组件色板；未列出的值视为自定义颜色原样透传。
 */
export const DICT_COLOR_PRESETS = [
  'cyan',
  'danger',
  'default',
  'green',
  'info',
  'orange',
  'pink',
  'primary',
  'purple',
  'red',
  'success',
  'warning',
] as const;

export type DictColorPreset = (typeof DICT_COLOR_PRESETS)[number];

const DICT_COLOR_SET: ReadonlySet<string> = new Set(DICT_COLOR_PRESETS);

/**
 * `listClass` 是否为预置语义色。
 * 预设色走各端组件色板映射，自定义颜色（如 `#f50`）直接交给组件渲染。
 */
export function isDictPresetColor(
  listClass?: null | string,
): listClass is DictColorPreset {
  if (!listClass) {
    return false;
  }
  return DICT_COLOR_SET.has(listClass);
}

/**
 * 按值匹配字典项：数字与字符串统一按字符串比较，避免 `'0' !== 0` 造成漏匹配。
 * @param options 字典选项（getDictOptions 的结果）
 * @param value 待匹配值
 */
export function findDictOption(
  options: DictOption[],
  value?: null | number | string,
): DictOption | undefined {
  if (value === undefined || value === null) {
    return undefined;
  }
  const text = String(value);
  return options.find(
    (item) => String(item.value) === text || item.dictValue === text,
  );
}

/**
 * 取字典标签；未命中回退原始值，避免脏数据渲染成空白。
 * @param options 字典选项（getDictOptions 的结果）
 * @param value 待匹配值
 */
export function dictLabel(
  options: DictOption[],
  value?: null | number | string,
): string {
  if (value === undefined || value === null) {
    return '';
  }
  return findDictOption(options, value)?.label ?? String(value);
}

/**
 * 失败重试冷却。
 *
 * 字典类型漏种或接口异常时，`getDictOptions` 会在每次渲染被调用；
 * 没有冷却会退化成“每帧打接口”。冷却期内的重复调用直接返回空，不触发请求。
 */
const RETRY_COOLDOWN_MS = 30_000;

/** 按类型取字典数据的加载器（由应用注入自己的请求实现） */
export type DictOptionsFetcher = (dictType: string) => Promise<DictData[]>;

/** 批量取数结果：字典类型 -> 该类型的字典数据（与后端批量端点的分组结构一致） */
export type DictBatchResult = Record<string, DictData[]>;

/** 批量取数加载器（由应用注入自己的请求实现）；返回缺失的类型键视为空列表 */
export type DictBatchFetcher = (
  dictTypes: string[],
) => Promise<DictBatchResult>;

/**
 * 将字典数据转为Options
 * @param data 字典数据
 * @param formatNumber 是否需要将value格式化为number类型
 * @returns options
 */
export function dictToOptions(
  data: DictData[],
  formatNumber = false,
): DictOption[] {
  return data.map((item) => {
    const numeric = formatNumber ? Number(item.dictValue) : Number.NaN;
    return {
      ...item,
      label: item.dictLabel,
      // 非数字字典值保留原字符串，避免 formatNumber 把脏数据渲染成 NaN
      value: Number.isNaN(numeric) ? item.dictValue : numeric,
    };
  });
}

export const useDictStore = defineStore('app-dict', () => {
  /**
   * select radio checkbox等使用 只能为固定格式{label, value}
   */
  const dictOptionsMap = reactive(new Map<string, DictOption[]>());
  /** 每个字典类型的取数状态，供 DictTag 区分“加载中”与“空/失败” */
  const dictStateMap = reactive(new Map<string, DictLoadState>());
  /** 失败重试时间点（epoch ms），冷却期内不再重复请求 */
  const dictRetryAtMap = reactive(new Map<string, number>());
  /** 批量取数待处理队列：类型 -> formatNumber；同一事件循环内累积，一次请求带回 */
  const batchPendingTypes = new Map<string, boolean>();
  let batchFlushScheduled = false;
  /** 按类型递增的请求代次号：invalidate / reset 后迟到的响应据此丢弃 */
  let requestSeq = 0;
  const requestTokens = new Map<string, number>();
  /** 已知的服务端字典版本（变更计数）；与本地不一致时清空缓存重新拉取 */
  const dictVersion = ref(0);

  function getDictOptions(dictName: string): DictOption[] {
    if (!dictName) return [];
    // 只读：未命中返回共享空数组，不在读取时写入响应式 Map，避免渲染副作用触发额外依赖收集
    return dictOptionsMap.get(dictName) ?? [];
  }

  function isDictLoading(dictName: string): boolean {
    return (dictStateMap.get(dictName) ?? 'idle') === 'loading';
  }

  function resetCache() {
    dictOptionsMap.clear();
    dictStateMap.clear();
    dictRetryAtMap.clear();
    batchPendingTypes.clear();
    requestTokens.clear();
    dictVersion.value = 0;
  }

  /**
   * 处理服务端字典变更帧：types 为空表示全量刷新；同时更新本地已知版本。
   * @param types 变更的字典类型
   * @param version 服务端新版本（解析失败时为 undefined）
   */
  function applyDictChanged(types: string[], version?: number) {
    const nextVersion =
      typeof version === 'number' && Number.isFinite(version) ? version : null;

    if (types.length === 0) {
      resetCache();
    } else {
      for (const type of types) {
        invalidateDict(type);
      }
    }

    if (nextVersion !== null) {
      dictVersion.value = nextVersion;
    }
  }

  /**
   * 轻量版本校验：与服务端版本不一致时清空内存缓存（页面下次读取自动重新拉取）。
   * @param remote 服务端版本号
   * @returns 当前已知版本
   */
  async function syncDictVersion(remote: number) {
    if (!Number.isFinite(remote) || remote === dictVersion.value) {
      return dictVersion.value;
    }

    resetCache();
    dictVersion.value = remote;
    return dictVersion.value;
  }

  /**
   * 失效单个字典（管理端新增/修改/删除字典后调用），下次读取重新拉取。
   * @param dictName 字典类型
   */
  function invalidateDict(dictName: string) {
    if (!dictName) return;
    dictOptionsMap.delete(dictName);
    dictStateMap.delete(dictName);
    dictRetryAtMap.delete(dictName);
    batchPendingTypes.delete(dictName);
    // 删掉代次后，进行中的旧响应到达时会因代次不匹配被丢弃
    requestTokens.delete(dictName);
  }

  /**
   * 核心逻辑
   *
   * 不能直接粗暴使用set 会导致之前return的空数组跟现在的数组指向不是同一个地址  数据也就为空了
   *
   * 判断是否已经存在key 并且数组长度为0 说明该次要处理的数据是return的空数组 直接push(不修改指向)
   * 否则 直接set
   *
   */
  function setDictInfo(
    dictName: string,
    dictValue: DictData[],
    formatNumber = false,
  ) {
    if (
      dictOptionsMap.has(dictName) &&
      dictOptionsMap.get(dictName)?.length === 0
    ) {
      dictOptionsMap
        .get(dictName)
        ?.push(...dictToOptions(dictValue, formatNumber));
    } else {
      dictOptionsMap.set(dictName, dictToOptions(dictValue, formatNumber));
    }
  }

  /**
   * 按类型取选项：缓存优先，未命中且可请求时经 fetcher 拉取并写回。
   *
   * 立即返回当前缓存（可能为空数组）；加载状态用 {@link isDictLoading} 观察，
   * 空字典与失败都不会再次触发请求（失败受冷却期约束）。
   * @param dictName 字典类型
   * @param fetcher 应用的字典请求实现
   * @param formatNumber 是否把 value 格式化为 number
   */
  function fetchDictOptions(
    dictName: string,
    fetcher: DictOptionsFetcher,
    formatNumber = false,
    batchFetcher?: DictBatchFetcher,
  ): DictOption[] {
    if (!dictName) return [];

    const cached = getDictOptions(dictName);
    if (cached.length > 0) {
      return cached;
    }

    const state = dictStateMap.get(dictName) ?? 'idle';
    if (state === 'loading' || state === 'ready') {
      return cached;
    }
    if (state === 'error') {
      const retryAt = dictRetryAtMap.get(dictName) ?? 0;
      if (Date.now() < retryAt) {
        return cached;
      }
    }

    if (batchFetcher) {
      // 交给批量调度：同一事件循环内的多个类型合并为一次请求，减少页面并发次数
      batchPendingTypes.set(dictName, formatNumber);
      requestTokens.set(dictName, ++requestSeq);
      dictStateMap.set(dictName, 'loading');
      scheduleBatchFlush(batchFetcher);
      return cached;
    }

    dictStateMap.set(dictName, 'loading');
    const token = ++requestSeq;
    requestTokens.set(dictName, token);
    void Promise.resolve()
      .then(() => fetcher(dictName))
      .then((rows) => {
        // 期间被 invalidate / reset 的类型不再写回，避免陈旧数据覆盖新状态
        if (requestTokens.get(dictName) !== token) {
          return;
        }
        requestTokens.delete(dictName);
        setDictInfo(dictName, rows, formatNumber);
        dictStateMap.set(dictName, 'ready');
      })
      .catch((error: unknown) => {
        if (requestTokens.get(dictName) !== token) {
          return;
        }
        requestTokens.delete(dictName);
        if (error instanceof UnauthorizedException) {
          // 会话失效：清掉该类型，登录后允许重新拉取
          invalidateDict(dictName);
          return;
        }
        dictStateMap.set(dictName, 'error');
        dictRetryAtMap.set(dictName, Date.now() + RETRY_COOLDOWN_MS);
      });

    return cached;
  }

  /** 调度一次批量取数：微任务窗口内累积的类型合并发出，避免逐类型并发请求。 */
  function scheduleBatchFlush(batchFetcher: DictBatchFetcher) {
    if (batchFlushScheduled) {
      return;
    }
    batchFlushScheduled = true;
    void Promise.resolve().then(() => {
      batchFlushScheduled = false;
      void flushDictBatch(batchFetcher);
    });
  }

  async function flushDictBatch(batchFetcher: DictBatchFetcher) {
    if (batchPendingTypes.size === 0) {
      return;
    }

    const entries = [...batchPendingTypes.entries()];
    batchPendingTypes.clear();
    const types = entries.map(([type]) => type);
    const tokens = new Map(
      entries.map(([type]) => [type, requestTokens.get(type)]),
    );

    try {
      const result = await batchFetcher(types);
      for (const [type, formatNumber] of entries) {
        // 期间被 invalidate / 重置或重新发起请求的类型不再写回，避免陈旧数据落回缓存
        if (requestTokens.get(type) !== tokens.get(type)) {
          continue;
        }
        requestTokens.delete(type);
        setDictInfo(type, result[type] ?? [], formatNumber);
        dictStateMap.set(type, 'ready');
      }
    } catch (error) {
      if (error instanceof UnauthorizedException) {
        // 会话失效：清掉本批全部类型，登录后允许重新拉取
        for (const [type] of entries) {
          if (requestTokens.get(type) !== tokens.get(type)) {
            continue;
          }
          invalidateDict(type);
        }
        return;
      }
      for (const [type] of entries) {
        if (requestTokens.get(type) !== tokens.get(type)) {
          continue;
        }
        requestTokens.delete(type);
        dictStateMap.set(type, 'error');
        dictRetryAtMap.set(type, Date.now() + RETRY_COOLDOWN_MS);
      }
    }
  }

  function $reset() {
    resetCache();
  }

  return {
    $reset,
    applyDictChanged,
    dictOptionsMap,
    dictRetryAtMap,
    dictStateMap,
    dictVersion,
    fetchDictOptions,
    getDictOptions,
    invalidateDict,
    isDictLoading,
    resetCache,
    setDictInfo,
    syncDictVersion,
  };
});

export interface DictVersionSyncOptions {
  /** 返回服务端版本号（字符串/数字）；未登录或不可用时返回 null */
  fetcher: () => Promise<null | number | string>;
  /** 轮询间隔，默认 60 秒 */
  intervalMs?: number;
  /**
   * 是否允许本轮拉取（端侧注入「已登录」之类的会话判断）。
   * 登出后不应继续打版本接口，默认始终允许。
   */
  isEnabled?: () => boolean;
}

let dictVersionTimer: null | ReturnType<typeof setInterval> = null;

/** 停止全局字典版本轮询（幂等）。 */
export function stopDictVersionSync() {
  if (dictVersionTimer === null) {
    return;
  }
  clearInterval(dictVersionTimer);
  dictVersionTimer = null;
}

/**
 * 启动字典版本轻量校验：立即一次 + 周期轮询；版本变化即清空内存缓存。
 *
 * SSE 广播已提供实时失效，这里兜底覆盖断线窗口、广播丢失与无 SSE 的场景。
 * 重复调用返回同一个停止句柄，不会叠加定时器。
 * @returns 停止轮询的函数
 */
export function startDictVersionSync(
  options: DictVersionSyncOptions,
): () => void {
  if (dictVersionTimer !== null) {
    return stopDictVersionSync;
  }

  const { fetcher, intervalMs = 60_000, isEnabled } = options;
  // 在启动时绑定当前 Pinia 实例对应的 store，避免异步 tick 时依赖 activePinia
  const store = useDictStore();
  let ticking = false;

  const tick = async () => {
    if (isEnabled && !isEnabled()) {
      return;
    }
    // 上一拍尚未返回时不叠加请求，防止慢响应乱序覆盖已对齐的版本
    if (ticking) {
      return;
    }
    ticking = true;
    try {
      const raw = await fetcher();
      if (raw === null || raw === undefined) {
        return;
      }

      await store.syncDictVersion(Number(raw));
    } catch {
      // 版本校验失败不影响主流程：网络抖动时下一拍重试
    } finally {
      ticking = false;
    }
  };

  void tick();
  dictVersionTimer = setInterval(() => void tick(), intervalMs);

  return stopDictVersionSync;
}
