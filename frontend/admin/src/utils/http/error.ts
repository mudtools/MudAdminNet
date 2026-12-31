import { BusinessException, UnauthorizedException } from '@mud/contracts/http';

/**
 * 错误是否已由统一请求层（runtime.http）给出提示。
 *
 * 业务异常、401 以及 axios 传输/超时/取消错误在响应拦截中已统一 notify，
 * 调用方 catch 里只需回滚状态或收尾，不应再次弹 toast 造成重复提示；
 * 仅本地异常（校验失败、适配器缺失等）需要调用方自行提示。
 */
export function isRequestNotifiedError(error: unknown): boolean {
  if (
    error instanceof BusinessException ||
    error instanceof UnauthorizedException
  ) {
    return true;
  }
  if (typeof error !== 'object' || error === null) {
    return false;
  }
  const candidate = error as { __CANCEL__?: boolean; isAxiosError?: boolean };
  return candidate.isAxiosError === true || candidate.__CANCEL__ === true;
}
