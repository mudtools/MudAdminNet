import type { MaybePromise } from '@mud/core';

import { bindMethods, isFunction } from '@mud/foundation';
import { Store } from '@tanstack/vue-store';

export interface PopupHooks {
  onBeforeClose?: () => MaybePromise<boolean | undefined>;
  onCancel?: () => void;
  onClosed?: () => void;
  onConfirm?: () => void;
  onOpenChange?: (isOpen: boolean) => void;
  onOpened?: () => void;
}

export interface PopupBaseState {
  isOpen?: boolean;
  submitting?: boolean;
}

/**
 * 弹窗与抽屉共用的状态容器与回调协议：
 * 打开/关闭、提交锁定、共享数据与生命周期钩子只在此维护。
 */
export abstract class PopupApiBase<
  TState extends PopupBaseState,
  TOptions extends PopupHooks & { connectedComponent?: unknown },
> {
  // 共享数据
  public sharedData: Record<'payload', unknown> = {
    payload: {},
  };
  public store: Store<TState>;

  private api: PopupHooks;
  private state!: TState;

  constructor(options: TOptions, defaultState: TState) {
    const {
      connectedComponent: _connectedComponent,
      onBeforeClose,
      onCancel,
      onClosed,
      onConfirm,
      onOpenChange,
      onOpened,
      ...storeState
    } = options as unknown as Partial<TState> &
      PopupHooks & { connectedComponent?: unknown };

    this.store = new Store<TState>({
      ...defaultState,
      ...(storeState as Partial<TState>),
    });
    this.state = this.store.state;
    this.api = {
      onBeforeClose,
      onCancel,
      onClosed,
      onConfirm,
      onOpenChange,
      onOpened,
    };
    this.store.subscribe((state) => {
      // 每次更新状态时，都会调用 onOpenChange 回调函数
      const prevIsOpen = this.state?.isOpen;
      this.state = state;
      if (state.isOpen !== prevIsOpen) {
        this.api.onOpenChange?.(!!state.isOpen);
      }
    });
    bindMethods(this);
  }

  /**
   * 关闭弹层
   * @description 关闭时会调用 onBeforeClose 钩子函数，如果 onBeforeClose 返回 false，则不关闭
   */
  async close() {
    const allowClose = (await this.api.onBeforeClose?.()) ?? true;
    if (allowClose) {
      this.store.setState((prev) => ({
        ...prev,
        isOpen: false,
        submitting: false,
      }));
    }
  }

  getData<T extends object = Record<string, unknown>>() {
    return (this.sharedData?.payload ?? {}) as T;
  }

  /**
   * 锁定弹层状态（用于提交过程中的等待状态）
   * @description 锁定状态将禁用默认的取消按钮，使用spinner覆盖内容，隐藏关闭按钮，阻止手动关闭，将默认的提交按钮标记为loading状态
   * @param isLocked 是否锁定
   */
  lock(isLocked = true) {
    return this.setState({ submitting: isLocked } as Partial<TState>);
  }

  /**
   * 取消操作
   */
  onCancel() {
    if (this.api.onCancel) {
      this.api.onCancel?.();
    } else {
      this.close();
    }
  }

  /**
   * 弹层关闭动画播放完毕后的回调
   */
  onClosed() {
    if (!this.state.isOpen) {
      this.api.onClosed?.();
    }
  }

  /**
   * 确认操作
   */
  onConfirm() {
    this.api.onConfirm?.();
  }

  /**
   * 弹层打开动画播放完毕后的回调
   */
  onOpened() {
    if (this.state.isOpen) {
      this.api.onOpened?.();
    }
  }

  open() {
    this.store.setState((prev) => ({
      ...prev,
      isOpen: true,
      submitting: false,
    }));
  }

  setData<T>(payload: T) {
    this.sharedData.payload = payload;
    return this;
  }

  setState(
    stateOrFn:
      | ((prev: TState) => Partial<TState>)
      | Partial<TState>,
  ) {
    // Store.setState 是整体替换：函数分支必须基于 prev 合并，否则会丢掉未返回的字段
    this.store.setState((prev) =>
      isFunction(stateOrFn)
        ? { ...prev, ...stateOrFn(prev) }
        : { ...prev, ...stateOrFn },
    );
    return this;
  }

  /**
   * 解除弹层的锁定状态
   * @description 解除由lock方法设置的锁定状态，是lock(false)的别名
   */
  unlock() {
    return this.lock(false);
  }
}
