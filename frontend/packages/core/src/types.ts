type AnyFunction<TArgs extends unknown[] = unknown[], TResult = void> = (
  ...args: TArgs
) => TResult;

type AnyNormalFunction<TArgs extends unknown[] = unknown[], TResult = void> = (
  ...args: TArgs
) => TResult;

type AnyPromiseFunction<
  TArgs extends unknown[] = unknown[],
  TResult = void,
> = (...args: TArgs) => PromiseLike<TResult>;

/** 事件派发器的公共边界：与各端 defineEmits 的任意事件签名兼容，无法收窄为 unknown[] */
type EmitType = (...args: any[]) => void;

type MaybePromise<T> = Promise<T> | T;

export type {
  AnyFunction,
  AnyNormalFunction,
  AnyPromiseFunction,
  EmitType,
  MaybePromise,
};
