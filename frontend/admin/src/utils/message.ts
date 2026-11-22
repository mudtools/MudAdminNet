import { useAppConfig } from '@/hooks';
import { useAccessStore } from '@/stores';
import { useIntervalFn, useWebSocket } from '@vueuse/core';

// 说明：SSE 通道已迁至 `@/utils/sse`（fetch 流式读取 + Authorization 头 + 控制帧分派），
// 本文件只保留源端遗留的 WebSocket 备选实现（默认关闭，未启用时直接返回）。
const { apiURL, clientId, websocketEnable } = useAppConfig(
  import.meta.env,
  import.meta.env.PROD,
);

function isUrl(path?: string) {
  return /^https?:\/\//.test(path || '');
}

export function useWebSocketMessage() {
  if (!websocketEnable) {
    console.warn('当前未开启websocket.');
    return;
  }
  let apiUrlStr = String(apiURL);
  /**
   * 这里可能有两种情况 兼容dev模式的proxy或者prod模式但是没有用全路径比如http://xxx/xxx
   * 1. apiUrl为https://xxx.com/xxx
   * 2. apiUrl为/xxx
   * 转换后为http链接形式
   */
  if (!isUrl(apiURL)) {
    // 协议+域名
    apiUrlStr = `${window.location.protocol}//${window.location.host}${apiURL}`;
  }
  const accessStore = useAccessStore();
  const token = accessStore.accessToken;
  // 这里是http链接形式
  let websocketAddr = `${apiUrlStr}/resource/websocket?clientid=${clientId}&Authorization=Bearer ${token}`;
  // http/https处理
  websocketAddr = window.location.protocol.includes('https')
    ? websocketAddr.replace('https://', 'wss://')
    : websocketAddr.replace('http://', 'ws://');

  const websocketResponse = useWebSocket(websocketAddr, {
    autoReconnect: {
      // 重连最大次数
      retries: 3,
      // 重连间隔
      delay: 1000,
      onFailed() {
        console.error('websocket重连失败.');
      },
    },
    heartbeat: {
      message: JSON.stringify({ type: 'ping' }),
      // 发送心跳的间隔（vueuse 15 起用 scheduler 取代 interval）
      scheduler: (cb) => useIntervalFn(cb, 10_000),
      // 接收到心跳response的超时时间
      pongTimeout: 2000,
    },
    onConnected() {
      console.info('websocket已经连接');
    },
    onDisconnected() {
      console.warn('websocket已经断开');
    },
  });

  return websocketResponse;
}
