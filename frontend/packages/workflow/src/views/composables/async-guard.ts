import { getCurrentScope, onScopeDispose } from 'vue';

/**
 * 异步请求守卫：为并发请求分配递增序号，并在作用域销毁后自动失效。
 * 用于视图/composable 中「只接受最新请求结果」的竞态保护。
 */
export interface AsyncGuard {
  readonly disposed: boolean;
  dispose(): void;
  isCurrent(token: number): boolean;
  next(): number;
}

export function useAsyncGuard(): AsyncGuard {
  let token = 0;
  let disposed = false;
  const dispose = () => {
    disposed = true;
    token += 1;
  };
  if (getCurrentScope()) {
    onScopeDispose(dispose);
  }
  return {
    get disposed() {
      return disposed;
    },
    dispose,
    isCurrent(value: number) {
      return !disposed && value === token;
    },
    next() {
      return ++token;
    },
  };
}
