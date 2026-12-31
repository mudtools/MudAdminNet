import type { ComputedRef, Ref } from 'vue';

import { computed, getCurrentInstance, unref, useAttrs, useSlots } from 'vue';

import { getFirstNonNullOrUndefined, kebabToCamelCase } from '@mud/foundation';

type PriorityState = Readonly<Ref<object>> | undefined;

/**
 * 依次从插槽、attrs、props、state 中获取值。
 * 注意：必须在组件 setup 上下文中调用（依赖当前实例的 slots/attrs/vnode.props）。
 */
export function usePriorityValue<
  T extends object,
  K extends keyof T = keyof T,
>(key: K, props: T, state: PriorityState) {
  const instance = getCurrentInstance();
  const slots = useSlots();
  const attrs = useAttrs() as Record<string, unknown>;

  const value = computed((): T[K] => {
    // props不管有没有传，都会有默认值，会影响这里的顺序，
    // 通过判断原始props是否有值来判断是否传入
    const rawProps = (instance?.vnode?.props ?? {}) as Record<string, unknown>;
    const standardRawProps: Record<string, unknown> = {};
    for (const [propKey, propValue] of Object.entries(rawProps)) {
      standardRawProps[kebabToCamelCase(propKey)] = propValue;
    }
    const propsKey =
      standardRawProps[key as string] === undefined ? undefined : props[key];
    const stateRecord = state?.value as
      | Record<string, unknown>
      | undefined;

    // slot可以关闭
    return getFirstNonNullOrUndefined<unknown>(
      slots[key as string],
      attrs[key as string],
      propsKey,
      stateRecord?.[key as string],
    ) as T[K];
  });

  return value;
}

/**
 * 批量获取state中的值（每个值都是ref）
 */
export function usePriorityValues<
  T extends object,
  S extends object = Record<string, unknown>,
>(
  props: T,
  state?: Readonly<Ref<S>>,
): { [K in keyof T]: ComputedRef<T[K]> } {
  const result = Object.fromEntries(
    (Object.keys(props) as (keyof T)[]).map((key) => [
      key,
      usePriorityValue(key, props, state),
    ]),
  ) as { [K in keyof T]: ComputedRef<T[K]> };

  return result;
}

/**
 * 批量获取state中的值（集中在一个computed，用于透传）
 */
export function useForwardPriorityValues<
  T extends object,
  S extends object = Record<string, unknown>,
>(props: T, state?: Readonly<Ref<S>>): ComputedRef<T> {
  const computedResult = usePriorityValues(props, state);

  return computed(() => {
    const unwrapResult: Partial<Record<keyof T, unknown>> = {};
    (Object.keys(props) as (keyof T)[]).forEach((key) => {
      unwrapResult[key] = unref(computedResult[key]);
    });
    return unwrapResult as T;
  });
}
