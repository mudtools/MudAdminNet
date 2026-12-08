import { BusinessException, UnauthorizedException } from '@mud/contracts/http';

/** 后端「未登录 / 登录已过期」业务码 */
const UNAUTHORIZED_CODE = 401;

/**
 * 「令牌刚被续期，本次请求重发即可」的稳定错误码。
 *
 * 多标签并发续期时，一个标签轮换令牌会立刻删掉旧会话：另一个标签在途的请求仍会拿到 401，
 * 但它手里的令牌已经换成新的——这类 401 只说明「本次请求撞上了轮换」，不是会话失效。
 */
export const SESSION_TOKEN_ROTATED_ERROR_CODE = 'SESSION_TOKEN_ROTATED';

/**
 * 错误是否代表「会话真的不可用」——只有这种情况才允许清掉本端令牌。
 *
 * 之所以单独抽出来：路由守卫 / 数据加载的 catch 分支过去把**任何**失败都当成会话失效，
 * 一次网络抖动、一次后端重启（开发期尤其常见）就会把用户的令牌删掉，必须重新登录。
 * 传输层失败（超时 / DNS / 502 / 5xx）只说明本次请求没成功，令牌通常仍然有效。
 */
export function isSessionInvalidError(error: unknown): boolean {
  if (error instanceof UnauthorizedException) {
    return true;
  }
  if (error instanceof BusinessException) {
    return (
      error.code === UNAUTHORIZED_CODE &&
      error.errorCode !== SESSION_TOKEN_ROTATED_ERROR_CODE
    );
  }
  return false;
}
