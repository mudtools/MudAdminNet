import type { SSEMessage } from '@mud/contracts';

/** 统一错误上报载荷：先落地控制台 + 事件总线，后续可挂真实上报通道。 */
export interface AppErrorReport {
  /** 错误文案（只取 message，不把令牌等敏感内容写入） */
  message: string;
  name: string;
  /** 触发错误的路由全路径，便于定位 */
  path?: string;
  /** 错误发生的阶段：应用启动 / 路由导航 / 组件渲染 / 运行时 */
  scope: 'app' | 'render' | 'router' | 'runtime';
  stack?: string;
  timestamp: number;
}

export interface AppEvents {
  'app:error': AppErrorReport;
  'app:resume': undefined;
  'message:received': SSEMessage;
  'messages:changed': undefined;
  'network:change': boolean;
  'push:action': string | undefined;
  'push:retry': undefined;
  'push:token': string;
  'session:changed': boolean;
}

export type AppEventName = keyof AppEvents;

export type AppEventListener<TName extends AppEventName> = (
  payload: AppEvents[TName],
) => void;
