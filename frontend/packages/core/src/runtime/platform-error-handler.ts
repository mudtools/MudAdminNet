import type { PlatformErrorAction } from './error-codes.js';

/** 登录页提示标记：会话失效 / 客户端停用 / 版本过低 */
export type LoginNotice = 'expired' | 'maintenance' | 'upgrade';

export interface PlatformErrorHandlerContext {
  /** 清本端会话并回到登录页（带提示标记）；不请求服务端登出（会话往往已不可用） */
  signOut: (notice: LoginNotice) => Promise<void> | void;
  /** 403 落地（域不匹配） */
  forbidden: () => Promise<void> | void;
  /** 停留原页的提示（入口无权限等） */
  notify?: (message: string) => void;
}

/**
 * 三端统一的平台错误码 → 行为映射（方案 §2.3）。
 *
 * 端侧只提供「清会话回登录页 / 去 403 / 提示」三个动作的具体实现，
 * 映射关系只在这里维护一份，避免三端各写一套 if/else 而逐渐漂移。
 * 返回 true 表示已处理，运行时不再弹默认错误提示。
 */
export function createPlatformErrorHandler(
  context: PlatformErrorHandlerContext,
): (action: PlatformErrorAction) => boolean {
  return (action) => {
    switch (action.kind) {
      case 'clearSession': {
        void context.signOut('expired');
        return true;
      }
      case 'forbidden': {
        void context.forbidden();
        return true;
      }
      case 'maintenance': {
        // 客户端被停用：继续持有会话只会不断拿到同一个错误
        void context.signOut('maintenance');
        return true;
      }
      case 'stay': {
        context.notify?.(action.message);
        return true;
      }
      case 'upgrade': {
        void context.signOut('upgrade');
        return true;
      }
      default: {
        return false;
      }
    }
  };
}

/** 登录页提示标记 → 文案（三端共用，避免各写一套） */
export const LOGIN_NOTICE_MESSAGES: Record<LoginNotice, string> = {
  expired: '登录状态已失效，请重新登录',
  maintenance: '当前客户端已停用，请联系管理员',
  upgrade: '当前客户端版本过低，请升级后重试',
};
