import { axiosRequestAdapter } from '@alova/adapter-axios';
import { buildExportRequestConfig, EXPORT_TIMEOUT } from '@mud/contracts/http';
import { createAlova } from 'alova';
import VueHook from 'alova/vue';
import axios from 'axios';
import { describe, expect, it } from 'vitest';

/** 假 axios 捕到的配置（alova 适配器 spread 给 axios 的那一份） */
interface CapturedConfig {
  baseURL?: string;
  method?: string;
  params?: Record<string, unknown>;
  paramsSerializer?: (params: Record<string, unknown>) => string;
  timeout?: number;
  url?: string;
}

const captured: CapturedConfig[] = [];

/**
 * 假 axios：不联网，只记录 axios 真正收到的那份配置。
 * 真实 axios 的最终 URL 由 `getUri`（内部即 buildURL + paramsSerializer）复算——
 * 这样既能断言"最终 URL"，又不必依赖 node http 适配器与传输层。
 */
const probeAxios = axios.create({
  adapter: (config) => {
    captured.push({
      baseURL: config.baseURL,
      method: config.method,
      params: config.params as Record<string, unknown>,
      paramsSerializer:
        config.paramsSerializer as CapturedConfig['paramsSerializer'],
      timeout: config.timeout,
      url: config.url,
    });
    return Promise.resolve({
      config,
      data: 'xlsx',
      headers: {},
      status: 200,
      statusText: 'OK',
    });
  },
});

const probe = createAlova({
  baseURL: 'http://probe.local',
  // 模拟全局 10s：导出配置必须覆盖它
  timeout: 10_000,
  statesHook: VueHook,
  requestAdapter: axiosRequestAdapter({ axios: probeAxios }),
  responded: (response) => response,
});

/** 取最后一次捕获的配置（缺失即失败，避免假通过） */
function lastCaptured(): CapturedConfig {
  const config = captured[captured.length - 1];
  if (!config) {
    throw new Error('假 axios 未收到任何请求');
  }
  return config;
}

/** 按 axios 的 URL 构建规则复算最终地址 */
function lastFinalUrl(): string {
  const config = lastCaptured();
  return probeAxios.getUri({
    baseURL: config.baseURL,
    params: config.params,
    paramsSerializer: config.paramsSerializer,
    url: config.url,
  });
}

/**
 * 请求层用例（方案 §1.4 缺口 1 / §14.1）：
 * "序列化函数输出正确" ≠ "导出请求真的带上 query"。这里经真实 alova + @alova/adapter-axios
 * 把配置交给假 axios，再用 axios 自己的 URL 构建规则断言最终地址；
 * alova/适配器升级导致筛选丢失会立刻红。
 */
describe('导出请求链路（alova + @alova/adapter-axios + axios）', () => {
  it('筛选条件最终进入 URL query（POST 也不会落进 body）', async () => {
    await probe.Post(
      '/system/user/export',
      {},
      buildExportRequestConfig({
        userName: 'admin',
        params: { beginTime: '2026-01-01', endTime: '2026-01-02' },
      }),
    );

    // axios 会把 method 归一化为小写
    expect(lastCaptured().method).toBe('post');
    const url = lastFinalUrl();
    expect(url).toContain('/system/user/export?');
    expect(url).toContain('userName=admin');
    // 后端按 [FromQuery(Name = "params[beginTime]")] 绑定，方括号必须 percent 编码
    expect(url).toContain('params%5BbeginTime%5D=2026-01-01');
    expect(url).toContain('params%5BendTime%5D=2026-01-02');
  });

  it('数组筛选按重复键展开（后端 long[] 绑定）', async () => {
    await probe.Post(
      '/monitor/operlog/export',
      {},
      buildExportRequestConfig({ businessTypes: [1, 2] }),
    );

    expect(lastFinalUrl()).toContain('businessTypes=1&businessTypes=2');
  });

  it('导出超时放宽到 60s（全局 10s 会打断大报表下载）', async () => {
    await probe.Post('/system/user/export', {}, buildExportRequestConfig({}));

    expect(lastCaptured().timeout).toBe(EXPORT_TIMEOUT);
    expect(EXPORT_TIMEOUT).toBe(60_000);
  });
});
