import { onMounted, onUnmounted, reactive } from 'vue';

import {
  useAppEventBus,
  useMobileApi,
  useNetwork,
  useSession,
} from '@/utils/inject';

/**
 * Tabbar 角标：待办数与未读消息数。
 *
 * 只在已登录且在线时拉取；消息/网络/前台恢复/会话变化时重算，避免各页面各自重复请求。
 */
export function useTabbarBadges() {
  const api = useMobileApi();
  const events = useAppEventBus();
  const network = useNetwork();
  const session = useSession();
  const badges = reactive({ pending: 0, unread: 0 });
  let disposed = false;
  let refreshSequence = 0;
  let removers: (() => void)[] = [];

  async function refresh() {
    if (disposed || !session.authenticated || !network.online) return;
    const sequence = ++refreshSequence;
    const [messages, tasks] = await Promise.allSettled([
      api.unreadMessages(),
      api.tasks('wait', { pageNum: 1, pageSize: 1 }),
    ]);
    // 连续事件触发的旧响应可能晚到：只允许最新一轮刷新落值
    if (disposed || sequence !== refreshSequence) return;
    if (messages.status === 'fulfilled') badges.unread = messages.value;
    if (tasks.status === 'fulfilled') badges.pending = tasks.value.total;
  }

  onMounted(() => {
    // 监听挂在挂载期，避免 setup 抛错时注册了监听却等不到卸载清理
    removers = [
      events.on('messages:changed', () => void refresh()),
      events.on('message:received', () => void refresh()),
      events.on('network:change', (online) => {
        if (online) void refresh();
      }),
      events.on('app:resume', () => void refresh()),
      events.on('session:changed', (enabled) => {
        if (enabled) {
          void refresh();
          return;
        }
        refreshSequence += 1;
        badges.pending = 0;
        badges.unread = 0;
      }),
    ];
    void refresh();
  });

  onUnmounted(() => {
    disposed = true;
    refreshSequence += 1;
    removers.forEach((remove) => remove());
    removers = [];
  });

  return { badges, refresh };
}
