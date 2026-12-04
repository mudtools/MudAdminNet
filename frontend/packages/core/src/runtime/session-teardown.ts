import type { LoginNotice } from './platform-error-handler.js';

/** 会话清理的失败环节，端侧据此决定记录或提示 */
export type SessionTeardownStage =
  'beforeReset' | 'realtime' | 'redirect' | 'resetRoutes' | 'resetState';

export interface SessionTeardownOptions {
  /** 清 store 前的端侧准备（例如解绑原生推送）；失败只记录，不阻断后续 */
  beforeReset?: () => Promise<void> | void;
  /** 错误兜底：任一步失败都只上报，不中断后续步骤 */
  onError?: (stage: SessionTeardownStage, error: unknown) => void;
  /** 回到登录页（带可选提示标记）；具体路由由端侧决定 */
  redirectToLogin?: (notice?: LoginNotice) => Promise<void> | void;
  /** 重置动态路由（可选） */
  resetRoutes?: () => Promise<void> | void;
  /** 重置端侧 store 等本地状态；失败只记录，不能卡住跳转 */
  resetState: (notice?: LoginNotice) => Promise<void> | void;
  /** 停止本端实时连接（SSE / 推送通道） */
  stopRealtime?: () => void;
}

type Stage = {
  name: SessionTeardownStage;
  run: () => Promise<void> | void;
};

function isThenable(value: unknown): value is Promise<void> {
  return typeof (value as null | { then?: unknown })?.then === 'function';
}

/**
 * 会话清理编排（三端共用）。
 *
 * 顺序固定为「停实时连接 → 清前准备 → 重置动态路由 → 清 store → 回登录页」，
 * 任何一步失败只上报 `onError`，绝不中断后续步骤——否则用户会被卡在已失效的会话里。
 * 同步能力（如清 store）在调用栈内立即生效，异步能力挂在返回的 Promise 上，
 * 端侧可以「同步观察本地已清理」再等待跳转完成。
 */
export function createSessionTeardown(
  options: SessionTeardownOptions,
): (notice?: LoginNotice) => Promise<void> {
  return (notice) => {
    const stages: Stage[] = [];
    if (options.stopRealtime) {
      stages.push({ name: 'realtime', run: options.stopRealtime });
    }
    if (options.beforeReset) {
      stages.push({ name: 'beforeReset', run: options.beforeReset });
    }
    if (options.resetRoutes) {
      stages.push({ name: 'resetRoutes', run: options.resetRoutes });
    }
    stages.push({
      name: 'resetState',
      run: () => options.resetState(notice),
    });
    if (options.redirectToLogin) {
      stages.push({
        name: 'redirect',
        run: () => options.redirectToLogin?.(notice),
      });
    }

    const runFrom = (index: number): Promise<void> => {
      for (let cursor = index; cursor < stages.length; cursor += 1) {
        const stage = stages[cursor] as Stage;
        try {
          const result = stage.run();
          if (isThenable(result)) {
            return result.then(
              () => runFrom(cursor + 1),
              (error: unknown) => {
                options.onError?.(stage.name, error);
                return runFrom(cursor + 1);
              },
            );
          }
        } catch (error) {
          options.onError?.(stage.name, error);
        }
      }
      return Promise.resolve();
    };

    return runFrom(0);
  };
}
