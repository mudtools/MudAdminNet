import { stringify } from 'qs';

/** 导出专用超时：全局 10s 不足以完成万行级导出 */
export const EXPORT_TIMEOUT = 60_000;

/**
 * 统一 query 序列化：嵌套对象展开为 `params[beginTime]=` 形式，数组按重复键展开（arr=1&arr=2），
 * 与后端 `[FromQuery(Name = "params[beginTime]")]` / `[FromQuery] long[]` 绑定一一对应。
 *
 * 说明：必须显式传给请求（`paramsSerializer`）——只有 GET/DELETE 会被 beforeRequest 自动补齐，
 * 导出这类 POST 需要调用点自己传，否则 axios 会用默认序列化（嵌套对象变 `[object Object]`）。
 */
export const serializeQueryParams = (params: Record<string, unknown>) =>
  stringify(params, { arrayFormat: 'repeat' });

/**
 * 导出请求的公共配置（保留 POST 语义 + 筛选走 query + blob 响应 + 放宽超时）。
 *
 * 抽成纯函数的唯一原因是让请求层测试与生产共用同一份配置：
 * alova `buildCompletedURL` 不编码（POST 下被适配器整体忽略），真正生效的是
 * `@alova/adapter-axios` 把 `config.params` 交给 axios，由 axios 按 `paramsSerializer` 拼 query。
 * 这是隐式契约，必须有测试锁住最终 URL，否则升级 alova/适配器会静默丢筛选。
 */
export function buildExportRequestConfig(data: Record<string, unknown>) {
  return {
    params: data,
    paramsSerializer: serializeQueryParams,
    timeout: EXPORT_TIMEOUT,
    // 取完整响应以便读取 Content-Disposition 文件名；错误体（JSON）由响应拦截统一抛出
    isReturnNativeResponse: true,
    isTransformResponse: false,
    responseType: 'blob' as const,
  };
}
