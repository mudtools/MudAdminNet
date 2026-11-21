import { stringify } from 'qs';

/**
 * 统一 query 序列化：嵌套对象展开为 `params[beginTime]=` 形式，数组按重复键展开（arr=1&arr=2），
 * 与后端 `[FromQuery(Name = "params[beginTime]")]` / `[FromQuery] long[]` 绑定一一对应。
 *
 * 说明：必须显式传给请求（`paramsSerializer`）——只有 GET/DELETE 会被 beforeRequest 自动补齐，
 * 导出这类 POST 需要调用点自己传，否则 axios 会用默认序列化（嵌套对象变 `[object Object]`）。
 */
export const serializeQueryParams = (params: Record<string, any>) =>
  stringify(params, { arrayFormat: 'repeat' });
