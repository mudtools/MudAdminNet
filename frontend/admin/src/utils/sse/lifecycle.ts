/**
 * 本地 SSE 监听闸门（无依赖的注册表，避免 `auth` 与 `notify` 两个 store 互相 import 形成环）。
 *
 * 主动登出时先摘除本标签的 SSE 监听：服务端 `RevokeByTokenAsync` 会立刻广播 `session-revoked`，
 * 若不先断开，本标签会在登出过程中收到 `revoked` 帧并弹出"登录状态已失效"提示、
 * 还会造成一次嵌套登出（重复调用登出接口与路由跳转）。其他标签页仍由广播正常关闭。
 */
let stopListener: (() => void) | null = null;

/** 登记当前标签页的 SSE 停止函数（通知中心启动监听时登记，停止时清空） */
export function registerSseStopHandler(handler: (() => void) | null): void {
  stopListener = handler;
}

/** 停止本标签页的 SSE 监听（未启动时为空操作） */
export function stopSseListening(): void {
  stopListener?.();
}
