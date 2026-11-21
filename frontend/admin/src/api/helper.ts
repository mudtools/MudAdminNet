import { $t } from '@/locales';
import { useAuthStore } from '@/stores';
import { alovaInstance } from '@/utils/http';
import { serializeQueryParams } from '@/utils/http/query';

/**
 * @description:  contentType
 */
export const ContentTypeEnum = {
  // form-data  upload
  FORM_DATA: 'multipart/form-data;charset=UTF-8',
  // form-data qs
  FORM_URLENCODED: 'application/x-www-form-urlencoded;charset=UTF-8',
  // json
  JSON: 'application/json;charset=UTF-8',
} as const;

/**
 * 通用下载接口 封装一层
 *
 * 参数必须走 query：导出端点在后端统一声明为 `[FromQuery]`（与列表页同一套筛选绑定），
 * 放 body 会导致筛选条件被整体丢弃（等于全量导出）。
 * 保留 POST 语义（便于操作日志按方法推导业务类型、网关按方法分流）。
 *
 * @param url 请求地址
 * @param data  请求参数（与列表查询同形状：扁平字段 + `params[beginTime]` 嵌套）
 * @returns blob二进制
 */
export function commonExport(url: string, data: Record<string, any>) {
  return alovaInstance.post<Blob>(
    url,
    {},
    {
      params: data,
      paramsSerializer: serializeQueryParams,
      // 全局 10s 对大报表下载不够（万行级导出常见 20s+），单独放宽
      timeout: 60_000,
      isTransformResponse: false,
      responseType: 'blob',
    },
  );
}

/**
 * 定义一个401专用异常 用于可能会用到的区分场景?
 */
export class UnauthorizedException extends Error {}

/**
 * logout这种接口都返回401 抛出这个异常
 */
export class ImpossibleReturn401Exception extends Error {}

/**
 * 是否已经处在登出过程中了 一个标志位
 * 主要是防止一个页面会请求多个api 都401 会导致登出执行多次
 */
let isLogoutProcessing = false;
/**
 * 防止 调用logout接口 logout又返回401 然后又走到Logout逻辑死循环
 */
let lockLogoutRequest = false;

/**
 * 登出逻辑 两个地方用到 提取出来
 * @throws UnauthorizedException 抛出特定的异常
 */
export function handleUnauthorizedLogout() {
  const timeoutMsg = $t('ui.fallback.http.unauthorized');
  /**
   * lock 不再请求logout接口
   * 这里已经算异常情况了
   */
  if (lockLogoutRequest) {
    throw new UnauthorizedException(timeoutMsg);
  }
  // 已经在登出过程中 不再执行
  if (isLogoutProcessing) {
    throw new UnauthorizedException(timeoutMsg);
  }
  isLogoutProcessing = true;
  const userStore = useAuthStore();
  userStore
    .logout()
    .catch((error) => {
      /**
       * logout接口返回了401
       * 做Lock处理 且 该标志位不会复位(因为这种场景出现 系统已经算故障了)
       * 因为这已经不符合正常的逻辑了
       */
      if (error instanceof ImpossibleReturn401Exception) {
        lockLogoutRequest = true;
        if (import.meta.env.DEV) {
          window.modal.error({
            title: '提示',
            centered: true,
            content:
              '检测到你的logout接口返回了401, 去检查你的后端配置 这已经不符合正常逻辑(该提示不会在非dev环境弹出)',
          });
        }
      }
    })
    .finally(() => {
      window.message.error(timeoutMsg);
      isLogoutProcessing = false;
    });
  // 不再执行下面逻辑
  throw new UnauthorizedException(timeoutMsg);
}
