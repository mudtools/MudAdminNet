type AnyFunction<TArgs extends any[] = any[], TResult = void> = (
  ...args: TArgs
) => TResult;

type AnyNormalFunction<TArgs extends any[] = any[], TResult = void> = (
  ...args: TArgs
) => TResult;

type AnyPromiseFunction<TArgs extends any[] = any[], TResult = void> = (
  ...args: TArgs
) => PromiseLike<TResult>;

type EmitType = (...args: any[]) => void;

type MaybePromise<T> = Promise<T> | T;

export type {
  AnyFunction,
  AnyNormalFunction,
  AnyPromiseFunction,
  EmitType,
  MaybePromise,
};
